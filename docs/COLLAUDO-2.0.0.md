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
| Aggiornamento automatico da versioni pubblicate (CI) | 1.3.1 e 1.3.3 installate dal loro FULL, aggiornate a 2.0.0 con il pacchetto leggero tramite GIMZZY Updater, con il profilo di un utente | superato (`result = ok` per entrambe) |
| Aggiornamento di un port dalle release GitHub (CI) | release reali di questo repository, scaricate, verificate e installate come port | superato |
| Schermate (CI) | 16 pagine in 12 configurazioni: 1920×1080, 2560×1440, 3840×2160, con scala di Windows al 125, 150 e 200%, più 1440×900, 1280×720 e 1044×788 | 192 combinazioni senza elementi oltre il bordo; ogni immagine ha la dimensione richiesta |
| CodeQL | analisi del codice C# a ogni commit | superata (l'elenco degli avvisi non è leggibile con i permessi di questa sessione) |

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
| Aggiornamento automatico da versioni precedenti | CI: 1.3.1 → 2.0.0 e 1.3.3 → 2.0.0 | superato |
| Aggiornamento di un port da GitHub | CI, release reali (tabella sopra) | superato |
| Controller DualSense e DualShock 4 nel launcher | test dei report HID (USB, Bluetooth breve e completo) | **non verificato con un controller**: nessun controller sul runner |
| Risoluzioni e scala di Windows | schermate e controllo degli elementi oltre il bordo (tabella sopra) | superato |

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

## Come sono fatte le schermate

Il runner ha uno schermo 1920×1080 e Windows non lascia una finestra più grande dello schermo: le prime
schermate a 2560×1440 e 3840×2160 uscivano in realtà a 1940×1100. Il controllo delle dimensioni aggiunto alla CI
l'ha rilevato, e ora:

- la scala di Windows è riprodotta come la applica WPF: impaginazione nelle unità logiche (per esempio
  2560×1440 al 150% = 1707×960) e disegno a 96 × scala DPI;
- oltre lo schermo, la finestra resta grande quanto può, il contenuto riceve la dimensione logica richiesta con
  una trasformazione di layout e viene disegnato alla densità che la annulla: i pixel sono quelli di una
  finestra di quella dimensione. `layout.txt` indica per ogni configurazione quando succede;
- la CI fallisce se una schermata non ha la dimensione richiesta, e segnala gli elementi oltre il bordo
  destro della pagina (la striscia delle sezioni, che scorre di lato per scelta, è esclusa).

Il primo controllo ha trovato un campo a larghezza fissa (cartella del sorgente in Fix e miglioramenti) che
usciva dalla sua scheda nelle colonne strette: ora una riga non lascia mai un controllo più largo di sé.

Osservazione, non corretta perché riguarda il design approvato: a 3840×2160 **senza** scala il testo resta a
dimensione nominale e le schede diventano molto larghe. È la resa normale di un'app desktop a 4K al 100%;
Windows propone il 150% o il 200% su questi schermi, e lì l'impaginazione è quella prevista.

## Esito dell'ultima CI

Commit `fa2d42d`, CI e CodeQL superati.

| Controllo | Risultato |
|---|---|
| Test (.NET Framework 4.8 e .NET 8) | superati |
| Self-test Windows | 145 superati, 0 falliti |
| Aggiornamento 1.3.1 → 2.0.0 e 1.3.3 → 2.0.0 | `result = ok` |
| Schermate | 12 configurazioni, 192 pagine controllate, nessun elemento oltre il bordo |
| Pacchetti | artefatto `pacchetti-2.0.0`: FULL e leggero, non firmati con la chiave di rilascio |

Prestazioni sullo stesso runner, senza GPU (valori utili per confrontare, non assoluti):

| Misura | 1.3.4 pubblicata | 2.0.0 |
|---|---|---|
| Primo fotogramma a freddo | 1083 ms | 1109 ms |
| Primo fotogramma a caldo (mediana) | 1025 ms | 849 ms |
| Memoria dopo l'avvio (working set, mediana) | 222 MB | 282 MB |
| CPU nei primi 6 s dopo il primo fotogramma | 25,0 s | 14,7 s |
| CPU a riposo, % di un core | 379,6 | 0,7 |
| Memoria a riposo | 229 MB | 233 MB |

La memoria dopo l'avvio è più alta per il vetro e lo sfondo della 2.0; a riposo torna in linea con la 1.3.4.
