// SPDX-License-Identifier: AGPL-3.0-or-later
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

// Narrow bridge to the vector libraries shipped with the official Inkscape build.
// Runs in a separate worker process so cancellation never aborts the UI thread.
static class NativeDraw
{
    const CallingConvention C = CallingConvention.Cdecl;
    [DllImport("kernel32", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool SetDllDirectory(string path);
    [DllImport("librsvg-2-2.dll", CallingConvention=C)] static extern IntPtr rsvg_handle_new_from_file(byte[] file, out IntPtr error);
    [DllImport("librsvg-2-2.dll", CallingConvention=C)] static extern void rsvg_handle_set_dpi(IntPtr handle, double dpi);
    [DllImport("librsvg-2-2.dll", CallingConvention=C)] static extern int rsvg_handle_get_intrinsic_size_in_pixels(IntPtr handle, out double width, out double height);
    [DllImport("librsvg-2-2.dll", CallingConvention=C)] static extern void rsvg_handle_get_dimensions(IntPtr handle, out Dimensions dimensions);
    [DllImport("librsvg-2-2.dll", CallingConvention=C)] static extern int rsvg_handle_render_document(IntPtr handle, IntPtr cr, ref Rect viewport, out IntPtr error);
    [DllImport("libpoppler-glib-8.dll", CallingConvention=C)] static extern IntPtr poppler_document_new_from_file(byte[] uri, IntPtr password, out IntPtr error);
    [DllImport("libpoppler-glib-8.dll", CallingConvention=C)] static extern IntPtr poppler_document_get_page(IntPtr document, int page);
    [DllImport("libpoppler-glib-8.dll", CallingConvention=C)] static extern int poppler_document_get_n_pages(IntPtr document);
    [DllImport("libpoppler-glib-8.dll", CallingConvention=C)] static extern void poppler_page_get_size(IntPtr page, out double width, out double height);
    [DllImport("libpoppler-glib-8.dll", CallingConvention=C)] static extern void poppler_page_render_for_printing(IntPtr page, IntPtr cr);
    [DllImport("libgobject-2.0-0.dll", CallingConvention=C)] static extern void g_object_unref(IntPtr obj);
    [DllImport("libglib-2.0-0.dll", CallingConvention=C)] static extern void g_error_free(IntPtr error);
    [DllImport("libcairo-2.dll", CallingConvention=C)] static extern IntPtr cairo_image_surface_create(int format, int width, int height);
    [DllImport("libcairo-2.dll", CallingConvention=C)] static extern IntPtr cairo_svg_surface_create(byte[] file, double width, double height);
    [DllImport("libcairo-2.dll", CallingConvention=C)] static extern IntPtr cairo_ps_surface_create(byte[] file, double width, double height);
    [DllImport("libcairo-2.dll", CallingConvention=C)] static extern void cairo_ps_surface_set_eps(IntPtr surface, int eps);
    [DllImport("libcairo-2.dll", CallingConvention=C)] static extern void cairo_surface_set_fallback_resolution(IntPtr surface, double x, double y);
    [DllImport("libcairo-2.dll", CallingConvention=C)] static extern IntPtr cairo_create(IntPtr surface);
    [DllImport("libcairo-2.dll", CallingConvention=C)] static extern void cairo_scale(IntPtr cr, double x, double y);
    [DllImport("libcairo-2.dll", CallingConvention=C)] static extern void cairo_set_source_rgb(IntPtr cr, double r, double g, double b);
    [DllImport("libcairo-2.dll", CallingConvention=C)] static extern void cairo_paint(IntPtr cr);
    [DllImport("libcairo-2.dll", CallingConvention=C)] static extern void cairo_show_page(IntPtr cr);
    [DllImport("libcairo-2.dll", CallingConvention=C)] static extern int cairo_surface_write_to_png(IntPtr surface, byte[] file);
    [DllImport("libcairo-2.dll", CallingConvention=C)] static extern void cairo_surface_finish(IntPtr surface);
    [DllImport("libcairo-2.dll", CallingConvention=C)] static extern int cairo_surface_status(IntPtr surface);
    [DllImport("libcairo-2.dll", CallingConvention=C)] static extern int cairo_status(IntPtr cr);
    [DllImport("libcairo-2.dll", CallingConvention=C)] static extern void cairo_destroy(IntPtr cr);
    [DllImport("libcairo-2.dll", CallingConvention=C)] static extern void cairo_surface_destroy(IntPtr surface);
    [StructLayout(LayoutKind.Sequential)] struct Rect { public double X,Y,Width,Height; }
    [StructLayout(LayoutKind.Sequential)] struct Dimensions { public int Width,Height; public double Em,Ex; }
    static byte[] Utf8(string value) { return Encoding.UTF8.GetBytes(value + "\0"); }

    internal static void Render(string input, string output, string target, int dpi, string libraries)
    {
        if (!SetDllDirectory(Path.GetFullPath(libraries))) throw new IOException("无法加载矢量引擎目录。");
        Environment.SetEnvironmentVariable("FONTCONFIG_PATH", Path.Combine(libraries, "etc", "fonts"));
        string fontFile=Path.Combine(Path.GetDirectoryName(input),"fonts.conf");
        string fontConfig=File.ReadAllText(Path.Combine(libraries,"etc","fonts","fonts.conf"));
        fontConfig=System.Text.RegularExpressions.Regex.Replace(fontConfig,@"<cachedir[^>]*>.*?</cachedir>","");
        fontConfig=fontConfig.Replace("</fontconfig>","<cachedir>"+System.Security.SecurityElement.Escape(Path.Combine(Path.GetDirectoryName(input),"font-cache"))+"</cachedir></fontconfig>");
        File.WriteAllText(fontFile,fontConfig,new UTF8Encoding(false));
        Environment.SetEnvironmentVariable("FONTCONFIG_FILE",fontFile);
        Environment.SetEnvironmentVariable("POPPLER_DATADIR", Path.Combine(libraries, "share", "poppler"));
        Environment.SetEnvironmentVariable("GDK_PIXBUF_MODULE_FILE", Path.Combine(libraries, "loaders.cache"));
        Environment.SetEnvironmentVariable("GDK_PIXBUF_MODULEDIR", libraries);
        IntPtr handle=IntPtr.Zero, document=IntPtr.Zero, page=IntPtr.Zero, surface=IntPtr.Zero, cr=IntPtr.Zero, error;
        bool svg = Path.GetExtension(input).Equals(".svg", StringComparison.OrdinalIgnoreCase);
        try
        {
            double width, height;
            if (svg)
            {
                handle=rsvg_handle_new_from_file(Utf8(input),out error);
                if(error!=IntPtr.Zero)g_error_free(error);
                if(handle==IntPtr.Zero)throw new IOException("SVG 解析失败。");
                rsvg_handle_set_dpi(handle,96);
                if(rsvg_handle_get_intrinsic_size_in_pixels(handle,out width,out height)==0)
                {
                    Dimensions dimensions; rsvg_handle_get_dimensions(handle,out dimensions);
                    width=dimensions.Width;height=dimensions.Height;
                }
            }
            else
            {
                document=poppler_document_new_from_file(Utf8(new Uri(Path.GetFullPath(input)).AbsoluteUri),IntPtr.Zero,out error);
                if(error!=IntPtr.Zero)g_error_free(error);
                if(document==IntPtr.Zero)throw new IOException("EPS 中间文档解析失败。");
                if(poppler_document_get_n_pages(document)!=1)throw new IOException("仅支持单页 EPS。");
                page=poppler_document_get_page(document,0);
                poppler_page_get_size(page,out width,out height);
            }
            if(width<=0 || height<=0 || Double.IsNaN(width) || Double.IsNaN(height) || Double.IsInfinity(width) || Double.IsInfinity(height))
                throw new IOException("图片尺寸无效。");
            double unit=svg?96:72;
            double outputWidth=width*(target=="png"?dpi/unit:72/unit);
            double outputHeight=height*(target=="png"?dpi/unit:72/unit);
            if(target=="png")
            {
                int w=checked((int)Math.Ceiling(outputWidth-1e-7)),h=checked((int)Math.Ceiling(outputHeight-1e-7));
                if(w<=0 || h<=0 || (long)w*h>100000000)throw new IOException("输出超过一亿像素，请降低 DPI。");
                surface=cairo_image_surface_create(0,w,h);
            }
            else if(target=="svg")surface=cairo_svg_surface_create(Utf8(output),outputWidth,outputHeight);
            else if(target=="eps")
            {
                surface=cairo_ps_surface_create(Utf8(output),outputWidth,outputHeight);
                cairo_ps_surface_set_eps(surface,1);
                cairo_surface_set_fallback_resolution(surface,300,300);
            }
            else throw new IOException("无效的矢量输出格式。");
            if(cairo_surface_status(surface)!=0)throw new IOException("无法创建输出画布。");
            cr=cairo_create(surface);
            if(target=="eps") { cairo_set_source_rgb(cr,1,1,1); cairo_paint(cr); }
            if(svg)
            {
                var viewport=new Rect { Width=outputWidth,Height=outputHeight };
                int ok=rsvg_handle_render_document(handle,cr,ref viewport,out error);
                if(error!=IntPtr.Zero)g_error_free(error);
                if(ok==0)throw new IOException("SVG 包含无法渲染的内容。");
            }
            else { cairo_scale(cr,outputWidth/width,outputHeight/height);poppler_page_render_for_printing(page,cr); }
            if(cairo_status(cr)!=0)throw new IOException("图形渲染失败。");
            if(target=="png")
            {
                if(cairo_surface_write_to_png(surface,Utf8(output))!=0)throw new IOException("PNG 写入失败。");
            }
            else cairo_show_page(cr);
            cairo_surface_finish(surface);
            if(cairo_surface_status(surface)!=0)throw new IOException("输出文件写入失败。");
        }
        finally
        {
            if(cr!=IntPtr.Zero)cairo_destroy(cr);
            if(surface!=IntPtr.Zero)cairo_surface_destroy(surface);
            if(page!=IntPtr.Zero)g_object_unref(page);
            if(document!=IntPtr.Zero)g_object_unref(document);
            if(handle!=IntPtr.Zero)g_object_unref(handle);
        }
    }
}
