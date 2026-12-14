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
$Out = (New-Item -ItemType Directory -Force $Out).FullName   # absolute: the launcher writes its reports there from its own folder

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
# What the register of the ports says about the user's ports: every field but the engine scan the launcher keeps as a
# cache (size, date and options of the program, read again when the file's date changes) and the result of the last probe.
function Port-Facts([string]$file) {
    $r = Get-Content -LiteralPath $file -Raw | ConvertFrom-Json
    $lines = @("attivo: $($r.Active)", "impostazioni di: $($r.SettingsFor)", "ultimo avvio: $($r.LastRun)")
    foreach ($p in @($r.Ports) | Sort-Object Id) {
        $f = $p | Select-Object * -ExcludeProperty Profile, Verified, VerifiedNote
        $lines += "port $($p.Id): " + ($f | ConvertTo-Json -Depth 8 -Compress)
    }
    $lines
}
function Compare-Snap($a, $b) {
    $diff = @()
    foreach ($k in $a.Keys) {
        if (-not $b.Contains($k)) { $diff += "sparito: $k" }
        elseif ($a[$k] -ne $b[$k]) {
            if ($k -eq 'UserData\ports.json' -and $portsBefore) {
                $now = Port-Facts (Join-Path $root $k)
                $cmp = Compare-Object $portsBefore $now
                $tag = "registro-$((Get-Date).ToString('HHmmss'))"
                Copy-Item (Join-Path $root $k) (Join-Path $Out "$tag.json")
                Write-Host "UserData\ports.json riscritto (salvato come $tag.json; prima: registro-prima.json):"
                Compare-Object (Get-Content (Join-Path $Out 'registro-prima.json')) (Get-Content (Join-Path $Out "$tag.json")) | ForEach-Object { "  $($_.SideIndicator) $($_.InputObject)" } | Write-Host
                if ($cmp) { $cmp | ForEach-Object { "  $($_.SideIndicator) $($_.InputObject)" } | Write-Host; $diff += "cambiato nei port: $k" }
                else { Write-Host '  port, versioni, cartelle, repository, port attivo e impostazioni attribuite identici' }
            }
            else { $diff += "cambiato: $k" }
        }
    }
    # the files a newer launcher may add: the guide it writes into the pictures folder (Immagini\LEGGIMI.txt) and, from 2.0,
    # its register of ports (UserData\ports.json, checked on its own by Test-PortRegister); anything else new counts
    foreach ($k in $b.Keys) { if (-not $a.Contains($k) -and $k -ne 'Immagini\LEGGIMI.txt' -and $k -ne 'UserData\ports.json') { $diff += "nuovo: $k" } }
    $diff
}

# A register written by the update must describe the engine already there, adopted with the user's settings as they are:
# one port, the one in bin\, active, and the settings in place marked as its own (so nothing is reset to defaults later).
function Test-PortRegister([string]$root, $before) {
    $f = Join-Path $root 'UserData\ports.json'
    if (-not (Test-Path $f)) { return }
    if ($before.Contains('UserData\ports.json')) { return }   # already there before: compared like every other file
    $r = Get-Content -LiteralPath $f -Raw | ConvertFrom-Json
    $p = @($r.Ports)
    if ($p.Count -ne 1) { throw "Registro dei port con $($p.Count) port invece di 1" }
    if ($p[0].Root -ne '.' -or $p[0].Engine -ne 'larp.exe') { throw "Registro dei port: port inatteso ($($p[0].Root)\bin\$($p[0].Engine))" }
    if ($r.Active -ne $p[0].Id) { throw "Registro dei port: port attivo '$($r.Active)' invece di '$($p[0].Id)'" }
    if (-not $r.SettingsFor) { throw 'Registro dei port: le impostazioni presenti non sono attribuite al motore installato' }
    Write-Host "Registro dei port creato: $($p[0].Name) $($p[0].Version), attivo, impostazioni dell'utente adottate"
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
function Updaters([string]$root) {
    Get-CimInstance Win32_Process -Filter "Name = 'GIMZZY Updater.exe'" | Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith($root, [StringComparison]::OrdinalIgnoreCase) }
}
function Save-Logs([string]$root, [string]$tag) {
    foreach ($f in 'UserData\logs\launcher.log', 'UserData\logs\updater.log', 'UserData\launcher-update\last-update.ini') {
        $p = Join-Path $root $f
        if (Test-Path $p) { Copy-Item $p (Join-Path $Out ("$tag-" + (Split-Path $p -Leaf))) -Force }
    }
}

