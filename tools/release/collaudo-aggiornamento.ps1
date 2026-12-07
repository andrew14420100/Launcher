# Collaudo su Windows dell'aggiornamento automatico, con i processi reali: un launcher già pubblicato, installato dal
# suo pacchetto completo e con un profilo come quello di un utente (nome e icone personalizzati, cartella del gioco,
# salvataggi, impostazioni, cache shader), passa alla nuova versione attraverso GIMZZY Updater.exe. Poi si controlla
# che la nuova versione sia davvero installata e confermata, senza ripristino, e che i dati dell'utente siano intatti.
param(
    [Parameter(Mandatory)] [string]$OldFull,      # pacchetto completo di una versione già pubblicata
    [Parameter(Mandatory)] [string]$NewLight,     # pacchetto leggero della nuova versione (quello dell'aggiornamento)
    [Parameter(Mandatory)] [string]$NewVersion,
    [Parameter(Mandatory)] [string]$Rehearsal,    # tools/release/rehearsal compilato
    [Parameter(Mandatory)] [string]$Out           # cartella dei registri del collaudo
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
New-Item -ItemType Directory -Force $Out | Out-Null

function Step($t) { Write-Host "`n== $t" }

function New-Png([string]$path, [int]$w, [int]$h, [System.Drawing.Color]$c) {
    $b = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($b); $g.Clear($c)
    $g.FillEllipse([System.Drawing.Brushes]::White, [int]($w / 4), [int]($h / 4), [int]($w / 2), [int]($h / 2)); $g.Dispose()
    $fmt = if ($path -like '*.jpg') { [System.Drawing.Imaging.ImageFormat]::Jpeg } else { [System.Drawing.Imaging.ImageFormat]::Png }
    $b.Save($path, $fmt); $b.Dispose()
}
# An icon with one 256 px PNG frame, the format Windows and the launcher read.
function New-Ico([string]$path, [System.Drawing.Color]$c) {
    $png = "$path.png"; New-Png $png 256 256 $c
    $data = [IO.File]::ReadAllBytes($png); Remove-Item $png
    $ms = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $ms
    $w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]1)
    $w.Write([byte]0); $w.Write([byte]0); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32); $w.Write([UInt32]$data.Length); $w.Write([UInt32]22); $w.Write($data)
    [IO.File]::WriteAllBytes($path, $ms.ToArray())
}

# What must not change: every file of the user (and the engine), the launcher's own update keys and the icon
# checksum of the replaced exe aside.
function Snap([string]$root) {
    $skip = '^(UserData\\(logs|launcher-update|launcher-backups)\\|GIMZZY Launcher\.exe|GIMZZY Updater\.exe|APPLICA-FIX\.exe|LEGGIMI-LAUNCHER\.txt)'
    $h = [ordered]@{}
    foreach ($f in Get-ChildItem -LiteralPath $root -Recurse -File -Force | Sort-Object FullName) {
        $rel = $f.FullName.Substring($root.Length + 1)
        if ($rel -match $skip -or $rel -like '*.old') { continue }
        if ($rel -eq 'UserData\launcher.ini' -or $rel -eq 'UserData\Personalizzazione\personalizzazione.ini') {
            $text = (Get-Content -LiteralPath $f.FullName | Where-Object { $_ -notmatch '^\s*(launcher_update_\w+|exe_icon_sha)\s*=' }) -join "`n"
            $h[$rel] = [BitConverter]::ToString([Security.Cryptography.SHA256]::Create().ComputeHash([Text.Encoding]::UTF8.GetBytes($text)))
        }
        else { $h[$rel] = (Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256).Hash }
    }
    $h
}
function Compare-Snap($a, $b) {
    $diff = @()
    foreach ($k in $a.Keys) { if (-not $b.Contains($k)) { $diff += "sparito: $k" } elseif ($a[$k] -ne $b[$k]) { $diff += "cambiato: $k" } }
    foreach ($k in $b.Keys) { if (-not $a.Contains($k)) { $diff += "nuovo: $k" } }
    $diff
}

