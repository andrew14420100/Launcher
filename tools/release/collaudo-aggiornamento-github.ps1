# Collaudo dopo la pubblicazione: un launcher già pubblicato, installato dal suo pacchetto completo con il profilo di un
# utente (impostazioni, personalizzazione, salvataggi, configurazioni del motore, cache shader, un secondo port attivo con
# il suo repository GitHub), trova da solo la nuova versione su GitHub, la scarica, ne verifica firma e SHA-256 e si
# aggiorna con il suo GIMZZY Updater.exe. Nessun passaggio è fatto al posto suo: è il percorso di un utente.
param(
    [Parameter(Mandatory)] [string]$From,      # versione installata, es. 2.0.0
    [Parameter(Mandatory)] [string]$Expect,    # versione che GitHub deve indicare come ultima, es. 2.0.1
    [Parameter(Mandatory)] [string]$Repo,      # owner/repo delle release
    [Parameter(Mandatory)] [string]$Out
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$Out = (New-Item -ItemType Directory -Force $Out).FullName
function Step($t) { Write-Host "`n== $t" }

function New-Png([string]$path, [int]$w, [int]$h, [System.Drawing.Color]$c) {
    $b = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($b); $g.Clear($c)
    $g.FillEllipse([System.Drawing.Brushes]::White, [int]($w / 4), [int]($h / 4), [int]($w / 2), [int]($h / 2)); $g.Dispose()
    $fmt = if ($path -like '*.jpg') { [System.Drawing.Imaging.ImageFormat]::Jpeg } else { [System.Drawing.Imaging.ImageFormat]::Png }
    $b.Save($path, $fmt); $b.Dispose()
}
function New-Ico([string]$path, [System.Drawing.Color]$c) {
    $png = "$path.png"; New-Png $png 256 256 $c
    $data = [IO.File]::ReadAllBytes($png); Remove-Item $png
    $ms = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $ms
    $w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]1)
    $w.Write([byte]0); $w.Write([byte]0); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32); $w.Write([UInt32]$data.Length); $w.Write([UInt32]22); $w.Write($data)
    [IO.File]::WriteAllBytes($path, $ms.ToArray())
}