# whatever fails, the logs of the installation under test go with the report
trap {
    if ($root -and (Test-Path $root)) {
        Save-Logs $root 'errore'
        Get-ChildItem -LiteralPath (Join-Path $root 'UserData\launcher-update') -Recurse -Force -ErrorAction SilentlyContinue | Select-Object FullName, Length, LastWriteTime | Format-Table -AutoSize | Out-String -Width 300 | Write-Host
        Get-Content (Join-Path $root 'UserData\logs\updater.log') -ErrorAction SilentlyContinue | Write-Host
    }
    break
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
$pj = Join-Path $root 'UserData\ports.json'
$portsBefore = if (Test-Path $pj) { Copy-Item $pj (Join-Path $Out 'registro-prima.json'); Port-Facts $pj } else { $null }
Write-Host "File dell'utente controllati: $($before.Count)"

Step "Aggiornamento $oldVersion -> $NewVersion con GIMZZY Updater.exe"
# the launcher running now (it may have restarted itself at start-up to apply the custom exe icon)
$running = @(Launchers $root)
if ($running.Count -ne 1) { throw "Launcher in esecuzione prima dell'aggiornamento: $($running.Count), atteso 1" }
$oldPid = [int]$running[0].ProcessId
if ($oldPid -ne $old.Id) { Write-Host "Il launcher si è riavviato all'apertura: pid $($old.Id) -> $oldPid" }
$pidFile = Join-Path $Out 'updater.pid'; $hoLog = Join-Path $Out 'handoff.txt'
$ho = Start-Process -FilePath $Rehearsal -ArgumentList @('handoff', "`"$root`"", "`"$NewLight`"", $NewVersion, $oldPid, "`"$pidFile`"") -RedirectStandardError $hoLog -PassThru
$ho.WaitForExit()
Get-Content $hoLog | Write-Host
if ($ho.ExitCode -ne 0) { throw "Preparazione dell'aggiornamento non riuscita (codice $($ho.ExitCode))" }
$upid = Get-Content $pidFile
$oldProc = Get-Process -Id $oldPid
[void]$oldProc.CloseMainWindow()   # what the launcher does after handing over: it closes
if (-not $oldProc.WaitForExit(30000)) { throw 'Il vecchio launcher non si è chiuso' }
$tu = Get-Date
while (@(Updaters $root).Count -gt 0 -and ((Get-Date) - $tu).TotalMinutes -lt 8) { Start-Sleep -Milliseconds 500 }
if (@(Updaters $root).Count -gt 0) { Save-Logs $root 'aggiornamento'; throw 'GIMZZY Updater.exe non ha finito entro 8 minuti' }
$took = [int]((Get-Date) - $tu).TotalSeconds
Save-Logs $root 'aggiornamento'
Get-Content (Join-Path $ud 'logs\updater.log') -ErrorAction SilentlyContinue | Write-Host
$result = Get-Content (Join-Path $ud 'launcher-update\last-update.ini') -Raw -ErrorAction SilentlyContinue
if (-not $result) { throw "GIMZZY Updater.exe è terminato senza scrivere l'esito (pid $upid)" }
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
Test-PortRegister $root $before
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
Test-PortRegister $root $before
Write-Host "Aggiornamento $oldVersion -> $NewVersion superato."

# The launcher's own diagnostics of the graphics page (a window-less mode of the launcher), with changes made as
# the page makes them and read back from the file the engine reads.
function Graphics([string]$tag, [string[]]$set) {
    $file = Join-Path $Out "grafica-$tag.txt"
    $p = Start-Process -FilePath $exe -ArgumentList (@('--graphics-dump', "`"$file`"") + $set) -WorkingDirectory $root -PassThru -Wait
    $text = Get-Content -LiteralPath $file -Raw
    ($text -split "`n" | Where-Object { $_ -notmatch '^  ' }) -join "`n" | Write-Host
    if ($p.ExitCode -ne 0) { throw "Impostazioni grafiche ($tag): controllo non superato, codice $($p.ExitCode)" }
    if ($text -notmatch '(?m)^opzioni del motore: (\d+)' -or [int]$Matches[1] -lt 90) { throw "Impostazioni grafiche ($tag): opzioni del motore mancanti" }
    $text
}
function Saves-Hash { (Get-ChildItem -LiteralPath (Join-Path $data 'saves') -File | Sort-Object Name | Get-FileHash -Algorithm SHA256 | ForEach-Object Hash) -join ',' }

Step 'Impostazioni grafiche con il motore del pacchetto'
$g = Graphics 'pacchetto' @('texture_detail=full')
if ($g -notmatch '(?m)^  \[.*\] upscaler = dlss ' -or $g -notmatch '(?m)^  \[.*\] upscaler_mode = quality ') { throw "Le scelte grafiche dell'utente non sono state lette" }

Step 'Motore con la struttura del port 3.0.0 (senza settings-template.ini né version.ini)'
$port = Join-Path $env:RUNNER_TEMP "port-3.0.0-$oldVersion"
if (Test-Path $port) { Remove-Item $port -Recurse -Force }
$pbin = Join-Path $port 'gizmmy-3.0.0\bin'
New-Item -ItemType Directory -Force $pbin, (Join-Path $port 'gizmmy-3.0.0\d') | Out-Null
Copy-Item (Join-Path $root 'bin\*') $pbin -Recurse
Remove-Item (Join-Path $pbin 'settings-template.ini'), (Join-Path $pbin 'version.ini') -ErrorAction SilentlyContinue
foreach ($f in 'menu.ps1', 'launch.ps1', 'configure.ps1') { Set-Content (Join-Path $pbin $f) '# collaudo' }
Set-Content (Join-Path $port 'gizmmy-3.0.0\play.cmd') '@powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0bin\menu.ps1" %*'
Set-Content (Join-Path $port 'gizmmy-3.0.0\change-cache.cmd') '@powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0bin\launch.ps1" -ChooseCache'
$portZip = "$port.zip"; if (Test-Path $portZip) { Remove-Item $portZip }
Compress-Archive -Path (Join-Path $port '*') -DestinationPath $portZip
$savesBefore = Saves-Hash
$settingsBefore = Get-FileHash -LiteralPath (Join-Path $data 'settings.ini') -Algorithm SHA256
& $Rehearsal install-engine $root $portZip 2>&1 | Tee-Object -FilePath (Join-Path $Out 'motore-3.0.0.txt') | Write-Host
if ($LASTEXITCODE -ne 0) { throw 'Importazione del motore 3.0.0 non riuscita' }
if (Test-Path (Join-Path $root 'bin\settings-template.ini')) { throw 'Il motore importato doveva essere senza settings-template.ini' }
if ((Saves-Hash) -ne $savesBefore) { throw "Salvataggi cambiati dall'importazione del motore" }
$g = Graphics 'port-3.0.0' @()
if ($g -notmatch '(?m)^  \[.*\] upscaler = dlss ' -or $g -notmatch '(?m)^  \[.*\] texture_detail = full ') { throw 'Le scelte grafiche non sono state conservate con il motore 3.0.0' }

Step 'Port 3.0.0, primo avvio senza settings.ini: scelta manuale e configurazione automatica'
Remove-Item (Join-Path $data 'settings.ini')
$g = Graphics 'port-3.0.0-nuovo' @('upscaler=fsr', 'graphics_quality_preset=default', 'auto')
if ($g -notmatch 'opzioni da modello incluso nel launcher') { throw 'Senza settings.ini e senza il modello in bin le opzioni non vengono dal modello incluso nel launcher' }
if (-not (Test-Path (Join-Path $data 'settings.ini'))) { throw 'settings.ini non scritto' }
if ($g -notmatch 'configurazione automatica:') { throw 'Configurazione automatica non eseguita' }
$written = Get-Content (Join-Path $data 'settings.ini') -Raw
if ($written -notmatch '(?m)^upscaler = \w+' -or $written -notmatch '(?m)^; ') { throw 'settings.ini scritto senza le opzioni o senza le descrizioni del motore' }
if ((Saves-Hash) -ne $savesBefore) { throw 'Salvataggi cambiati dalle impostazioni grafiche' }

Step 'Launcher aperto con il motore 3.0.0'
$t2 = Get-Date
$p3 = Start-Process -FilePath $exe -WorkingDirectory $root -PassThru
if (-not (Wait-Ready $root $t2 90)) { Save-Logs $root 'port-3.0.0'; throw 'Il launcher non si apre con il motore 3.0.0' }
Start-Sleep -Seconds 5
if ($p3.HasExited) { throw "Il launcher si è chiuso con il motore 3.0.0 (codice $($p3.ExitCode))" }
Close-Launchers $root
Save-Logs $root 'port-3.0.0'
Write-Host "Collaudo dell'aggiornamento $oldVersion -> $NewVersion e delle impostazioni grafiche superato."
