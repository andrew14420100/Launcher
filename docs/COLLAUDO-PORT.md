# Collaudo della gestione dei port

Stato al 13 dicembre 2026, PR #7. Non è stata pubblicata nessuna release.

## Dove è stato provato

| Livello | Cosa | Esito |
|---|---|---|
| Test automatici (Linux, .NET 8 e .NET Framework 4.8 su Windows) | 151 test, di cui 32 metodi sui port: catalogo, manifest, aggiornamenti incrementali, versioni, cartella, release GitHub, cronologia | tutti superati |
| Self-test su Windows Server (CI), launcher installato da zero dal pacchetto FULL | 129 controlli, 12 sui port, con il **motore reale del pacchetto** (`bin\larp.exe`, GIMZZY) avviato con `--version` dopo ogni passo | tutti superati |
| Aggiornamento da versioni precedenti (CI) | 1.3.1 e 1.3.3 installate dal loro FULL, aggiornate con il pacchetto leggero tramite GIMZZY Updater | superato |
| Schermate (CI) | ogni pagina a 1440×900, 1920×1080, 1280×720 e 1044×788 | controllate a vista |

I test "simulati" usano motori sintetici (programmi di prova con intestazione PE costruita nel test): verificano
la logica, non un runtime. Il self-test usa il motore vero ma solo per verificare che si avvii e risponda;
**nessuna partita è stata avviata con un port diverso da quello del pacchetto**.

## Scenari richiesti

| Scenario | Dove | Esito |
|---|---|---|
| Installazione pulita | self-test (launcher da zero) | superato |
| Aggiornamento da versione precedente | collaudo aggiornamento 1.3.1 / 1.3.3 → nuova | superato |
| Importazione FULL | self-test: port 0.5.0 da ZIP accanto a quello del pacchetto, avviato | superato |
| Importazione UPDATE | self-test: 0.6.0 → 0.6.1 incrementale con `port.json`, avviato, salvataggi intatti | superato |
| UPDATE per un'altra versione | self-test: rifiutato, nulla modificato | superato |
| Port sconosciuto | test: profilo manuale con contratto `custom` (Vodka), profilo utente salvato e riletto | superato (simulato) |
| Importazione da cartella | self-test: originale intatto, port installato e avviato | superato |
| Più port e cambi ripetuti | self-test: 6 cambi tra due port, motore avviato ogni volta | superato |
| GIMZZY 4.0.0 → LARP → GIMZZY 4.0.4 | test: stessa sequenza con motori sintetici riconosciuti per struttura, rilettura come dopo un riavvio | superato (simulato): i pacchetti reali 4.0.0, 4.0.4 e LARP non sono nel repository e non possono esserci |
| Rollback | self-test: 0.6.1 → 0.6.0 → 0.6.1 dalle versioni conservate, avviato ogni volta | superato |
| Archivio danneggiato | self-test: ZIP troncato rifiutato, cartella identica | superato |
| Spazio insufficiente | il controllo esiste prima di estrarre e prima di scaricare | **non provato**: sul runner non si può riempire il disco e lo spazio libero non è simulabile nei test |
| Dipendenze mancanti | self-test: DLL importate lette dal motore reale; `SDL3.dll` tolta e segnalata | superato |
| Installazione interrotta | self-test: aggiornamento fallito a metà, versione precedente ripristinata e verificata file per file | superato |
| Aggiornamento fallito per file in uso | self-test: messaggio con il programma che lo tiene, nulla modificato | superato |
| Salvataggi preservati | self-test: controllati dopo ogni passo | superato |
| Riavvio | self-test: ogni passo rilegge il registro da disco | superato |
| Risoluzioni e DPI | schermate a 4 risoluzioni; DPI diversi da 100% non sono simulabili sul runner | parziale |
| Controller XInput | compilato; nessun controller sul runner | **non verificato** |
| Download da GitHub | logica testata (release, file, percorsi, cronologia); il download ripristinabile è lo stesso già collaudato per l'aggiornamento del launcher | download di un port reale **non eseguito** |

## Compatibilità verificate davvero

- **GIMZZY**, motore incluso nel pacchetto del launcher: installazione, aggiornamento, ripristino, cambio di
  port e avvio con `--version` su Windows.

Nessun'altra famiglia (LARP, LARP Enhanced, LarpCity, LarpAMD, CNF, Darner, FoxHound, Vodka) è stata
verificata con un suo pacchetto reale. Il launcher le riconosce per nome e, per LARP, per struttura, ma le
indica come *da verificare* finché una partita non dura almeno un minuto.

## Limiti

- Le schermate del CI sono disegnate senza GPU (rasterizzazione software): tempi di avvio e fluidità reali
  vanno misurati su un PC con scheda video.
- Un port che richiede un contratto di avvio diverso da `larp` o da argomenti liberi (`custom`) richiede
  una nuova versione del launcher.
- La compatibilità di un runtime con il gioco non si può dedurre dal pacchetto: il launcher controlla
  struttura, architettura e dipendenze, poi aspetta una sessione reale.
- `digest` SHA-256 su GitHub esiste solo per i file caricati da giugno 2025; per i più vecchi l'origine resta
  *non verificata*.
- Le release GitHub vengono lette senza autenticazione: 60 richieste l'ora per indirizzo IP.
- Trasferire salvataggi tra port non fa parte di questa modifica: tutti i port usano la stessa cartella dei
  salvataggi; backup e ripristino restano nella pagina Salvataggi.
