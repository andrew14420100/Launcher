# GIMZZY Launcher

Launcher portatile per Windows 10/11 x64 che avvia `larp` (build GIMZZY) con contenuti forniti
dall'utente. Gestisce impostazioni grafiche, controller, salvataggi, personalizzazione, fix del
motore e aggiornamenti. Progetto indipendente e non ufficiale: il repository non contiene file di
gioco, chiavi o materiale di terze parti non redistribuibile.

## Scaricare

L'ultima versione stabile è in [Releases](https://github.com/andrew14420100/Launcher/releases/latest):
`GIMZZY-Launcher-<versione>-win-x64.zip` contiene `GIMZZY Launcher.exe`, `GIMZZY Updater.exe` e
`APPLICA-FIX.exe`.

**Prima volta:** chiudi il launcher e copia i tre file nella cartella che già lo contiene (quella con
`bin`, `Game` e `UserData`), sostituendo quelli presenti. Salvataggi, impostazioni e cache non
vengono toccati. Dalla 1.3.0 in poi il launcher si aggiorna da solo.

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
tools/      icone, chiave pubblica di firma, script di release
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

Un tag `vX.Y.Z` avvia la pipeline che compila, esegue test e analisi del codice, firma il
manifesto e pubblica la release. Dettagli in [docs/RELEASING.md](docs/RELEASING.md).

## Licenza

GPL-3.0-or-later, vedi [LICENSE](LICENSE). Attribuzioni e termini aggiuntivi in
[package/COPYRIGHT-GIMZZY.txt](package/COPYRIGHT-GIMZZY.txt) e
[package/THIRD-PARTY-NOTICES.txt](package/THIRD-PARTY-NOTICES.txt).
