# Changelog

Versioni del **launcher** (GIMZZY Launcher, GIMZZY Updater, APPLICA-FIX). Le versioni del
motore contenuto in `bin` sono indipendenti e compaiono nella pagina Aggiornamenti.
Formato: [Keep a Changelog](https://keepachangelog.com/it-IT/1.1.0/), numerazione [SemVer](https://semver.org/lang/it/).

## [2.0.4] - 2026-12-19

### Installer per Windows
- Ora nella release c'è anche **GIMZZY-Launcher-Setup-2.0.4-win-x64.exe**: lo scarichi, fai
  doppio clic e il launcher si installa da solo (per il tuo utente, senza permessi di
  amministratore), con collegamento nel menu Start, collegamento sul desktop a scelta e
  avvio automatico alla fine. Gli ZIP restano disponibili come prima.
- L'installer contiene tutto il pacchetto completo: launcher, updater, APPLICA-FIX, motore
  `bin`, testi e sorgente GPL. Salvataggi, impostazioni e port già presenti non vengono
  toccati; reinstallando sopra una installazione esistente, `options.ini` resta il tuo.

## [2.0.3] - 2026-12-14

Correzioni dalla prova sul campo della 2.0.2: il port importato risultava ancora «sconosciuto»
in Gestione port, in alcune sezioni non si riusciva a scorrere in giù e cambiare sezione
era lento.

### Port importati da questo PC
- Un port importato da una cartella o da uno ZIP scelto sul proprio PC ora risulta
  **«Importato da te da questo PC»** in Gestione port e nell'anteprima, invece di «Origine non
  verificata»: non esiste un hash ufficiale con cui confrontare quel file, ed è normale per un
  import locale. Vale anche per i port già installati, senza reinstallarli.
- Solo un download GitHub senza checksum pubblicato resta «origine non verificata
  automaticamente», perché lì non c'è davvero nulla con cui verificarlo.
- La versione del motore si legge anche dalle risorse del programma, quando manifest,
  `version.ini` e nome del file non la dichiarano; niente più «versione sconosciuta» scritta
  dal launcher.

### Aggiornamenti dei port da GitHub
- Un port che dichiara il suo repository GitHub nel pacchetto viene collegato da solo
  all'installazione: quando esce una nuova release, nel launcher compare l'aggiornamento da
  fare e si aggiorna con un clic, senza rimettere lo ZIP a mano ogni volta.
- Per i port già installati senza collegamento (come VODKA da `skuza-oss/vodka`) in Gestione
  port c'è il pulsante per collegare il repository in un clic; appena collegato parte subito
  il controllo e, se c'è una versione più nuova, compare **Aggiorna** nella riga del port.
- Nell'anteprima di importazione si può indicare il repository GitHub per gli aggiornamenti
  una sola volta; per VODKA è già precompilato.

### Scorrimento
- La rotellina non resta più intrappolata nei riquadri interni (note, log, elenchi): arrivato
  in fondo al riquadro, lo scorrimento prosegue sulla pagina.
- Sopra le tendine chiuse la rotellina scorre la pagina, senza cambiare il valore scelto.

### Velocità
- Cliccare una sezione risponde subito: la pagina nuova si costruisce mentre quella attuale
  resta visibile, e cliccando in fretta più sezioni viene costruita solo l'ultima.
- Tornare su una sezione appena vista la riusa invece di ricostruirla da zero, con
  invalidazione immediata quando qualcosa cambia (installazioni, fix, port attivo).
- In Risparmio risorse niente animazione di ingresso sulle pagine e niente dissolvenza dei
  colori a ogni cambio sezione.

## [2.0.2] - 2026-12-14

Correzioni dai problemi segnalati usando il launcher: port che risultava con fonte sconosciuta,
versione non trovata, fix che non si applicavano e interfaccia lenta muovendosi e cliccando.

### Port, origine e versione
- La versione dichiarata in `port.json` viene letta subito, già nell'anteprima: prima compariva
  solo dopo l'installazione e un aggiornamento incrementale senza versione nel nome del file
  veniva rifiutato anche con il manifest corretto.
- Versioni riconosciute in più forme: `V5` e `version = 5` (un solo numero), `Version =` con la
  maiuscola, valori tra virgolette, `version.ini` anche nella cartella principale del pacchetto,
  quattro numeri nel nome del file (`1.2.3.4`) e suffissi come `-nvidia`, `-amd`, `-hotfix`.
- «Provenienza sconosciuta» diventa **«Origine non verificata automaticamente»**, con la
  spiegazione giusta: significa solo che non esiste un hash ufficiale o pubblicato con cui
  confrontare il file, non che il pacchetto sia pericoloso. Scegliendo il motore tra più
  programmi, la verifica di un download GitHub non si perde più.
- Import da cartella: si può scegliere anche la cartella che contiene quella del port, il motore
  in `bin\x64` viene riconosciuto, le cartelle accanto a `bin` non vengono più scartate in
  silenzio e il nome temporaneo non inquina più la versione rilevata.
- Un `port.json` con `contract: "Larp"` o `engine: "bin/larp.exe"` viene accettato e normalizzato;
  l'id dichiarato nel manifest viene usato per il nuovo port, così gli aggiornamenti lo ritrovano.

### Fix
- La pagina Fix mostrava lo stato del port in uso ma applicava i fix a un altro port o alla
  cartella principale: ora lettura, catalogo, sorgente, backup e installazione puntano tutti
  allo stesso motore, indicato nella pagina con nome e percorso. Se il port in uso è un altro,
  viene detto chiaramente invece di applicare i fix altrove in silenzio.
- APPLICA-FIX legge il registro dei port e trova il motore GIMZZY anche quando sta in `ports\`,
  invece di cercarlo solo accanto a sé. Da riga di comando, errori e fix saltati danno ora un
  codice di uscita diverso da zero.
- Niente più «già aggiornato» quando qualche fix è stato saltato o un interruttore manca: gli
  interruttori non applicabili vengono segnalati con il motivo.
- Prima di iniziare viene controllato che ci siano motore, sorgente con versione leggibile e
  Cargo: se manca qualcosa, il messaggio dice cosa installare invece di fallire dopo minuti.
  La compilazione punta esplicitamente a Windows x64 e non installa mai un eseguibile rimasto
  da una compilazione precedente.

### Velocità
- Cliccare e navigare non riavvia più a ogni pagina l'animazione della ricerca; durante il
  ridimensionamento della finestra la larghezza si adatta senza animazione.
- La luce che segue il puntatore si aggiorna al massimo una volta per fotogramma, solo sulle
  superfici vicine, ed è spenta in Risparmio risorse; la parallasse della Home è limitata a
  60 fotogrammi e le animazioni in Qualità massima a 120, anche su monitor a 240 Hz.
- Risparmio risorse è più leggero davvero: niente shader per ogni superficie in vetro leggero e
  niente sfocatura dell'intera pagina dietro i dialoghi.
- Le pagine che mostrano lo stato del motore non rileggono più l'intero eseguibile da disco.

## [2.0.1] - 2026-12-14

Correzioni emerse dal collaudo dopo la 2.0.0. Dettagli e limiti delle verifiche in `docs/COLLAUDO-2.0.1.md`.

### Aggiornamenti dei port
- La coda di *Aggiorna tutti* non resta più ferma se il gioco viene avviato durante gli aggiornamenti:
  il port saltato viene segnalato e la coda prosegue.
- Pre-release confrontate come le legge una persona: `rc2` precede `rc10`, `beta` precede `rc`, la
  versione finale segue tutte le pre-release; `rc1`, `RC-1` e `rc_1` sono la stessa versione.
- *Versioni* sceglie il pacchetto UPDATE o FULL e la variante della scheda video con le stesse regole
  dell'aggiornamento automatico, e spiega perché quando nessun pacchetto è adatto.
- Quando GitHub limita le richieste, il controllo si ferma, indica l'ora in cui riprovare e non segna
  il controllo come eseguito. Il limite vale anche per i controlli successivi, manuali o automatici,
  finché GitHub non lo toglie: nessuna richiesta viene sprecata nel frattempo.
- Un pacchetto UPDATE il cui `port.json` dichiara l'id con trattini o maiuscole (`collaudo-alfa`)
  veniva rifiutato come «aggiornamento per un port che non è installato», anche con il port presente:
  ora l'id dichiarato si confronta come quello registrato (`collaudoalfa`).
- *Aggiorna tutti* si fermava con «Gioco in esecuzione» subito dopo il primo port: la prova di avvio
  (`--version`) che il launcher fa sul motore appena installato veniva scambiata per una partita. Ora
  la prova del launcher viene attesa per un istante; un motore avviato davvero blocca come prima.

### Download e installazione
- Un download interrotto riprende correttamente; se il server rifiuta la ripresa, ricomincia da capo
  invece di segnalare un file danneggiato. Un errore del server non viene più scambiato per un file corrotto.
- Ogni installazione tiene un registro dei passaggi su disco: dopo un'interruzione improvvisa (crash,
  chiusura forzata, mancanza di corrente) il launcher, alla riapertura, rimette il port com'era.
- Lo stesso vale per i salvataggi: importazioni, ripristini e cambi di profilo scrivono un registro
  dell'operazione e, se vengono interrotti, alla riapertura sono completati o annullati senza perdere,
  sovrascrivere o scambiare salvataggi.
- I profili dei salvataggi appartengono alla cartella dei salvataggi del port: cambiare profilo con un
  port non tocca i salvataggi di un altro, anche con port che usano formati diversi.
- Una prima installazione di un port interrotta viene riconosciuta all'avvio: si può installarla di
  nuovo con la stessa anteprima o annullarla, e la cartella a metà non viene più scambiata per un port.
  Una rimozione interrotta viene completata.
- L'aggiornamento del launcher attende la fine del download o dell'aggiornamento di un port.
- Chiudendo la finestra durante un'installazione viene chiesto se attendere.
- Impostazioni, elenco dei port e cronologia si scrivono in modo atomico, anche quando un antivirus
  tiene il file aperto per un istante.

### Prestazioni grafiche
- Nuovo *Profilo grafico* nelle impostazioni del launcher: **Automatica** (sceglie in base alla scheda
  video, al driver e all'alimentazione), **Qualità massima** (vetro liquido, animazioni alla frequenza
  del monitor, da 60 a 240 Hz, invece dei 60 fotogrammi fissi di WPF) e **Risparmio risorse** (vetro
  leggero, 60 fotogrammi, letture di Prestazioni ogni 2 secondi, sfondo fermo sotto il mouse). Il design
  è lo stesso in tutti e tre.
- *Prestazioni e hardware* legge l'uso della scheda video con una sola interrogazione al secondo, come
  Gestione attività, invece di un contatore per ogni processo e motore della GPU, il cui costo cresceva
  con il numero di processi aperti.
- Lo sfondo (immagine, tinta, grana e luci) viene composto una volta e riusato finché non cambia:
  quando cambia un valore in una pagina, la scheda video ridisegna solo quella parte invece di ripassare
  i tre shader dello sfondo su tutta la finestra. Aspetto identico; circa 48 MB di memoria video a 4K.
  La copia composta ha la risoluzione del monitor su cui si trova la finestra (WPF userebbe quella
  dello schermo principale, sfocando lo sfondo su un secondo monitor con scala più alta).
- Le barre di Prestazioni si muovono senza ricalcolare l'impaginazione della pagina, e anelli e barre
  non ridisegnano nulla quando la lettura non cambia.
- Le animazioni continue (barra della schermata iniziale, indicatori di caricamento, pulsazione di
  «Effetti sospesi») ora si fermano davvero: prima, tolte dallo schermo, i loro orologi restavano attivi
  finché la memoria non veniva ripulita e tenevano WPF a disegnare a ogni aggiornamento del monitor.
- Dopo la chiusura del gioco l'indicatore «Effetti sospesi mentre giochi» non continua più ad animarsi
  di nascosto; con il launcher ridotto a icona si fermano le animazioni continue e le letture dal vivo,
  che riprendono quando la finestra torna sullo schermo.
- Se Windows passa dal disegno con la scheda video a quello software (desktop remoto, aggiornamento del
  driver) o viceversa, con la qualità degli effetti su Automatica il vetro si adegua da solo.

### Interfaccia e controller
- Ingrandire o ripristinare la finestra (pulsante, doppio clic sulla barra del titolo, Win+Freccia) non
  mostra più un messaggio di errore, e la finestra ingrandita non perde più i bordi sullo schermo. Il
  pulsante mostra l'icona e la descrizione giuste per ingrandire o ripristinare.
- Cambiare port non blocca più la finestra durante la copia dei salvataggi.
- Aggiornare la pagina aperta mantiene la posizione di scorrimento e il testo scritto, anche se nel
  frattempo si è cliccato altrove.
- Il nome di un nuovo profilo dei salvataggi si scrive nel dialogo comune del launcher, con Invio per
  confermare ed Esc per annullare.
- Stato nella barra laterale leggibile anche quando il testo è lungo.
- Schede video: Intel Arc riconosciute come dedicate, Radeon integrate (Vega, serie M) come integrate;
  con più schede viene scelta quella dedicata.
- DualShock 4 con adattatore wireless riconosciuto; le scorciatoie si aggiornano quando si collega un
  controller; nessun tasto resta premuto quando la finestra perde il fuoco.
- Nomi dei tasti per controller PlayStation corretti nelle scorciatoie.

### Sicurezza e collaudo
- Gli argomenti passati al motore, ai programmi dei port e all'updater seguono le regole di Windows:
  un percorso che termina con una barra (ad esempio `D:\`) non si unisce più all'argomento seguente.
- Nuovo collaudo automatico dell'interfaccia su Windows (UI Automation, mouse e tastiera reali) con una
  copia locale di GitHub: navigazione, ricerca, importazione, aggiornamenti dei port, download,
  chiusura durante un'installazione, errori, ogni pulsante; misura CPU e memoria.

## [2.0.0] - 2026-12-13

Nuova interfaccia, gestione di più port con aggiornamenti dalle loro release GitHub, controller PlayStation
nel launcher. Collaudo in `docs/COLLAUDO-2.0.0.md`.

### Port
- Nuova pagina **Gestione port**: port in uso, port installati con Attiva, Versioni, Aggiorna da ZIP,
  Verifica e Disinstalla; versioni conservate con Ripristina, Changelog ed Elimina; importazione da ZIP,
  cartella o release GitHub; release dei repository aggiunti, lette su richiesta; cosa resta separato tra
  un port e l'altro.
- Un port nuovo non richiede un nuovo launcher: i port si riconoscono con profili JSON
  (`UserData\port-profiles`) e i pacchetti possono descriversi con `port.json`. Formato in `docs/PORTS.md`.
- Riconoscimento solo dalla struttura del pacchetto (programma, file, testi nel programma, variabili lette),
  mai dal nome o dalla dimensione. Famiglie con un nome noto ma senza verifiche (LARP Enhanced, LarpCity,
  LarpAMD, CNF, Darner, FoxHound, Vodka) vengono indicate come *nome dichiarato, non verificato*.
- Per un motore sconosciuto l'anteprima chiede programma e argomenti e può salvare un profilo.
- Pacchetti di aggiornamento incrementali (`"type": "update"`): solo i file cambiati, con la versione di
  base controllata e i file da togliere dichiarati.
- Architettura e DLL importate lette dall'intestazione del motore: un programma non x64 o un aggiornamento
  per una versione diversa da quella installata non si installa; le DLL mancanti vengono segnalate.
- Origine del pacchetto: build ufficiale riconosciuta, SHA-256 uguale a quello pubblicato, oppure non
  verificata. Lo SHA-256 lo calcola sempre il launcher.
- Ogni aggiornamento conserva la versione sostituita (fino a 4 per port; le copie manuali restano).
- Variabili d'ambiente dichiarate dal port, senza poter cambiare cartella dei salvataggi, cache o `PATH`.
- Importazione da cartella e trascinamento di ZIP o cartelle sulla finestra.

### Aggiornamenti dei port da GitHub
- Ogni port si associa in modo permanente al proprio repository GitHub, anche se installato da ZIP.
- *Controlla aggiornamenti* legge tutti i repository associati, confronta le versioni (tag diversi,
  pre-release, numerazione del repository diversa da quella del motore), mostra le novità e sceglie da solo
  il pacchetto UPDATE o FULL e la variante NVIDIA, AMD o Intel.
- *Aggiorna* e *Aggiorna tutti*: download, verifica dello SHA-256 pubblicato, copia dei salvataggi,
  installazione con ripristino automatico in caso di errore.
- Controllo all'apertura (attivo, al massimo ogni 6 ore) e installazione automatica facoltativa (spenta),
  limitata agli aggiornamenti che non richiedono decisioni.

### Controller
- Il launcher si usa anche con DualSense, DualSense Edge e DualShock 4, via USB e Bluetooth, senza Steam:
  legge direttamente i loro report HID, oltre ai controller Xbox con XInput.
- La guida dei tasti usa i nomi del controller usato per ultimo (✕ ○ △ L1 R1 Options oppure A B Y LB RB Start).
- La pagina Controller distingue il supporto del launcher da quello del gioco: questo dipende dal port in uso
  (SDL3 nel motore GIMZZY) e non viene dichiarato per un port che non lo mostra.

### Download
- Port dalle release GitHub: download ripristinabile con pausa, annullamento, limite di velocità e pausa
  durante il gioco; percentuale, quantità, velocità e tempo rimanente nella pagina Download; SHA-256
  confrontato con quello pubblicato da GitHub; cronologia di download, installazioni e ripristini.

## [1.3.4] - 2026-12-07

### Correzioni
- Aggiornamento automatico: ogni aggiornamento veniva annullato dopo circa due minuti e la versione precedente tornava al suo posto. All'avvio il nuovo launcher puliva la cartella `UserData\launcher-update` e cancellava anche il file con cui conferma all'updater di funzionare; l'updater non lo trovava, considerava l'avvio fallito e ripristinava i file precedenti. Ora la conferma viene scritta appena la finestra è aperta e la pulizia tocca solo i resti di aggiornamenti conclusi da più di un'ora. Gli aggiornamenti dalle versioni 1.3.1, 1.3.2 e 1.3.3 si installano con la 1.3.4, perché la conferma dipende dal launcher appena installato.
- Impostazioni grafiche: con un motore importato senza `bin\settings-template.ini` (come il port 3.0.0) e prima del primo avvio del gioco, che scrive `settings.ini`, la pagina non aveva la descrizione delle opzioni e mostrava solo un avviso. Il launcher ora include il modello delle impostazioni del motore (le stesse 99 opzioni dichiarate dal sorgente del port 3.0.0) e lo usa quando `bin` non lo contiene: tutte le opzioni sono modificabili e vengono salvate nel `settings.ini` che il motore legge.
- La configurazione automatica in base all'hardware imposta solo valori che il motore installato dichiara per quell'opzione; quelli non supportati vengono segnalati e lasciati com'erano.

### Diagnostica
- Aggiornamenti > Launcher > Registro aggiornamenti mostra l'esito dell'ultimo aggiornamento, il registro passo per passo di GIMZZY Updater (attesa della chiusura, file sostituiti, avvio e conferma della nuova versione, motivo di un eventuale ripristino) e le righe del launcher che lo riguardano, con Copia e Apri cartella dei registri.
- Se la nuova versione non conferma l'avvio, il motivo indica se si è chiusa, con quale codice, o se la finestra si era aperta senza conferma, e il registro riporta le ultime righe del launcher.
- `GIMZZY Launcher.exe --graphics-dump <file>` scrive da dove vengono le opzioni grafiche, quale `settings.ini` viene usato, CPU, GPU, RAM e memoria video rilevate.

### Controlli di rilascio
- Prima della pubblicazione la pipeline installa le versioni 1.3.1 e 1.3.3 dai loro pacchetti completi, con un profilo come quello di un utente (nome e icone personalizzati, salvataggi, impostazioni, cache shader), le aggiorna alla nuova attraverso GIMZZY Updater con i processi reali e verifica conferma, assenza di ripristino, dati identici, impostazioni grafiche e l'importazione di un motore con la struttura del port 3.0.0.

## [1.3.3] - 2026-12-07

### Correzioni
- Aggiornamento automatico: in una cartella senza il motore (`bin\larp.exe`) la 1.3.2 si chiudeva al riavvio dopo l'aggiornamento, l'updater rimetteva la versione precedente e questa riscaricava subito la 1.3.2, in un ciclo continuo. Il riavvio dell'updater ora non viene mai fermato.
- Se una nuova versione non supera il controllo di avvio e viene tolta, il launcher se lo ricorda e non la reinstalla da solo: resta installabile a mano da Aggiornamenti.
- Senza il motore accanto il launcher si ferma solo se è stato aperto dall'interno dello ZIP. In ogni altra cartella avvisa, indica la cartella e come estrarre il pacchetto completo, poi si apre.

## [1.3.2] - 2026-12-07

### Correzioni
- Impostazioni grafiche: le opzioni sono sempre lette dal modello del motore e i valori dal proprio `settings.ini`. Un `settings.ini` senza i commenti del motore non svuota più la pagina con l'invito a estrarre di nuovo il pacchetto.
- Se il launcher viene aperto dall'interno dello ZIP, o senza il motore accanto, lo dice subito e spiega come estrarre il pacchetto completo, invece di aprirsi a metà e creare `UserData` in una cartella temporanea che Windows può cancellare.

## [1.3.1] - 2026-12-07

### Novità
- Ogni release contiene anche il pacchetto completo `GIMZZY-Launcher-X.Y.Z-FULL-win-x64.zip`: programmi, motore con le librerie ridistribuibili, testi e sorgente del motore. Per una nuova installazione basta estrarlo, senza recuperare versioni precedenti.
- L'aggiornamento automatico continua a scaricare solo il pacchetto leggero (meno di 1 MB).
- Predisposizione per la firma digitale degli eseguibili tramite SignPath Foundation, attiva quando il progetto viene approvato.

### Controlli di rilascio
- Prima della pubblicazione la pipeline installa il pacchetto completo da zero, esegue il self-test del launcher su Windows, applica l'aggiornamento automatico e reimporta il motore su un'installazione con salvataggi, cache e impostazioni, verificando che restino identici.
- Una nuova versione in `main` viene pubblicata da sola: non serve più creare il tag a mano.

## [1.3.0] - 2026-12-07

### Novità
- Il launcher si aggiorna da solo dalle release di GitHub: controllo all'avvio, ogni sei ore e con «Verifica aggiornamenti»; download con percentuale e velocità, ripresa dopo un'interruzione di rete, installazione al riavvio e ripristino automatico della versione precedente se quella nuova non parte.
- Nuovo programma GIMZZY Updater: sostituisce il launcher solo dopo che si è chiuso e conserva una copia delle ultime due versioni.
- Aggiornamenti mostra separatamente la versione del launcher e quella del motore, con lo stato, l'ultima verifica e le novità; gli aggiornamenti automatici si possono disattivare.
- Prima di installare un pacchetto del motore il launcher mostra versione installata e nuova, struttura riconosciuta, avvisi e novità.

### Correzioni
- I pacchetti del motore scaricati così come sono vengono accettati: cartella contenitore con qualunque nome, file nella radice (`change-cache.cmd`, `options.ini`, testi), cartelle vuote. Prima l'installazione si fermava con «Il pacchetto contiene file fuori da bin».
- L'hash SHA-256 incollato viene riconosciuto anche con spazi, a capo, maiuscole, il nome del file accanto o il prefisso `sha256:`; un hash di tipo diverso (MD5, SHA-1) viene segnalato come tale. Se l'hash non coincide, il messaggio spiega che il file non è quello originale (per esempio perché è stato estratto e ricompresso).
- Gli errori di integrità, di struttura, di spazio e di sicurezza hanno messaggi distinti.

### Sicurezza
- Il manifesto degli aggiornamenti del launcher è firmato (RSA-3072); il launcher accetta solo download HTTPS dal repository del progetto, con hash e dimensione verificati, e rifiuta i downgrade.
- L'estrazione dei pacchetti blocca percorsi assoluti o con `..`, collegamenti simbolici, nomi riservati di Windows, voci duplicate, file di gioco e archivi sproporzionati; ogni file estratto è controllato con il suo CRC.
- Aggiornamenti del motore e del launcher non possono procedere insieme né mentre il gioco è in esecuzione.

### Conservati durante gli aggiornamenti
- Salvataggi, impostazioni, personalizzazioni, cache shader, `bin\mfg`, `bin\ultrawide`, configurazioni già presenti nella radice e la cartella Game. Le nuove opzioni di `options.ini` vengono aggiunte senza toccare i valori scelti.

## [1.2.0]

Versione distribuita prima dell'arrivo del codice su GitHub.
