# Collaudo di GIMZZY Launcher 2.0.0

Stato al 13 dicembre 2026, PR #7. **La versione non è pubblicata**: la release parte solo quando la PR
entra in `main`, e questo passo resta da approvare.

Questo report sostituisce le tabelle di `COLLAUDO-PORT.md` per tutto ciò che è cambiato dopo; quel file
resta come storico del primo collaudo dei port.

## Dove è stato provato

| Livello | Cosa | Esito |
|---|---|---|
| Test automatici (Linux, .NET 8) | 206 test, tra cui runtime dichiarativi, procedura guidata, diagnostica, spazio, aggiornamenti da GitHub, lettura HID dei controller PlayStation | tutti superati |
| Self-test su Windows Server (CI), launcher installato da zero dal pacchetto FULL | 145 controlli, con il **motore reale del pacchetto** (`bin\larp.exe`, GIMZZY) avviato dopo ogni passo | tutti superati |
| Aggiornamento automatico da versioni pubblicate (CI) | 1.3.1 e 1.3.3 installate dal loro FULL, aggiornate a 2.0.0 con il pacchetto leggero tramite GIMZZY Updater, con il profilo di un utente | vedi «Esito dell'ultima CI» |
| Aggiornamento di un port dalle release GitHub (CI) | release reali di questo repository, scaricate, verificate e installate come port | superato |
| Schermate (CI) | ogni pagina a 1920×1080, 2560×1440, 3840×2160, con scala di Windows 125, 150 e 200 %, più 1440×900, 1280×720, 1044×788 | vedi «Esito dell'ultima CI» |
| CodeQL | analisi del codice C# a ogni commit | nessun avviso |

«Simulato» indica un test con motori sintetici (programmi costruiti dal test con un'intestazione PE valida):
verifica la logica del launcher, **non** la compatibilità con un runtime.

## Aggiornamento dei port dalle release GitHub

Collaudato su Windows con le release pubblicate di questo repository (materiale nostro, ridistribuibile):

| Passo | Esito |
|---|---|
| Lettura delle release (`v1.3.4`, `v1.3.3`, `v1.3.2`, `v1.3.1`) | superato |
| Release precedente installata come port, pacchetto FULL scelto in automatico | superato |
| SHA-256 del file uguale al `digest` pubblicato da GitHub | superato |
| Associazione al repository conservata dopo il riavvio | superato |
| Controllo aggiornamenti: trovata la release successiva, scelto il FULL, novità mostrate | superato |
| File con SHA-256 diverso da quello pubblicato: rifiutato, nulla installato | superato |
| Nessuna decisione richiesta (stesso port, motore riconosciuto, SHA-256 pubblicato): installazione diretta | superato |
| Motore avviato dopo l'aggiornamento | superato |
| Salvataggi del port e impostazioni del motore modificate dall'utente conservati | superato |
| Versione precedente conservata per il ripristino; il port risulta aggiornato | superato |

Provati solo nei test (Linux): numerazioni diverse (`v1.2`, `1.2.3-beta.1`, `Build 2.1`, `release-2024.05`),
pre-release, pacchetti UPDATE per la versione installata con ripiego sul FULL, varianti NVIDIA/AMD/Intel,
regole dell'installazione automatica.

Non provati: un repository di terzi (nessuno è stato usato, per non scaricare materiale senza
autorizzazione); un pacchetto UPDATE reale pubblicato in una release (le nostre release hanno solo FULL e
leggero).

## Scenari richiesti

| Scenario | Dove | Esito |
|---|---|---|
| Spazio su disco insufficiente | test: spazio libero simulato sotto il necessario, installazione fermata prima di toccare qualcosa; diagnostica con soglie 2 e 10 GB | superato (simulato); sul runner non si può riempire il disco |
| Pacchetti sconosciuti | test: procedura guidata, profilo esportato e reimportato, rifiuto di profili non validi | superato (simulato) |
| Salvataggi e ripristino | self-test: origine registrata, ripristino da un altro runtime rifiutato, esportazione senza sovrascrivere; port rimosso con i salvataggi spostati e non cancellati | superato |
| Installazioni interrotte | self-test: aggiornamento fallito a metà, versione precedente ripristinata e verificata file per file, motore avviato | superato |
| Sicurezza dei manifest | test: percorsi fuori dalla cartella, programmi e variabili vietati, comandi non dichiarativi rifiutati; consenso esplicito prima del primo avvio | superato |
| Aggiornamento automatico da versioni precedenti | CI: 1.3.1 → 2.0.0 e 1.3.3 → 2.0.0 | vedi «Esito dell'ultima CI» |
| Aggiornamento di un port da GitHub | CI, release reali (tabella sopra) | superato |
| Controller DualSense e DualShock 4 nel launcher | test dei report HID (USB, Bluetooth breve e completo) | **non verificato con un controller**: nessun controller sul runner |
| Risoluzioni e scala di Windows | schermate a 3 risoluzioni × 4 scale e controllo degli elementi oltre il bordo | vedi «Esito dell'ultima CI» |

## Matrice di compatibilità reale

| Runtime | Verificato con un pacchetto reale | Come |
|---|---|---|
| GIMZZY (motore del pacchetto) | **sì** | installazione, aggiornamento da ZIP e da GitHub, ripristino, cambio di port, avvio del motore su Windows |
| LARP, LARP Enhanced, LarpCity, LarpAMD, CNF, Darner, FoxHound, Vodka | no | riconosciuti per nome o struttura solo in test con motori sintetici; indicati nel launcher come *da verificare* |
| Runtime descritti con `runtime` o con la procedura guidata | no | logica provata con motori sintetici |

Nessuna compatibilità è dichiarata verificata sulla base dei soli test simulati.

## Limiti residui

- Le schermate della CI sono disegnate senza GPU: vetro, fluidità e tempi reali vanno guardati su un PC con
  scheda video. La scala di Windows è riprodotta disegnando la finestra alla densità corrispondente, non
  cambiando l'impostazione del sistema.
- Controller: la lettura HID segue il formato documentato dei report; non è stata provata con un DualSense
  fisico. Con Steam Input attivo il controller può arrivare due volte (HID e XInput virtuale): i comandi non
  si ripetono, ma i nomi dei tasti seguono il controller fisico.
- Nel gioco il supporto dei controller dipende dal port; il launcher lo dichiara solo se il port include SDL3.
- GitHub: release lette senza autenticazione (60 richieste l'ora per indirizzo IP); lo SHA-256 pubblicato
  esiste solo per i file caricati da giugno 2025, per gli altri serve l'anteprima prima di installare.
- L'installazione automatica degli aggiornamenti dei port è spenta di base e installa solo ciò che non
  richiede decisioni.
- Hard link: usati solo su NTFS e per file che il port non modifica; su altri file system si copia.
- La firma Authenticode degli eseguibili dipende dalla configurazione di SignPath (`docs/CODE-SIGNING.md`);
  il manifesto degli aggiornamenti è sempre firmato.

## Esito dell'ultima CI

Da completare con l'esito della CI sul commit finale.
