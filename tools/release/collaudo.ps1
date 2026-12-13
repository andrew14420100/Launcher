# Collaudo su Windows del pacchetto completo: lo estrae come farebbe un utente (cartella con spazi),
# controlla versioni e firme degli eseguibili ed esegue il self-test integrato del launcher, che
# verifica motore, DLL, integrità di bin, salvataggi, fix, personalizzazione e aggiornamenti.
param(
    [Parameter(Mandatory)] [string]$Full,
    [string]$Report = 'selftest.txt',
    [switch]$ExpectSigned,
    [int]$TimeoutMinutes = 20
)
$ErrorActionPreference = 'Stop'
$dest = Join-Path $env:RUNNER_TEMP 'Disco con spazi\Nuova installazione'
if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
Expand-Archive -Path $Full -DestinationPath $dest
$root = Join-Path $dest 'GIMZZY Launcher'
$exes = 'GIMZZY Launcher.exe', 'GIMZZY Updater.exe', 'APPLICA-FIX.exe' | ForEach-Object { Join-Path $root $_ }

$versions = $exes | ForEach-Object { (Get-Item $_).VersionInfo.ProductVersion } | Sort-Object -Unique
if (@($versions).Count -ne 1) { throw "Gli eseguibili hanno versioni diverse: $($versions -join ', ')" }
Write-Host "Eseguibili alla versione $versions"

foreach ($exe in $exes) {
    $sig = Get-AuthenticodeSignature $exe
    Write-Host ("{0}: firma {1} {2}" -f (Split-Path $exe -Leaf), $sig.Status, $sig.SignerCertificate.Subject)
    if ($ExpectSigned -and $sig.Status -ne 'Valid') { throw "$exe non ha una firma Authenticode valida ($($sig.Status))" }
}

$larp = Join-Path $root 'bin\larp.exe'
$out = & $larp --version 2>&1
if ($LASTEXITCODE -ne 0) { throw "bin\larp.exe --version non riuscito ($LASTEXITCODE): $out" }
Write-Host "Motore: $($out | Select-Object -Last 1)"

$reportPath = Join-Path (Get-Location) $Report
$p = Start-Process -FilePath $exes[0] -ArgumentList '--selftest', "`"$reportPath`"" -WorkingDirectory $root -PassThru
if (-not $p.WaitForExit($TimeoutMinutes * 60 * 1000)) { $p.Kill(); throw "Self-test oltre $TimeoutMinutes minuti" }
if (Test-Path $reportPath) { Get-Content $reportPath | Write-Host }
if ($p.ExitCode -ne 0) {
    Get-ChildItem (Join-Path $root 'UserData\logs') -File -Filter *.log -ErrorAction SilentlyContinue | ForEach-Object {
        Write-Host "== $($_.FullName)"; Get-Content $_.FullName -Tail 80 | Write-Host
    }
    Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = '.NET Runtime', 'Application Error'; StartTime = (Get-Date).AddMinutes(-30) } -MaxEvents 3 -ErrorAction SilentlyContinue |
        ForEach-Object { Write-Host "== evento $($_.ProviderName)"; Write-Host $_.Message }
    throw "Self-test del launcher non superato (codice $($p.ExitCode))"
}
if (Test-Path (Join-Path $root 'UserData\Salvataggi')) {
    $left = Get-ChildItem (Join-Path $root 'UserData\Salvataggi') -Recurse -File
    if ($left) { throw "Il self-test ha lasciato salvataggi di prova: $($left.Count) file" }
}
# A normal start of the window, as a user double-clicking it: it must open, settle and stay up without errors.
$log = Join-Path $root 'UserData\logs\launcher.log'
$seen = if (Test-Path $log) { (Get-Item $log).Length } else { 0 }
$p = Start-Process -FilePath $exes[0] -WorkingDirectory $root -PassThru
$until = (Get-Date).AddSeconds(90); $fresh = ''
function Read-Fresh { if (-not (Test-Path $log)) { return '' }
    $s = [IO.File]::Open($log, 'Open', 'Read', 'ReadWrite,Delete')
    try { [void]$s.Seek($(if ($s.Length -ge $seen) { $seen } else { 0 }), 'Begin'); (New-Object IO.StreamReader($s)).ReadToEnd() } finally { $s.Dispose() } }
while (-not $p.HasExited -and (Get-Date) -lt $until) {
    $fresh = Read-Fresh
    if ($fresh -match 'ui ready in (\d+) ms') { break }
    Start-Sleep -Milliseconds 300
}
if ($fresh -match 'ui ready in (\d+) ms(.*)') { Write-Host "Finestra pronta in $($Matches[1]) ms$($Matches[2])"; Start-Sleep -Seconds 15; $fresh = Read-Fresh }
$alive = -not $p.HasExited
if ($alive) { [void]$p.CloseMainWindow(); if (-not $p.WaitForExit(15000)) { $p.Kill() } }
$faults = @($fresh -split "`r?`n" | Where-Object { $_ -match '^\S+ \S+\s+(ui error|start|unhandled): ' })
if (-not $alive -or $fresh -notmatch 'ui ready in' -or $faults.Count) {
    Write-Host '== registro dell''avvio'; Write-Host $fresh
    throw "Avvio normale della finestra non riuscito (aperta: $alive, errori: $($faults.Count))"
}
Write-Host 'Avvio normale della finestra riuscito, nessun errore in 15 s di funzionamento'

# The updater's restart after an update must confirm the new version even where the engine is missing:
# otherwise the previous version is put back and downloads the same update again, round and round.
$bare = Join-Path $env:RUNNER_TEMP 'Cartella senza motore'
if (Test-Path $bare) { Remove-Item $bare -Recurse -Force }
New-Item -ItemType Directory $bare | Out-Null
$exes | ForEach-Object { Copy-Item $_ $bare }
$health = Join-Path $bare 'health.txt'
$p = Start-Process -FilePath (Join-Path $bare 'GIMZZY Launcher.exe') -ArgumentList '--post-update', "`"$health`"" -WorkingDirectory $bare -PassThru
$until = (Get-Date).AddSeconds(120)
while (-not (Test-Path $health) -and -not $p.HasExited -and (Get-Date) -lt $until) { Start-Sleep -Milliseconds 300 }
$answer = if (Test-Path $health) { (Get-Content $health -Raw).Trim() } else { $null }
if (-not $p.HasExited) { $p.Kill() }
if ($answer -ne "ok $versions") {
    Get-ChildItem (Join-Path $bare 'UserData') -Recurse -File -Filter *.log -ErrorAction SilentlyContinue | ForEach-Object {
        Write-Host "== $($_.FullName)"; Get-Content $_.FullName -Tail 80 | Write-Host
    }
    throw "Riavvio dopo l'aggiornamento senza motore non confermato (risposta: '$answer', uscita: $(if ($p.HasExited) { $p.ExitCode }))" }
Write-Host "Riavvio dopo l'aggiornamento confermato anche senza motore: $answer"

Write-Host 'Collaudo superato.'
