# Misure del launcher su Windows, sempre nelle stesse condizioni, per confrontare le versioni: tempo al primo
# fotogramma (avvio a freddo e a caldo), memoria dopo l'avvio, CPU consumata a riposo con la finestra aperta.
# Su un runner senza GPU i numeri valgono per il confronto tra versioni, non come valori assoluti di un PC da gioco.
param(
    [Parameter(Mandatory)] [string]$Full,     # pacchetto completo da misurare
    [Parameter(Mandatory)] [string]$Report,   # file dei risultati (testo, una riga per misura)
    [int]$Runs = 5,
    [int]$IdleSeconds = 30,
    [switch]$Attribute                        # also measure each effects quality on its own (launcher 2.0 and later)
)
$ErrorActionPreference = 'Stop'
$name = [IO.Path]::GetFileNameWithoutExtension($Full)
$dest = Join-Path $env:RUNNER_TEMP "benchmark\$name"
if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
Expand-Archive -Path $Full -DestinationPath $dest
$root = Join-Path $dest 'GIMZZY Launcher'
$exe = Join-Path $root 'GIMZZY Launcher.exe'
$version = (Get-Item $exe).VersionInfo.ProductVersion

function Measure-Start {
    $out = Join-Path $env:RUNNER_TEMP "measure-$([guid]::NewGuid()).txt"
    $p = Start-Process -FilePath $exe -ArgumentList @('--measure', "`"$out`"") -WorkingDirectory $root -PassThru
    if (-not $p.WaitForExit(90000)) { $p.Kill(); throw "Il launcher $version non ha completato la misura entro 90 s" }
    $m = @{}; foreach ($l in Get-Content $out) { $k, $v = $l -split '=', 2; $m[$k] = [double]$v }
    Remove-Item $out; $m
}
function Median($xs) { $s = @($xs | Sort-Object); $s[[int][math]::Floor(($s.Count - 1) / 2)] }

$lines = @("versione = $version")
$first = Measure-Start   # the first start of a fresh folder also creates UserData and reads the hardware
$lines += "avvio_a_freddo_primo_fotogramma_ms = $($first.first_frame_ms)"
$warm = @(); for ($i = 0; $i -lt $Runs; $i++) { $warm += Measure-Start }
$lines += "avvio_a_caldo_primo_fotogramma_ms_mediana = $(Median ($warm | ForEach-Object { $_.first_frame_ms }))"
$lines += "avvio_a_caldo_primo_fotogramma_ms_valori = $(($warm | ForEach-Object { $_.first_frame_ms }) -join ', ')"
$lines += "memoria_working_set_mb_mediana = $(Median ($warm | ForEach-Object { $_.working_set_mb }))"
$lines += "memoria_privata_mb_mediana = $(Median ($warm | ForEach-Object { $_.private_mb }))"
$lines += "cpu_prime_6_s_dopo_il_primo_fotogramma_ms_mediana = $(Median ($warm | ForEach-Object { $_.cpu_ms }))"
# where the start goes, part by part (versions that log their start parts)
foreach ($k in @($warm[0].Keys | Where-Object { $_ -like 'parte_*' } | Sort-Object)) {
    $lines += "avvio_a_caldo_$($k)_mediana = $(Median ($warm | ForEach-Object { $_[$k] }))"
}

# where the time and memory go: the same starts with each effects quality forced, to attribute the cost of the glass;
# the version itself is measured above with its settings as they come (Automatica)
$ini = Join-Path $root 'UserData\launcher.ini'
if ($Attribute) {
    $had = Test-Path $ini
    $saved = if ($had) { Get-Content -LiteralPath $ini -Raw } else { '' }
    foreach ($q in 'liquido', 'leggero', 'opaco') {
        $kept = ($saved -split "`r?`n" | Where-Object { $_ -notmatch '^\s*material\s*=' }) -join "`n"
        Set-Content -LiteralPath $ini -Value ($kept.TrimEnd() + "`nmaterial = $q`n") -NoNewline
        $m = @(); for ($i = 0; $i -lt 3; $i++) { $m += Measure-Start }
        $lines += "effetti_${q}_primo_fotogramma_ms_mediana = $(Median ($m | ForEach-Object { $_.first_frame_ms }))"
        $lines += "effetti_${q}_working_set_mb_mediana = $(Median ($m | ForEach-Object { $_.working_set_mb }))"
    }
    if ($had) { Set-Content -LiteralPath $ini -Value $saved -NoNewline } else { Remove-Item -LiteralPath $ini }
}

# a long use compressed: every page opened 10 times; the memory after each round must level off, not keep climbing
if ($Attribute) {
    $out = Join-Path $env:RUNNER_TEMP "soak-$([guid]::NewGuid()).txt"
    $p = Start-Process -FilePath $exe -ArgumentList @('--soak', "`"$out`"", '10', '--hold') -WorkingDirectory $root -PassThru
    $deadline = (Get-Date).AddMinutes(10)
    while (-not (Test-Path $out) -and -not $p.HasExited -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 500 }
    if (-not (Test-Path $out)) { if (-not $p.HasExited) { $p.Kill() }; throw 'Prova di durata non completata entro 10 minuti' }
    Start-Sleep -Seconds 1
    # the launcher stays open after the soak: what still holds the pages it left, read from its heap
    $tool = Join-Path $PSScriptRoot '..\leakroots\leakroots.csproj'
    if (-not $p.HasExited -and (Test-Path $tool)) {
        try { dotnet run --project $tool -c Release -- $p.Id 2>&1 | ForEach-Object { Write-Host $_ } } catch { Write-Host "radici: analisi non riuscita: $($_.Exception.Message)" }
    }
    New-Item -ItemType File -Path "$out.done" -Force | Out-Null
    if (-not $p.WaitForExit(60000)) { $p.Kill() }
    $soak = Get-Content $out; Remove-Item $out, "$out.done" -ErrorAction SilentlyContinue
    $soak | ForEach-Object { $lines += "durata: $_"; Write-Host "durata: $_" }
    if ($soak -match '^errore') { throw "Prova di durata: $soak" }
    $priv = @($soak | Where-Object { $_ -match 'privata_mb=(\d+)' } | ForEach-Object { [int]([regex]::Match($_, 'privata_mb=(\d+)').Groups[1].Value) })
    # the first rounds fill caches (pages, blurred copies); from the third on the memory must stay within 15%
    if ($priv.Count -ge 6 -and $priv[-1] -gt $priv[3] * 1.15) { throw "Possibile perdita di memoria: privata $($priv[3]) MB al giro 3, $($priv[-1]) MB all'ultimo" }
}

# at rest: the window open on the Home, nobody touching it
$p = Start-Process -FilePath $exe -WorkingDirectory $root -PassThru
Start-Sleep -Seconds 15
$p.Refresh(); $c0 = $p.TotalProcessorTime.TotalMilliseconds
Start-Sleep -Seconds $IdleSeconds
$p.Refresh(); $c1 = $p.TotalProcessorTime.TotalMilliseconds
$lines += "cpu_a_riposo_percento_di_un_core = $([math]::Round(($c1 - $c0) / ($IdleSeconds * 10), 2))"
$lines += "memoria_a_riposo_working_set_mb = $($p.WorkingSet64 -shr 20)"
[void]$p.CloseMainWindow(); if (-not $p.WaitForExit(20000)) { $p.Kill() }

$lines | Set-Content -Encoding UTF8 $Report
$lines | Write-Host
