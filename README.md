# GIMZZY Launcher

Launcher portatile per Windows 10/11 x64 che avvia `larp` (build GIMZZY) con contenuti forniti
dall'utente. Gestisce impostazioni grafiche, controller, salvataggi, personalizzazione, fix del
motore e aggiornamenti. Progetto indipendente e non ufficiale: il repository non contiene file di
gioco, chiavi o materiale di terze parti non redistribuibile.

## Scaricare

Ogni [release](https://github.com/andrew14420100/Launcher/releases/latest) contiene l'installer e due pacchetti:

| File | Per chi | Contenuto |
|---|---|---|
| `GIMZZY-Launcher-Setup-X.Y.Z-win-x64.exe` | nuove installazioni (consigliato) | installer completo: doppio clic e si installa per il tuo utente, senza permessi di amministratore |
| `GIMZZY-Launcher-X.Y.Z-FULL-win-x64.zip` | nuove installazioni | launcher, updater, APPLICA-FIX, motore `bin` con le librerie ridistribuibili, testi, sorgente GPL del motore |
| `GIMZZY-Launcher-X.Y.Z-win-x64.zip` | aggiornamenti | solo i tre programmi (meno di 1 MB): è quello che scarica l'aggiornamento automatico |

Accanto ci sono `SHA256SUMS.txt`, il manifesto `launcher-update.json` e la sua firma.

**Nuova installazione:** scarica `GIMZZY-Launcher-Setup-X.Y.Z-win-x64.exe`, fai doppio clic e
segui la procedura: installa in `%LOCALAPPDATA%\Programs\GIMZZY Launcher` (cartella del tuo
utente, scrivibile, così aggiornamenti, port e salvataggi funzionano senza permessi di
amministratore), crea il collegamento nel menu Start e alla fine avvia il launcher. In
alternativa estrai il pacchetto FULL in una cartella tua (non in Programmi), su qualsiasi
disco, e avvia `GIMZZY Launcher.exe`. Non serve nessuna versione precedente.

**Dalla 1.2.0:** chiudi il launcher e copia i tre programmi del pacchetto leggero nella cartella
che lo contiene già, sostituendo quelli presenti. Dalla 1.3.0 in poi il launcher si aggiorna da solo.

Salvataggi, cache degli shader e impostazioni non sono mai nei pacchetti e non vengono toccati
dagli aggiornamenti.

## Due aggiornamenti distinti

| | Launcher | Motore (`bin`) |
|---|---|---|
| Cosa cambia | i tre eseguibili | `larp.exe` e le sue librerie |
| Da dove arriva | release di questo repository | ZIP scelto dall'utente o fonte facoltativa |
| Verifica | firma RSA del manifesto, SHA-256, dimensione | SHA-256 dello ZIP originale, struttura |
| Installazione | GIMZZY Updater, a launcher chiuso | dal launcher, con backup e ripristino |

Il formato dei pacchetti del motore è descritto in [package/UPDATES-FORMAT.txt](package/UPDATES-FORMAT.txt).

## Struttura

```
launcher/   GIMZZY Launcher e APPLICA-FIX (WPF, .NET Framework 4.8)
  Packages.cs       analisi e installazione sicura dei pacchetti del motore
  SelfUpdate.cs     controllo, download, verifica e sostituzione del launcher
  LauncherUpdates.cs  pagina Aggiornamenti
updater/    GIMZZY Updater (sostituisce il launcher e lo ripristina se non parte)
fixes/      definizioni dei fix del motore, incorporate negli eseguibili
tests/      test xUnit (pacchetti, hash, archivi malevoli, aggiornamenti, ripristino)
distribution/  motore e file del pacchetto completo (vedi distribution/README.md)
tools/      icone, chiave pubblica di firma, script di pacchettizzazione e collaudo
harness/    programma di prova del modulo runtime dei fix (Rust)
package/    testi distribuiti con il pacchetto portatile
docs/       procedura di rilascio
```

## Compilare

Serve solo il [.NET SDK 8](https://dotnet.microsoft.com/download/dotnet/8.0): i reference
assembly di .NET Framework 4.8 arrivano da NuGet, Visual Studio non è necessario.

```powershell
.\launcher\build.ps1 -Test
```

Gli eseguibili finiscono in `out\`. Su Linux o macOS il codice compila e i test girano su .NET 8,
ma l'interfaccia WPF si avvia solo su Windows:

```bash
dotnet test tests/Launcher.Tests/Launcher.Tests.csproj
```

## Rilasciare

Quando in `main` arriva una versione nuova di `Directory.Build.props`, la pipeline compila,
ripete test, analisi del codice e collaudi su Windows, firma e pubblica da sola la release con
l'installer e entrambi i pacchetti. Dettagli in [docs/RELEASING.md](docs/RELEASING.md).

## Code signing policy

Gli eseguibili di questo repository sono compilati da GitHub Actions a partire dal codice
pubblicato qui; la pipeline è predisposta per la firma Authenticode tramite SignPath Foundation
([docs/CODE-SIGNING.md](docs/CODE-SIGNING.md)), attiva solo dopo l'approvazione del progetto.

- Autori e revisori: i collaboratori con accesso in scrittura al repository.
- Approvazione delle release: [@andrew14420100](https://github.com/andrew14420100).
- Privacy: il programma non trasmette informazioni ad altri sistemi in rete, salvo il controllo
  degli aggiornamenti verso `github.com` (attivo per impostazione predefinita, disattivabile in
  Aggiornamenti), che scarica solo i file pubblici delle release, e la fonte degli aggiornamenti
  del motore, solo se è l'utente a indicarla.

## Licenza

GPL-3.0-or-later, vedi [LICENSE](LICENSE). Attribuzioni e termini aggiuntivi in
[package/COPYRIGHT-GIMZZY.txt](package/COPYRIGHT-GIMZZY.txt) e
[package/THIRD-PARTY-NOTICES.txt](package/THIRD-PARTY-NOTICES.txt).
