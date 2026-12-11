// SPDX-License-Identifier: AGPL-3.0-or-later
using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if(args.Length==6 && args[0]=="--render")
        {
            try { NativeDraw.Render(args[1],args[2],args[3],int.Parse(args[4]),args[5]); return 0; }
            catch(Exception e) { Console.Error.WriteLine(e.Message); return 2; }
        }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainWindow());
        return 0;
    }
}

sealed class MainWindow : Form
{
    readonly Button pick=new Button { Text="选择图片…",Size=new Size(116,32) };
    readonly TextBox path=new TextBox { ReadOnly=true,Dock=DockStyle.Fill,TabStop=false };
    readonly ComboBox format=new ComboBox { DropDownStyle=ComboBoxStyle.DropDownList,Width=125 };
    readonly NumericUpDown dpi=new NumericUpDown { Minimum=36,Maximum=2400,Value=300,Increment=50,Width=110,AccessibleName="输出 DPI" };
    readonly NumericUpDown quality=new NumericUpDown { Minimum=1,Maximum=100,Value=100,Width=100,AccessibleName="JPEG 质量" };
    readonly Label dpiLabel=new Label { Text="输出 DPI",AutoSize=true,Margin=new Padding(0,6,10,0) };
    readonly Label qualityLabel=new Label { Text="JPEG 质量",AutoSize=true,Margin=new Padding(0,6,10,0) };
    readonly Label hint=new Label { Dock=DockStyle.Fill,Text="选择一张图片和目标格式。结果另存到原目录，保留原文件。" };
    readonly Button start=new Button { Text="开始转换",Size=new Size(150,40),Anchor=AnchorStyles.Left,Enabled=false };
    readonly ProgressBar progress=new ProgressBar { Dock=DockStyle.Fill,Style=ProgressBarStyle.Marquee,Visible=false,MarqueeAnimationSpeed=25 };
    readonly TextBox status=new TextBox { Multiline=true,ReadOnly=true,BorderStyle=BorderStyle.None,Dock=DockStyle.Fill,BackColor=SystemColors.Control,ScrollBars=ScrollBars.Vertical,TabStop=false,Text="所有转换在本地进行。" };
    CancellationTokenSource running;
    bool closing;

    public MainWindow()
    {
        SuspendLayout();
        Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Text="图片格式转换";
        Font=new Font("Microsoft YaHei UI",10F);
        AutoScaleDimensions=new SizeF(96F,96F);
        AutoScaleMode=AutoScaleMode.Dpi;
        ClientSize=new Size(760,460);
        FormBorderStyle=FormBorderStyle.FixedSingle;
        MaximizeBox=false;
        StartPosition=FormStartPosition.CenterScreen;
        var layout=new TableLayoutPanel { Dock=DockStyle.Fill,Padding=new Padding(20),ColumnCount=1,RowCount=8 };
        foreach(int height in new[]{46,42,44,70,52,14,12})layout.RowStyles.Add(new RowStyle(SizeType.Absolute,height));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        var fileRow=new TableLayoutPanel { Dock=DockStyle.Fill,ColumnCount=2,Margin=Padding.Empty };
        fileRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        fileRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        fileRow.Controls.Add(pick,0,0);fileRow.Controls.Add(path,1,0);
        var typeRow=new FlowLayoutPanel { Dock=DockStyle.Fill,Margin=Padding.Empty,WrapContents=false };
        typeRow.Controls.Add(new Label { Text="目标格式",AutoSize=true,Margin=new Padding(0,6,12,0) });
        format.Items.AddRange(new object[]{"JPEG","PNG","BMP","SVG","EPS"}); format.SelectedIndex=1;
        typeRow.Controls.Add(format);
        var options=new FlowLayoutPanel { Dock=DockStyle.Fill,Margin=Padding.Empty,WrapContents=false };
        options.Controls.Add(dpiLabel);options.Controls.Add(dpi);options.Controls.Add(qualityLabel);options.Controls.Add(quality);
        layout.Controls.Add(fileRow,0,0);layout.Controls.Add(typeRow,0,1);layout.Controls.Add(options,0,2);
        layout.Controls.Add(hint,0,3);layout.Controls.Add(start,0,4);layout.Controls.Add(progress,0,5);layout.Controls.Add(status,0,7);
        Controls.Add(layout);
        AcceptButton=start;
        format.SelectedIndexChanged+=delegate { UpdateOptions(); };
        UpdateOptions();
        pick.Click+=delegate {
            using(var dialog=new OpenFileDialog { Title="选择要转换的图片",Filter="支持的图片|*.jpg;*.jpeg;*.png;*.bmp;*.svg;*.eps",CheckFileExists=true,Multiselect=false })
            {
                if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                path.Text=dialog.FileName;
                string from=Converter.Normalize(Path.GetExtension(path.Text));
                if(Target()==from)format.SelectedItem=from=="png"?"BMP":from=="svg"?"EPS":"PNG";
                start.Enabled=true;status.Text="转换结果保存在原目录，已有文件不会被覆盖。";UpdateOptions();
            }
        };
        start.Click+=async delegate { await ConvertImage(); };
        FormClosing+=delegate(object sender,FormClosingEventArgs e) {
            if(running==null)return;
            e.Cancel=true;closing=true;status.Text="正在停止转换并清理临时文件…";running.Cancel();
        };
        ResumeLayout(true);
    }