# Every file of the user and of the engines; the launcher's own programs, logs and update keys aside. The register of
# the ports is compared by what it says (below), since a launcher may write it again with the same content.
function Snap([string]$root) {
    $skip = '^(UserData\\(logs|launcher-update|launcher-backups)\\|GIMZZY Launcher\.exe|GIMZZY Updater\.exe|APPLICA-FIX\.exe|LEGGIMI-LAUNCHER\.txt|UserData\\ports\.json)'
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
function Ports([string]$root) {
    $r = Get-Content -LiteralPath (Join-Path $root 'UserData\ports.json') -Raw | ConvertFrom-Json
    $lines = @("attivo: $($r.Active)", "impostazioni di: $($r.SettingsFor)")
    foreach ($p in @($r.Ports) | Sort-Object Id) { $lines += "port $($p.Id): $($p.Name) $($p.Version) in $($p.Root)\bin\$($p.Engine), repository $($p.Release) $($p.ReleaseTag), canale $($p.Channel), salvataggi $($p.SavesMode)" }
    $lines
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
    foreach ($f in 'UserData\logs\launcher.log', 'UserData\logs\updater.log', 'UserData\launcher-update\last-update.ini', 'UserData\ports.json', 'UserData\launcher.ini') {
        $p = Join-Path $root $f
        if (Test-Path $p) { Copy-Item $p (Join-Path $Out ("$tag-" + (Split-Path $p -Leaf))) -Force }
    }
}
# $value $null removes the key. Not typed [string]: PowerShell would turn $null into "", and an empty value reads as "off".
function Set-Ini([string]$file, [string]$key, $value) {
    $lines = @(Get-Content -LiteralPath $file | Where-Object { $_ -notmatch "^\s*$key\s*=" })
    if ($null -ne $value) { $lines += "$key = $value" }
    Set-Content -LiteralPath $file -Encoding UTF8 -Value $lines
}

trap { if ($root -and (Test-Path $root)) { Save-Logs $root 'errore'; Get-Content (Join-Path $root 'UserData\logs\launcher.log') -Tail 60 -ErrorAction SilentlyContinue | Write-Host }; break }

Step "Ultima release su GitHub"
$latest = Invoke-RestMethod "https://api.github.com/repos/$Repo/releases/latest" -Headers @{ Authorization = "Bearer $env:GH_TOKEN" }
if ($latest.tag_name -ne "v$Expect") { throw "GitHub indica come ultima $($latest.tag_name), non v$Expect" }
Write-Host "Ultima release: $($latest.tag_name) · $(@($latest.assets).Count) file"

Step "Installazione di GIMZZY Launcher $From dal pacchetto pubblicato"
$zip = Join-Path $env:RUNNER_TEMP "GIMZZY-Launcher-$From-FULL-win-x64.zip"
Invoke-WebRequest "https://github.com/$Repo/releases/download/v$From/GIMZZY-Launcher-$From-FULL-win-x64.zip" -OutFile $zip
$dest = Join-Path $env:RUNNER_TEMP "Utente prova\Desktop\GIMZZY $From"
if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
Expand-Archive -Path $zip -DestinationPath $dest
$root = Join-Path $dest 'GIMZZY Launcher'
$exe = Join-Path $root 'GIMZZY Launcher.exe'
$v = (Get-Item $exe).VersionInfo.ProductVersion
if ($v -ne $From) { throw "Il pacchetto $From contiene il launcher $v" }

Step 'Profilo di un utente'
$ud = Join-Path $root 'UserData'; $pers = Join-Path $ud 'Personalizzazione'; $data = Join-Path $ud 'data\7952987A'
New-Item -ItemType Directory -Force $pers, (Join-Path $data 'saves'), (Join-Path $root 'cache\pipelines') | Out-Null
$ini = Join-Path $ud 'launcher.ini'
Set-Content -LiteralPath $ini -Encoding UTF8 -Value @(
    '; GIMZZY Launcher - impostazioni del launcher (scritte automaticamente)', '',
    'game_dir = C:\Giochi di prova\Gioco assente', 'game_exe = ', 'after_launch = minimize', 'resolution = 3840x2160',
    'adv_memoriaeprestazioni = on', 'ports_update_install = off',
    # off while the profile is prepared; switched back to its default (on) for the update itself
    'launcher_update_auto = off')
$imgs = [ordered]@{}
foreach ($k in 'game_icon_small', 'game_icon_taskbar', 'game_icon_big', 'launcher_icon_exe', 'launcher_icon_taskbar', 'launcher_icon_alttab') {
    $f = "$k-20261206204700000.ico"; New-Ico (Join-Path $pers $f) ([System.Drawing.Color]::FromArgb(255, 200, 30, 120)); $imgs[$k] = $f
}
New-Png (Join-Path $pers 'logo-1.png') 1025 780 ([System.Drawing.Color]::DarkOrange); $imgs['logo'] = 'logo-1.png'
foreach ($k in 'cover', 'poster', 'home_bg', 'splash_bg') { $f = "$k-1.jpg"; New-Png (Join-Path $pers $f) 1920 1080 ([System.Drawing.Color]::SteelBlue); $imgs[$k] = $f }
$pini = @('; GIMZZY Launcher - personalizzazione', '', 'game_name = Gioco di prova', 'game_title = Gioco di prova',
    'launcher_name = Gioco di prova', 'sidebar_name = Gioco di prova', 'launcher_title = Gioco di prova', 'icon_mode = unico')
foreach ($k in $imgs.Keys) { $pini += "img_$k = $($imgs[$k])"; $pini += "src_$k = immagine.png" }
Set-Content -LiteralPath (Join-Path $pers 'personalizzazione.ini') -Encoding UTF8 -Value $pini
$rnd = New-Object Random 7
foreach ($n in 'Player', 'Player.bak', 'Profile') { $b = New-Object byte[] 65536; $rnd.NextBytes($b); [IO.File]::WriteAllBytes((Join-Path $data "saves\$n"), $b) }
$tpl = Get-Content (Join-Path $root 'bin\settings-template.ini') -Raw
$tpl = $tpl -replace '(?m)^upscaler = default', 'upscaler = dlss' -replace '(?m)^upscaler_mode = default', 'upscaler_mode = quality'
[IO.File]::WriteAllText((Join-Path $data 'settings.ini'), $tpl)
for ($i = 0; $i -lt 40; $i++) { $b = New-Object byte[] 4096; $rnd.NextBytes($b); [IO.File]::WriteAllBytes((Join-Path $root "cache\pipelines\$i.bin"), $b) }
$opt = Join-Path $root 'options.ini'
(Get-Content $opt) -replace '^frame_rate\s*=.*', 'frame_rate = 40' | Set-Content $opt
# a second port next to the one in bin\: the launcher finds it in ports\ and lists it
New-Item -ItemType Directory -Force (Join-Path $root 'ports\collaudo-secondo\bin') | Out-Null
Copy-Item (Join-Path $root 'bin\*') (Join-Path $root 'ports\collaudo-secondo\bin') -Recurse

Step "Primo avvio del launcher $From con il profilo"
$t0 = Get-Date
$p = Start-Process -FilePath $exe -WorkingDirectory $root -PassThru
if (-not (Wait-Ready $root $t0 90)) { Save-Logs $root 'avvio'; throw "Il launcher $From non si è aperto" }
Start-Sleep -Seconds 15
Close-Launchers $root

Step 'Secondo port attivo, con il suo repository GitHub'
$pj = Join-Path $ud 'ports.json'
$r = Get-Content -LiteralPath $pj -Raw | ConvertFrom-Json
$second = @($r.Ports) | Where-Object { $_.Root -eq 'ports\collaudo-secondo' }
if (-not $second) { throw "Il launcher $From non ha trovato il secondo port: $((Get-Content $pj -Raw))" }
$second.Release = 'gimzzy-collaudo/port-di-prova'; $second.ReleaseTag = 'v1.0.0'; $second.Name = 'Port di prova'
$r.Active = $second.Id
[IO.File]::WriteAllText($pj, ($r | ConvertTo-Json -Depth 32), (New-Object Text.UTF8Encoding $false))
$t1 = Get-Date
$p = Start-Process -FilePath $exe -WorkingDirectory $root -PassThru
if (-not (Wait-Ready $root $t1 90)) { Save-Logs $root 'profilo'; throw "Il launcher $From non si apre con il secondo port" }
Start-Sleep -Seconds 15
Close-Launchers $root
$portsBefore = Ports $root
$portsBefore | Write-Host
if (-not ($portsBefore -match 'repository gimzzy-collaudo/port-di-prova v1.0.0')) { throw "Il launcher $From non ha tenuto il repository associato" }
if ($portsBefore[0] -ne "attivo: $($second.Id)") { throw "Il launcher $From non ha tenuto il port attivo" }
$before = Snap $root
Write-Host "File dell'utente controllati: $($before.Count)"

Step "Aggiornamento dal launcher ${From}: controllo automatico su GitHub"
Set-Ini $ini 'launcher_update_auto' $null    # the default: updates found and installed by the launcher
$t2 = Get-Date
$p = Start-Process -FilePath $exe -WorkingDirectory $root -PassThru
if (-not (Wait-Ready $root $t2 90)) { Save-Logs $root 'aggiornamento'; throw "Il launcher $From non si è aperto" }
$done = $false
while (((Get-Date) - $t2).TotalMinutes -lt 12) {
    $res = Get-Content (Join-Path $ud 'launcher-update\last-update.ini') -Raw -ErrorAction SilentlyContinue
    $ver = (Get-Item $exe).VersionInfo.ProductVersion
    if ($res -match '(?m)^result = ok' -and $ver -eq $Expect -and @(Launchers $root | Where-Object { $_.CommandLine -match '--post-update' }).Count -eq 1) { $done = $true; break }
    if ($res -match '(?m)^result = (?!ok)') { break }
    Start-Sleep -Seconds 2
}
$took = [int]((Get-Date) - $t2).TotalSeconds
Save-Logs $root 'aggiornamento'
$log = Get-Content (Join-Path $ud 'logs\launcher.log')
$log | Where-Object { $_ -match 'launcher update|downloaded and verified|post-update|update' } | Select-Object -Last 30 | Write-Host
Get-Content (Join-Path $ud 'logs\updater.log') -ErrorAction SilentlyContinue | Write-Host
if (-not $done) { throw "Aggiornamento a $Expect non completato in $took s (launcher $((Get-Item $exe).VersionInfo.ProductVersion)): $res" }
if (-not ($log -match "launcher update available $([regex]::Escape($Expect))")) { throw "Il launcher $From non ha registrato la versione $Expect trovata su GitHub" }
if (-not ($log -match "launcher $([regex]::Escape($Expect)) downloaded and verified")) { throw 'Download e verifica della firma non registrati' }
Write-Host "Aggiornamento $From -> $Expect dal launcher, confermato in $took s"
foreach ($e in 'GIMZZY Launcher.exe', 'GIMZZY Updater.exe', 'APPLICA-FIX.exe') {
    $v = (Get-Item (Join-Path $root $e)).VersionInfo.ProductVersion
    if ($v -ne $Expect) { throw "$e riporta $v invece di $Expect" }
}
Start-Sleep -Seconds 20
if (@(Launchers $root).Count -ne 1) { throw 'Il nuovo launcher si è chiuso dopo la conferma' }

Step "Dati dell'utente dopo l'aggiornamento"
Close-Launchers $root
$after = Snap $root
$diff = Compare-Snap $before $after
if ($diff) { $diff | Write-Host; throw "Dati dell'utente cambiati dall'aggiornamento: $($diff.Count)" }
$portsAfter = Ports $root
if (Compare-Object $portsBefore $portsAfter) { Compare-Object $portsBefore $portsAfter | Format-Table | Out-String | Write-Host; throw 'Port, port attivo o repository associati cambiati' }
Write-Host "Identici: $($after.Count) file (impostazioni, personalizzazione, salvataggi, configurazioni del motore, cache shader, port)"
$portsAfter | Write-Host

Step 'Riavvio normale della nuova versione'
$t3 = Get-Date
$seen = @(Get-Content (Join-Path $ud 'logs\launcher.log')).Count
$again = Start-Process -FilePath $exe -WorkingDirectory $root -PassThru
if (-not (Wait-Ready $root $t3 90)) { Save-Logs $root 'riavvio'; throw 'La nuova versione non si apre con un avvio normale' }
Start-Sleep -Seconds 15
if ($again.HasExited) { throw "La nuova versione si è chiusa da sola (codice $($again.ExitCode))" }
$fresh = @(Get-Content (Join-Path $ud 'logs\launcher.log')) | Select-Object -Skip $seen
Close-Launchers $root
Save-Logs $root 'riavvio'
if ($fresh -match 'launcher update available') { throw "La nuova versione propone ancora un aggiornamento: $($fresh -match 'launcher update available')" }
$diff = Compare-Snap $before (Snap $root)
if ($diff) { $diff | Write-Host; throw "Dati dell'utente cambiati dopo il riavvio: $($diff.Count)" }
if (Compare-Object $portsBefore (Ports $root)) { throw 'Port cambiati dopo il riavvio' }
Write-Host "Aggiornamento dal launcher $From a $Expect superato, dati dell'utente intatti."
