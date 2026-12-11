// SPDX-License-Identifier: AGPL-3.0-or-later
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;

public static class Converter
{
    public static string Normalize(string format)
    {
        format = format.TrimStart('.').ToLowerInvariant();
        if (format == "jpeg") format = "jpg";
        if (format != "jpg" && format != "png" && format != "bmp" && format != "svg" && format != "eps")
            throw new IOException("仅支持 JPEG、PNG、BMP、SVG、EPS。");
        return format;
    }

    public static string ConvertFile(string input, string target, int dpi, int quality, string baseDir, CancellationToken cancel)
    {
        input = Path.GetFullPath(input);
        string from = Normalize(Path.GetExtension(input));
        target = Normalize(target);
        if (dpi < 36 || dpi > 2400) throw new IOException("输出 DPI 须在 36 到 2400 之间。");
        if (quality < 1 || quality > 100) throw new IOException("JPEG 质量须在 1 到 100 之间。");
        cancel.ThrowIfCancellationRequested();
        string work = Path.Combine(Path.GetTempPath(), "ImageConverter-" + Guid.NewGuid().ToString("N"));
        string pending = Path.Combine(Path.GetDirectoryName(input), ".imageconvert-" + Guid.NewGuid().ToString("N") + "." + target);
        Directory.CreateDirectory(work);
        try
        {
            using (var original = new FileStream(input, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                string snapshot = Path.Combine(work, "input." + from);
                using (var copy = File.Create(snapshot)) original.CopyTo(copy);
                string result = Path.Combine(work, "output." + target);
                if (from == "svg") CheckSvg(snapshot);
                if (from == target) File.Copy(snapshot, result);
                else if (from != "svg" && from != "eps")
                {
                    BitmapFrame decoded = ReadBitmap(snapshot, from);
                    BitmapFrame frame = OrientBitmap(decoded);
                    if (target == "svg") EmbedSvg(snapshot, from, frame, result, Object.ReferenceEquals(decoded, frame));
                    else if (target == "eps") WriteEps(frame, result, cancel);
                    else SaveBitmap(frame, target, quality, result);
                }
                else
                {
                    string worker = Path.Combine(baseDir, "ImageConverter.exe");
                    string libraries = Path.Combine(baseDir, "engine", "render");
                    string renderInput = snapshot;
                    if (from == "eps")
                    {
                        // Poppler's Windows data lookup uses ANSI paths. Run its
                        // unchanged libraries from the ASCII-named job directory.
                        string localLibraries = Path.Combine(work, "render");
                        foreach (string file in Directory.GetFiles(libraries, "*", SearchOption.AllDirectories))
                        {
                            cancel.ThrowIfCancellationRequested();
                            string destination = Path.Combine(localLibraries, file.Substring(libraries.Length + 1));
                            Directory.CreateDirectory(Path.GetDirectoryName(destination));
                            File.Copy(file, destination);
                        }
                        libraries = localLibraries;
                        byte[] signature = new byte[Math.Min(original.Length, 512)];
                        original.Position = 0; original.Read(signature, 0, signature.Length);
                        string head = Encoding.ASCII.GetString(signature);
                        if (!head.StartsWith("%!PS-Adobe-") || !head.Contains("EPSF-"))
                            throw new IOException("不是受支持的 EPS 文件；仅支持标准文本头 EPS。");
                        renderInput = Path.Combine(work, "intermediate.pdf");
                        string gs = Path.Combine(baseDir, "engine", "ghostscript", "gswin64c.exe");
                        Run(gs, "-dSAFER -dBATCH -dNOPAUSE -dQUIET -dPDFSTOPONERROR -dEPSCrop -sDEVICE=pdfwrite " +
                            "-dAutoRotatePages=/None -dDownsampleColorImages=false -dDownsampleGrayImages=false " +
                            "-dAutoFilterColorImages=false -dColorImageFilter=/FlateEncode -dAutoFilterGrayImages=false -dGrayImageFilter=/FlateEncode " +
                            "-dDownsampleMonoImages=false -dPassThroughJPEGImages=true -dPassThroughJPXImages=true " +
                            "-sOutputFile=" + Quote(renderInput) + " -f " + Quote(snapshot), work, cancel);
                        RequireOutput(renderInput);
                    }
                    if (target == "svg" || target == "eps")
                    {
                        Run(worker, "--render " + Quote(renderInput) + " " + Quote(result) + " " + target + " " + dpi + " " + Quote(libraries), work, cancel);
                    }
                    else
                    {
                        string png = Path.Combine(work, "render.png");
                        Run(worker, "--render " + Quote(renderInput) + " " + Quote(png) + " png " + dpi + " " + Quote(libraries), work, cancel);
                        RequireOutput(png);
                        SaveBitmap(WithDpi(ReadBitmap(png, "png"), dpi), target, quality, result);
                    }
                }
                cancel.ThrowIfCancellationRequested();
                RequireOutput(result);
                if (target == "png" || target == "jpg" || target == "bmp") ReadBitmap(result, target);
                else if (target == "svg") CheckSvg(result);
                File.Copy(result, pending);
                string stem = Path.Combine(Path.GetDirectoryName(input), Path.GetFileNameWithoutExtension(input) + "_转换");
                for (int n = 1; ; n++)
                {
                    cancel.ThrowIfCancellationRequested();
                    string output = stem + (n == 1 ? "" : " (" + n + ")") + "." + target;
                    try { File.Move(pending, output); return output; }
                    catch (IOException) { if (!File.Exists(output)) throw; }
                }
            }
        }
        finally
        {
            if (File.Exists(pending)) File.Delete(pending);
            if (Directory.Exists(work)) Directory.Delete(work, true);
        }
    }

    static string Quote(string value) { return "\"" + value + "\""; }
    static void RequireOutput(string file)
    {
        if (!File.Exists(file) || new FileInfo(file).Length == 0) throw new IOException("转换引擎未生成有效结果。");
    }

    static void Run(string executable, string args, string dir, CancellationToken cancel)
    {
        if (!File.Exists(executable)) throw new IOException("缺少转换引擎，请完整解压程序包。");
        cancel.ThrowIfCancellationRequested();
        var info = new ProcessStartInfo(Path.GetFullPath(executable), args) {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = dir,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        info.EnvironmentVariables.Remove("GS_OPTIONS"); info.EnvironmentVariables.Remove("GS_LIB");
        using (var process = new Process { StartInfo = info })
        {
            process.Start();
            using (cancel.Register(delegate {
                try { if (!process.HasExited) process.Kill(); }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }))
            {
                Task stdout = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
                Task stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
                bool completed = process.WaitForExit(120000);
                if (!completed) { try { process.Kill(); } catch (InvalidOperationException) { } process.WaitForExit(); }
                Task.WaitAll(stdout, stderr);
                cancel.ThrowIfCancellationRequested();
                if (!completed) throw new IOException("转换超过两分钟，已停止并清理临时文件。");
                if (process.ExitCode != 0) throw new IOException("转换失败：文件可能损坏或含有不支持的内容。");
            }
        }
    }

    static BitmapFrame ReadBitmap(string file, string expected)
    {
        using (var stream = File.OpenRead(file))
        {
            BitmapDecoder decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            bool correct = expected == "png" ? decoder is PngBitmapDecoder : expected == "jpg" ? decoder is JpegBitmapDecoder : decoder is BmpBitmapDecoder;
            if (!correct) throw new IOException("文件内容与扩展名不一致。");
            if (decoder.Frames.Count != 1) throw new IOException("仅支持单幅图片。");
            var frame = decoder.Frames[0];
            if ((long)frame.PixelWidth * frame.PixelHeight > 100000000) throw new IOException("图片超过一亿像素，无法安全转换。");
            frame.Freeze();
            return frame;
        }
    }

    static byte[] RgbOnWhite(BitmapSource frame)
    {
        var bgra = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        int count = checked(frame.PixelWidth * frame.PixelHeight);
        byte[] pixels = new byte[checked(count * 4)]; bgra.CopyPixels(pixels, frame.PixelWidth * 4, 0);
        byte[] rgb = new byte[checked(count * 3)];
        for (int i = 0, j = 0; i < pixels.Length; i += 4, j += 3)
        {
            int a = pixels[i + 3];
            rgb[j] = (byte)((pixels[i + 2] * a + 255 * (255 - a) + 127) / 255);
            rgb[j + 1] = (byte)((pixels[i + 1] * a + 255 * (255 - a) + 127) / 255);
            rgb[j + 2] = (byte)((pixels[i] * a + 255 * (255 - a) + 127) / 255);
        }
        return rgb;
    }

    static BitmapFrame WithDpi(BitmapFrame frame, int dpi)
    {
        int stride = checked((frame.PixelWidth * frame.Format.BitsPerPixel + 7) / 8);
        byte[] pixels = new byte[checked(stride * frame.PixelHeight)];
        frame.CopyPixels(pixels, stride, 0);
        var source = BitmapSource.Create(frame.PixelWidth, frame.PixelHeight, dpi, dpi, frame.Format, frame.Palette, pixels, stride);
        return BitmapFrame.Create(source, null, null, frame.ColorContexts);
    }

    static BitmapFrame OrientBitmap(BitmapFrame frame)
    {
        var metadata = frame.Metadata as BitmapMetadata;
        int orientation = 1;
        if (metadata != null)
        {
            try {
                object value = metadata.GetQuery("/app1/ifd/{ushort=274}");
                if(value != null) orientation = System.Convert.ToInt32(value);
            } catch (NotSupportedException) { }
        }
        Matrix matrix;
        switch(orientation) {
            case 2: matrix=new Matrix(-1,0,0,1,0,0);break;
            case 3: matrix=new Matrix(-1,0,0,-1,0,0);break;
            case 4: matrix=new Matrix(1,0,0,-1,0,0);break;
            case 5: matrix=new Matrix(0,1,1,0,0,0);break;
            case 6: matrix=new Matrix(0,1,-1,0,0,0);break;
            case 7: matrix=new Matrix(0,-1,-1,0,0,0);break;
            case 8: matrix=new Matrix(0,-1,1,0,0,0);break;
            default:return frame;
        }
        return BitmapFrame.Create(new TransformedBitmap(frame,new MatrixTransform(matrix)),null,null,frame.ColorContexts);
    }

    static bool HighDepth(BitmapFrame frame)
    {
        return frame.Format.BitsPerPixel>32 || frame.Format==PixelFormats.Gray16 ||
            frame.Format==PixelFormats.Gray32Float || frame.Format==PixelFormats.Bgr101010;
    }

    static void SaveBitmap(BitmapFrame frame, string target, int quality, string path)
    {
        BitmapEncoder encoder;
        BitmapSource image = frame;
        if (target == "png") encoder = new PngBitmapEncoder();
        else
        {
            if (target == "bmp" && HighDepth(frame))
                throw new IOException("BMP 无法保留该图片的高位深，请选 PNG 避免精度损失。");
            byte[] rgb = RgbOnWhite(frame);
            image = BitmapSource.Create(frame.PixelWidth, frame.PixelHeight, frame.DpiX, frame.DpiY, PixelFormats.Rgb24, null, rgb, frame.PixelWidth * 3);
            encoder = target == "bmp" ? (BitmapEncoder)new BmpBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = quality };
        }
        encoder.Frames.Add(BitmapFrame.Create(image, null, null, frame.ColorContexts));
        using (var output = File.Create(path)) encoder.Save(output);
    }

    static void EmbedSvg(string input, string from, BitmapFrame frame, string output, bool originalPixels)
    {
        byte[] data;
        string mime;
        if (originalPixels && (from == "jpg" || from == "png")) { data = File.ReadAllBytes(input); mime = from == "jpg" ? "image/jpeg" : "image/png"; }
        else
        {
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(frame);
            using (var stream = new MemoryStream()) { encoder.Save(stream); data = stream.ToArray(); }
            mime = "image/png";
        }
        string w = frame.PixelWidth.ToString(CultureInfo.InvariantCulture), h = frame.PixelHeight.ToString(CultureInfo.InvariantCulture);
        File.WriteAllText(output, "<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" width=\"" + w +
            "\" height=\"" + h + "\" viewBox=\"0 0 " + w + " " + h + "\"><image width=\"" + w + "\" height=\"" + h +
            "\" xlink:href=\"data:" + mime + ";base64," + System.Convert.ToBase64String(data) + "\"/></svg>", new UTF8Encoding(false));
    }

    static void WriteEps(BitmapFrame frame, string output, CancellationToken cancel)
    {
        if (HighDepth(frame)) throw new IOException("此 EPS 导出不降低高位深图片到8位，请选择 PNG 保留精度。");
        byte[] rgb = RgbOnWhite(frame), compressed;
        using (var memory = new MemoryStream())
        {
            memory.WriteByte(0x78); memory.WriteByte(0x9c);
            using (var deflate = new DeflateStream(memory, CompressionLevel.Optimal, true)) deflate.Write(rgb, 0, rgb.Length);
            uint a = 1, b = 0;
            foreach (byte value in rgb) { a = (a + value) % 65521; b = (b + a) % 65521; }
            uint adler = (b << 16) | a;
            for (int shift = 24; shift >= 0; shift -= 8) memory.WriteByte((byte)(adler >> shift));
            compressed = memory.ToArray();
        }
        double width = frame.PixelWidth * 0.75, height = frame.PixelHeight * 0.75;
        string w = width.ToString("0.######", CultureInfo.InvariantCulture), h = height.ToString("0.######", CultureInfo.InvariantCulture);
        using (var writer = new StreamWriter(output, false, Encoding.ASCII))
        {
            writer.WriteLine("%!PS-Adobe-3.0 EPSF-3.0");
            writer.WriteLine("%%BoundingBox: 0 0 " + Math.Ceiling(width) + " " + Math.Ceiling(height));
            writer.WriteLine("%%HiResBoundingBox: 0 0 " + w + " " + h);
            writer.WriteLine("%%LanguageLevel: 3\n%%EndComments\ngsave\n" + w + " " + h + " scale\n/DeviceRGB setcolorspace");
            writer.WriteLine("<< /ImageType 1 /Width " + frame.PixelWidth + " /Height " + frame.PixelHeight +
                " /BitsPerComponent 8 /Decode [0 1 0 1 0 1] /ImageMatrix [" + frame.PixelWidth + " 0 0 -" + frame.PixelHeight +
                " 0 " + frame.PixelHeight + "] /DataSource currentfile /ASCIIHexDecode filter /FlateDecode filter >> image");
            const string hex = "0123456789ABCDEF";
            for (int i = 0; i < compressed.Length; i++)
            {
                if (i % 4096 == 0) cancel.ThrowIfCancellationRequested();
                writer.Write(hex[compressed[i] >> 4]); writer.Write(hex[compressed[i] & 15]);
                if (i % 40 == 39) writer.WriteLine();
            }
            writer.WriteLine("\n>\ngrestore\nshowpage\n%%EOF");
        }
    }

    static void CheckSvg(string path)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 134217728 };
        var document = new XmlDocument { XmlResolver = null };
        using (var reader = XmlReader.Create(path, settings)) document.Load(reader);
        if (document.DocumentElement == null || document.DocumentElement.LocalName != "svg" || document.DocumentElement.NamespaceURI != "http://www.w3.org/2000/svg")
            throw new IOException("不是有效的 SVG 文件。");
        foreach (XmlElement element in document.GetElementsByTagName("*"))
        {
            if (element.LocalName == "script" || element.LocalName == "foreignObject") throw new IOException("不支持含脚本或网页嵌入内容的 SVG。");
            foreach (XmlAttribute attribute in element.Attributes)
            {
                string value = attribute.Value.Trim();
                if (attribute.LocalName == "href" && value.Length > 0 && !value.StartsWith("#") &&
                    !value.StartsWith("data:image/png;base64,", StringComparison.OrdinalIgnoreCase) && !value.StartsWith("data:image/jpeg;base64,", StringComparison.OrdinalIgnoreCase))
                    throw new IOException("SVG 引用了外部文件，请先将图片嵌入 SVG 后再转换。");
                if (attribute.LocalName.StartsWith("on", StringComparison.OrdinalIgnoreCase)) throw new IOException("SVG 含有不支持的脚本事件。");
                if (System.Text.RegularExpressions.Regex.IsMatch(value, @"url\s*\(\s*['""\s]*(?![#'""\s])", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                    throw new IOException("不支持 SVG 中的外部资源。");
            }
            string style = element.LocalName == "style" ? element.InnerText : element.GetAttribute("style");
            if (style.IndexOf("@import", StringComparison.OrdinalIgnoreCase) >= 0 ||
                System.Text.RegularExpressions.Regex.IsMatch(style, @"url\s*\(\s*['""\s]*(?![#'""\s])", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                throw new IOException("不支持 SVG 中的外部样式或外部资源。");
        }
    }
}