    string Target() { return Converter.Normalize(format.SelectedItem.ToString()); }
    void UpdateOptions()
    {
        string target=Target(),from=path.Text.Length==0?"":Converter.Normalize(Path.GetExtension(path.Text));
        bool vector=from=="svg" || from=="eps",raster=target=="jpg" || target=="png" || target=="bmp";
        dpi.Visible=dpiLabel.Visible=vector && raster;
        quality.Visible=qualityLabel.Visible=target=="jpg";
        if(target=="jpg")hint.Text="JPEG 是有损格式，质量 100 仍不保证像素不变。透明区域会合成白底。";
        else if(target=="svg" && from!="eps" && from!="svg")hint.Text="将原图嵌入 SVG，尽量不增加损失；不会自动描摹成可编辑的矢量路径。";
        else if(target=="eps")hint.Text="尽量保留矢量或原始像素。EPS 不支持透明，相关效果会合成白底或局部栅格化。";
        else if(target=="bmp")hint.Text="BMP 输出为 24 位 RGB，透明区域会合成白底；高位深图片请优先保留为 PNG。";
        else if(vector && raster)hint.Text="矢量转位图会按输出 DPI 栅格化。提高 DPI 可保留更多细节，但无法保留无限放大的特性。";
        else hint.Text="优先保留原始像素或矢量内容，不调整尺寸。文件元数据可能随格式转换而变化。";
    }

    async Task ConvertImage()
    {
        string input=path.Text,target=Target();int resolution=(int)dpi.Value,jpegQuality=(int)quality.Value;
        running=new CancellationTokenSource();
        pick.Enabled=format.Enabled=dpi.Enabled=quality.Enabled=start.Enabled=false;progress.Visible=true;
        status.Text="正在转换，请稍候…";
        try
        {
            CancellationToken token=running.Token;
            string output=await Task.Run(()=>Converter.ConvertFile(input,target,resolution,jpegQuality,AppDomain.CurrentDomain.BaseDirectory,token));
            status.Text="转换完成，原文件保留。\r\n"+output;
        }
        catch(OperationCanceledException) { status.Text="已停止转换，原文件保留。"; }
        catch(UnauthorizedAccessException) { status.Text="无法写入原目录，请将图片放到可写目录后重试。"; }
        catch(Exception e) { status.Text="未完成转换："+e.Message; }
        finally
        {
            running.Dispose();running=null;progress.Visible=false;
            pick.Enabled=format.Enabled=dpi.Enabled=quality.Enabled=start.Enabled=true;
            if(closing)Close();
        }
    }
}
