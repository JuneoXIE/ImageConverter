$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$framework = Split-Path $compiler
$package = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
& $compiler /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /win32manifest:app.manifest /win32icon:app.ico /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Xml.dll /reference:System.Xaml.dll "/reference:$framework\WPF\WindowsBase.dll" "/reference:$framework\WPF\PresentationCore.dll" "/out:$package\ImageConverter.exe" Program.cs Converter.cs NativeDraw.cs
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
Copy-Item -LiteralPath 'ImageConverter.exe.config' -Destination $package
Write-Output 'Build succeeded'

