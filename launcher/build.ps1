# Compila GIMZZY Launcher, GIMZZY Updater e APPLICA-FIX (Release, x64).
# Requisiti: .NET SDK 8 o successivo. Non serve Visual Studio: i reference
# assembly di .NET Framework 4.8 arrivano dal pacchetto NuGet.
#   .\launcher\build.ps1                 -> out\
#   .\launcher\build.ps1 -OutDir D:\tmp  -> cartella a scelta
#   .\launcher\build.ps1 -Test           -> esegue anche i test
param(
    [string]$OutDir = (Join-Path $PSScriptRoot '..\out'),
    [switch]$Test
)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
New-Item -ItemType Directory -Force $OutDir | Out-Null
$OutDir = (Resolve-Path $OutDir).Path

# Shader del vetro (HLSL ps_3_0): fxc arriva con il Windows SDK. Senza fxc il launcher userebbe il vetro senza rifrazione,
# quindi una build di Windows senza shader viene fermata.
$fxc = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\fxc.exe" -ErrorAction SilentlyContinue | Sort-Object FullName -Descending | Select-Object -First 1
if (-not $fxc) { throw 'fxc.exe (Windows SDK) non trovato: serve per compilare gli shader del vetro' }
$shaderOut = Join-Path $root 'launcher\shaders\bin'
New-Item -ItemType Directory -Force $shaderOut | Out-Null
foreach ($fx in Get-ChildItem (Join-Path $root 'launcher\shaders') -Filter *.fx) {
    & $fxc.FullName /nologo /T ps_3_0 /E main /O3 /Fo (Join-Path $shaderOut ($fx.BaseName + '.ps')) $fx.FullName
    if ($LASTEXITCODE -ne 0) { throw "Shader non compilato: $($fx.Name)" }
}

$projects = @(
    'launcher\GimzzyLauncher.csproj',
    'launcher\ApplicaFix.csproj',
    'updater\GimzzyUpdater.csproj'
)
foreach ($p in $projects) {
    dotnet build (Join-Path $root $p) -c Release --nologo -v:minimal "-p:OutDir=$OutDir\"
    if ($LASTEXITCODE -ne 0) { throw "Compilazione non riuscita: $p" }
}
# I .config generati indicano solo il runtime 4.8: la cartella portatile non li ha mai avuti.
Get-ChildItem $OutDir -File | Where-Object { $_.Name -like '*.pdb' -or $_.Name -like '*.exe.config' } | Remove-Item

if ($Test) {
    dotnet test (Join-Path $root 'tests\Launcher.Tests\Launcher.Tests.csproj') -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Test non superati' }
}
Get-ChildItem $OutDir -Filter *.exe | Select-Object Name, Length