function Wait-Ready([string]$root, [datetime]$since, [int]$seconds) {
    $log = Join-Path $root 'UserData\logs\launcher.log'
    $until = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $until) {
        if (Test-Path $log) {
            $lines = Get-Content $log | Where-Object { $_ -match '^(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)  ui ready' -and [datetime]::ParseExact($Matches[1], 'yyyy-MM-dd HH:mm:ss', $null) -ge $since.AddSeconds(-1) }
            if ($lines) { return $true }
        }
        Start-Sleep -Milliseconds 500
    }
    $false
}
function Launchers([string]$root) {
    Get-CimInstance Win32_Process -Filter "Name = 'GIMZZY Launcher.exe'" | Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith($root, [StringComparison]::OrdinalIgnoreCase) }
}
function Close-Launchers([string]$root) {
    foreach ($p in Launchers $root) { $q = Get-Process -Id $p.ProcessId -ErrorAction SilentlyContinue; if ($q) { [void]$q.CloseMainWindow(); if (-not $q.WaitForExit(20000)) { $q.Kill() } } }
}
function Save-Logs([string]$root, [string]$tag) {
    foreach ($f in 'UserData\logs\launcher.log', 'UserData\logs\updater.log', 'UserData\launcher-update\last-update.ini') {
        $p = Join-Path $root $f
        if (Test-Path $p) { Copy-Item $p (Join-Path $Out ("$tag-" + (Split-Path $p -Leaf))) -Force }
    }
}

$oldName = [IO.Path]::GetFileNameWithoutExtension($OldFull)
$dest = Join-Path $env:RUNNER_TEMP "Utente prova\Desktop\$oldName"
if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
Step "Installazione di $oldName"
Expand-Archive -Path $OldFull -DestinationPath $dest
$root = Join-Path $dest 'GIMZZY Launcher'
$exe = Join-Path $root 'GIMZZY Launcher.exe'
$oldVersion = (Get-Item $exe).VersionInfo.ProductVersion
Write-Host "Launcher installato: $oldVersion"

Step 'Profilo di un utente'
$ud = Join-Path $root 'UserData'; $pers = Join-Path $ud 'Personalizzazione'; $data = Join-Path $ud 'data\7952987A'
New-Item -ItemType Directory -Force $pers, (Join-Path $data 'saves'), (Join-Path $root 'cache\pipelines') | Out-Null
Set-Content -LiteralPath (Join-Path $ud 'launcher.ini') -Encoding UTF8 -Value @(
    '; GIMZZY Launcher - impostazioni del launcher (scritte automaticamente)', '',
    'game_dir = C:\Giochi di prova\Gioco assente', 'game_exe = ', 'after_launch = minimize', 'resolution = 3840x2160',
    'adv_memoriaeprestazioni = on', 'update_url =',
    # the collaudo hands the update over itself: the launcher must not fetch the published one meanwhile
    'launcher_update_auto = off')
$imgs = [ordered]@{}
foreach ($k in 'game_icon_small', 'game_icon_taskbar', 'game_icon_big', 'launcher_icon_exe', 'launcher_icon_taskbar', 'launcher_icon_alttab') {
    $f = "$k-20261206204700000.ico"; New-Ico (Join-Path $pers $f) ([System.Drawing.Color]::FromArgb(255, 200, 30, 120)); $imgs[$k] = $f
}
New-Png (Join-Path $pers 'logo-1.png') 1025 780 ([System.Drawing.Color]::DarkOrange); $imgs['logo'] = 'logo-1.png'
foreach ($k in 'cover', 'poster', 'home_bg', 'splash_bg') { $f = "$k-1.jpg"; New-Png (Join-Path $pers $f) 1920 1080 ([System.Drawing.Color]::SteelBlue); $imgs[$k] = $f }
$ini = @('; GIMZZY Launcher - personalizzazione', '', 'game_name = Grand Theft Auto VI', 'game_title = Grand Theft Auto VI',
    'launcher_name = Grand Theft Auto VI', 'sidebar_name = Grand Theft Auto VI', 'launcher_title = Grand Theft Auto VI', 'icon_mode = unico')
foreach ($k in $imgs.Keys) { $ini += "img_$k = $($imgs[$k])"; $ini += "src_$k = immagine.png" }
Set-Content -LiteralPath (Join-Path $pers 'personalizzazione.ini') -Encoding UTF8 -Value $ini
$rnd = New-Object Random 7
foreach ($n in 'Player', 'Player.bak', 'Profile') { $b = New-Object byte[] 65536; $rnd.NextBytes($b); [IO.File]::WriteAllBytes((Join-Path $data "saves\$n"), $b) }
$tpl = Get-Content (Join-Path $root 'bin\settings-template.ini') -Raw
$tpl = $tpl -replace '(?m)^upscaler = default', 'upscaler = dlss' -replace '(?m)^upscaler_mode = default', 'upscaler_mode = quality'
[IO.File]::WriteAllText((Join-Path $data 'settings.ini'), $tpl)
for ($i = 0; $i -lt 40; $i++) { $b = New-Object byte[] 4096; $rnd.NextBytes($b); [IO.File]::WriteAllBytes((Join-Path $root "cache\pipelines\$i.bin"), $b) }
$opt = Join-Path $root 'options.ini'
(Get-Content $opt) -replace '^frame_rate\s*=.*', 'frame_rate = 40' | Set-Content $opt

