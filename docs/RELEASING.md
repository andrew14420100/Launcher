# Pubblicare una versione del launcher

## Ogni versione

1. In un branch aggiorna `<Version>` in `Directory.Build.props` (SemVer: correzioni → patch,
   funzioni → minor, cambi incompatibili → major) e `assemblyIdentity` in `launcher/app.manifest`.
2. Aggiungi in `CHANGELOG.md` la sezione `## [X.Y.Z] - AAAA-MM-GG`: diventa la nota della release
   e il testo «Novità» mostrato nel launcher.
3. Apri la pull request e uniscila in `main` quando la CI è verde.

Non serve altro. [release.yml](../.github/workflows/release.yml) parte a ogni push in `main`; se
la versione di `Directory.Build.props` non è ancora pubblicata:

1. controlla che sia `X.Y.Z`, presente nel changelog e successiva all'ultima release;
2. esegue la CI completa e CodeQL;
3. compila i tre programmi su Windows e ne controlla la versione;
4. li firma con Authenticode tramite SignPath, se configurato ([CODE-SIGNING.md](CODE-SIGNING.md));
5. compila l'installer `GIMZZY-Launcher-Setup-X.Y.Z-win-x64.exe` con Inno Setup
   (`installer/Launcher-Installer.iss`, installazione per-utente in
   `%LOCALAPPDATA%\Programs\GIMZZY Launcher`) e lo collauda con installazione e
   disinstallazione silenziose in una cartella temporanea;
6. crea il pacchetto leggero e quello completo (`tools/release/package.py`), estrae il completo
   in una cartella con spazi ed esegue il self-test integrato del launcher su Windows
   (`tools/release/collaudo.ps1`): motore e DLL, integrità di `bin`, salvataggi, fix,
   personalizzazione, aggiornamenti del motore;
7. scrive e firma `launcher-update.json` (che punta solo al pacchetto leggero) e collauda la
   release con il codice del launcher (`tools/release/verify`): firma, hash, installazione da
   zero dal pacchetto completo, aggiornamento automatico e reimportazione del motore su
   un'installazione con salvataggi, cache e impostazioni, che devono restare identici;
8. pubblica la release come «latest» con l'installer, i due ZIP, `SHA256SUMS.txt` (che copre
   anche l'installer), il manifesto e la firma,
   solo dopo aver caricato tutti i file.

Se un passaggio fallisce non viene pubblicato nulla e i launcher installati non vedono nulla.
Dopo la correzione basta un nuovo push in `main`, oppure *Actions → Release → Run workflow*.
Un tag `vX.Y.Z` spinto a mano avvia lo stesso processo.

## Aggiornare il motore del pacchetto completo

Vedi [distribution/README.md](../distribution/README.md). Il motore installato dagli utenti si
aggiorna a parte, con i pacchetti del motore (`package/UPDATES-FORMAT.txt`).

## La chiave di firma degli aggiornamenti

Il manifesto è firmato con il secret `LAUNCHER_SIGNING_KEY` (RSA-3072); la chiave pubblica è in
`tools/launcher-signing-public.pem` e compilata in `UpdateSource.GitHub()`. Il test
`PublicKeyInRepositoryMatchesTheOneBuiltIntoTheLauncher` segnala se i due valori divergono.
Conserva una copia della chiave privata fuori da GitHub. Per sostituirla segui la procedura in
[SECURITY.md](../SECURITY.md#sostituire-la-chiave-di-firma).

## Requisito minimo

Se una versione richiede che prima sia installata una versione intermedia, aggiungi
`--min-version X.Y.Z` alla chiamata di `tools/release/manifest.py` nel workflow: i launcher più
vecchi mostreranno un messaggio invece di aggiornarsi.
