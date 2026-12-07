param([string]$OutDir = 'D:\GIMZZY-Work\launcher\out')
$ErrorActionPreference = 'Stop'
$csc = 'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe'
$fw = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$refs = @('System.dll','System.Core.dll','System.Xml.dll','System.Xml.Linq.dll','System.Management.dll','System.Web.Extensions.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll','System.Windows.Forms.dll','System.Drawing.dll','System.Xaml.dll','WPF\WindowsBase.dll','WPF\PresentationCore.dll','WPF\PresentationFramework.dll','Microsoft.CSharp.dll') | ForEach-Object { "/reference:$fw\$_" }
New-Item -ItemType Directory -Force $OutDir | Out-Null
$here = $PSScriptRoot
$fix = Join-Path $here '..\fixes'
$fixRes = @("/resource:$fix\gimzzy-fixes.gfix,fix/gimzzy-fixes.gfix") + (Get-ChildItem "$fix\files" | ForEach-Object { "/resource:$($_.FullName),fix/$($_.Name)" })
$common = @('/nologo','/noconfig','/nostdlib+',"/reference:$fw\mscorlib.dll",'/langversion:latest','/target:winexe','/platform:x64','/optimize+','/debug-','/warn:3',"/win32manifest:$here\app.manifest")
& $csc @common "/win32icon:$here\..\tools\gimzzy.ico" "/resource:$here\MainWindow.xaml,MainWindow.xaml" "/resource:$here\..\tools\gimzzy.ico,app.ico" @fixRes $refs "/out:$OutDir\GIMZZY Launcher.exe" "$here\Core.cs" "$here\UI.cs" "$here\Program.cs" "$here\FixEngine.cs" "$here\Custom.cs" "$here\Saves.cs" "$here\Pages.cs" "$here\Session.cs" "$here\Design.cs" "$here\SelfTest2.cs"
if ($LASTEXITCODE -ne 0) { throw "launcher build failed" }
& $csc @common "/win32icon:$here\..\tools\fix.ico" "/resource:$here\..\tools\fix.ico,app.ico" @fixRes $refs "/out:$OutDir\APPLICA-FIX.exe" "$here\FixEngine.cs" "$here\FixTool.cs"
if ($LASTEXITCODE -ne 0) { throw "APPLICA-FIX build failed" }
Get-ChildItem $OutDir -Filter *.exe | Select-Object Name, Length
