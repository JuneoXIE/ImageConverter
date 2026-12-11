Build on Windows x64 with .NET Framework 4.8:
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File build.ps1

The build uses the Windows .NET Framework C# compiler and standard Windows
Forms/WPF/WIC assemblies; no NuGet packages, Python, or SDK are needed to run.
Program.cs: narrow single-file conversion window and renderer worker entry.
Converter.cs: decoding/encoding, image wrapping, temporary files and process control.
NativeDraw.cs: small C ABI bridge to librsvg, Poppler and Cairo, isolated in a worker.
Keep the bundled engine DLLs and license notices alongside the built executable.

Verification on the development machine:
20 cross-format directions; exact PNG/BMP pixel comparison; original compressed
JPEG/PNG embedding; EPS stored pixel bytes; simple vector paths preserved both ways;
transparency/white background; DPI dimensions/metadata; EXIF orientation;
high-bit-depth rejection for BMP/EPS; Unicode/space paths; no-overwrite naming;
invalid inputs/cancellation; source-file hash preservation; temporary-file removal.
Offscreen window layout checked at simulated 100%, 150%, 200% scaling.
Independent static review completed, findings corrected and regression checked.
These checks cover representative fixtures, not every possible SVG/EPS feature.