Step "Avvio del launcher $oldVersion"
$t0 = Get-Date
$old = Start-Process -FilePath $exe -WorkingDirectory $root -PassThru
if (-not (Wait-Ready $root $t0 90)) { Save-Logs $root 'avvio'; throw "Il launcher $oldVersion non si è aperto" }
Start-Sleep -Seconds 15   # icons applied to the exe and to the engine, as at every start with a custom profile
$before = Snap $root
Write-Host "File dell'utente controllati: $($before.Count)"

Step "Aggiornamento $oldVersion -> $NewVersion con GIMZZY Updater.exe"
$upid = & $Rehearsal handoff $root $NewLight $NewVersion $old.Id
if ($LASTEXITCODE -ne 0) { throw "Preparazione dell'aggiornamento non riuscita" }
$updater = Get-Process -Id ([int]$upid)
[void]$old.CloseMainWindow()   # what the launcher does after handing over: it closes
if (-not $old.WaitForExit(30000)) { throw 'Il vecchio launcher non si è chiuso' }
$tu = Get-Date
if (-not $updater.WaitForExit(8 * 60 * 1000)) { Save-Logs $root 'aggiornamento'; throw 'GIMZZY Updater.exe non ha finito entro 8 minuti' }
$took = [int]((Get-Date) - $tu).TotalSeconds
Save-Logs $root 'aggiornamento'
Get-Content (Join-Path $ud 'logs\updater.log') | Write-Host
$result = Get-Content (Join-Path $ud 'launcher-update\last-update.ini') -Raw
Write-Host $result
if ($result -notmatch '(?m)^result = ok') { throw "Aggiornamento non confermato dopo $took s: la versione precedente è stata ripristinata" }
Write-Host "Aggiornamento confermato in $took s"

Step 'Nuova versione installata e in esecuzione'
foreach ($e in 'GIMZZY Launcher.exe', 'GIMZZY Updater.exe', 'APPLICA-FIX.exe') {
    $v = (Get-Item (Join-Path $root $e)).VersionInfo.ProductVersion
    if ($v -ne $NewVersion) { throw "$e riporta $v invece di $NewVersion" }
}
$running = @(Launchers $root)
if ($running.Count -ne 1) { throw "Launcher in esecuzione: $($running.Count), atteso 1" }
if ($running[0].CommandLine -notmatch '--post-update') { throw "Il launcher in esecuzione non è quello avviato dall'aggiornamento: $($running[0].CommandLine)" }
Start-Sleep -Seconds 20   # still running after its start-up work: no late failure, no hand-back
$running = @(Launchers $root)
if ($running.Count -ne 1) { throw 'Il nuovo launcher si è chiuso dopo la conferma' }
if ((Get-Content (Join-Path $ud 'launcher-update\last-update.ini') -Raw) -notmatch '(?m)^result = ok') { throw 'Esito cambiato dopo la conferma' }

Step "Dati dell'utente dopo l'aggiornamento"
$after = Snap $root
$diff = Compare-Snap $before $after
if ($diff) { $diff | Write-Host; throw "Dati dell'utente cambiati dall'aggiornamento: $($diff.Count)" }
Write-Host "Identici: $($after.Count) file (salvataggi, impostazioni, personalizzazione, cache shader, motore)"

Step 'Riavvio normale della nuova versione'
Close-Launchers $root
$t1 = Get-Date
$again = Start-Process -FilePath $exe -WorkingDirectory $root -PassThru
if (-not (Wait-Ready $root $t1 90)) { Save-Logs $root 'riavvio'; throw 'La nuova versione non si apre con un avvio normale' }
Start-Sleep -Seconds 10
if ($again.HasExited) { throw "La nuova versione si è chiusa da sola (codice $($again.ExitCode))" }
Close-Launchers $root
Save-Logs $root 'riavvio'
$final = Snap $root
$diff = Compare-Snap $before $final
if ($diff) { $diff | Write-Host; throw "Dati dell'utente cambiati dopo il riavvio: $($diff.Count)" }
Write-Host "Collaudo dell'aggiornamento $oldVersion -> $NewVersion superato."
