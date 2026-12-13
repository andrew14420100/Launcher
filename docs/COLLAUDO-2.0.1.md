# Collaudo di GIMZZY Launcher 2.0.1

Stato al 13 dicembre 2026, PR #9. **La versione non è pubblicata.** `Directory.Build.props` resta a
2.0.0 finché la pubblicazione non viene approvata: solo allora si porta a 2.0.1, si mette la data nel
changelog e la PR entra in `main`.

Il collaudo è partito dalla 2.0.0 pubblicata e ha cercato problemi che i test esistenti non coprivano.
Dove il codice si può eseguire fuori da Windows, ogni problema ha ora un test che fallisce sulla 2.0.0
(da 206 a 265 test). L'interfaccia WPF è provata su Windows dal self-test e da un nuovo collaudo con UI
Automation, che usa mouse e tastiera reali su una copia locale di GitHub.

## Livelli di verifica

- **Revisione del codice**: letto e corretto, compilato senza errori, ma nessun test lo esercita direttamente.
- **Reale**: eseguito davvero, con il launcher compilato e installato su Windows (CI) o con dati veri
  (release GitHub di questo repository, motore reale del pacchetto FULL).
- **Simulato**: la logica del launcher è provata, ma l'ambiente è finto: server HTTP scritto dal test,
  copia locale di GitHub, report HID costruiti a mano, motori sintetici con intestazione PE valida,
  interruzioni ottenute copiando il disco a metà installazione. Non dimostra la compatibilità con
  hardware o runtime veri.
- **Sul tuo PC**: non si può verificare senza il tuo computer. Le cartelle del tuo PC non sono
  raggiungibili da questa sessione cloud, quindi nulla di questa colonna è stato provato.

## Problemi trovati e corretti

| # | Problema nella 2.0.0 | Effetto per chi usa il launcher | Verifica |
|---|---|---|---|
| 1 | Con il gioco avviato, l'installazione di un aggiornamento in coda usciva senza avvisare | *Aggiorna tutti* restava bloccato fino al riavvio del launcher | revisione del codice |
| 2 | Un controllo già in corso non chiudeva la richiesta successiva | Pulsante *Controlla aggiornamenti* senza risposta | revisione del codice |
| 3 | Limite di richieste GitHub (403 con `X-RateLimit-Remaining: 0`, 429) trattato come errore di rete e ritentato | Richieste sprecate; il controllo veniva segnato come eseguito e non ripetuto per 6 ore | simulato; collaudo UI: dopo il limite, 0 nuove letture |
| 4 | Risposta 416 alla ripresa di un download | Il file parziale restava e ogni tentativo falliva | simulato |
| 5 | Un errore 5xx durante la ripresa veniva letto come file corrotto | Messaggio sbagliato («integrità») e download ricominciato inutilmente | simulato; collaudo UI |
| 6 | Pre-release confrontate come testo (`rc10` prima di `rc2`); numeri oltre 2³¹ | Proposta una versione più vecchia come aggiornamento | simulato |
| 7 | *Versioni* sceglieva il pacchetto con regole diverse dall'aggiornamento automatico | UPDATE per una base non installata o variante sbagliata della scheda video | simulato |
| 8 | Interruzione improvvisa durante un'installazione | Port lasciato a metà, file mescolati tra due versioni | simulato (disco copiato a metà installazione); collaudo UI: processo terminato durante l'installazione e riaperto |
| 9 | Interruzione durante importazione, ripristino o cambio di profilo dei salvataggi | Cartella dei salvataggi assente o profili scambiati alla riapertura | simulato (registro dell'operazione interrotto in ogni passaggio); reale nel self-test |
| 10 | L'aggiornamento del launcher poteva partire durante il download di un port | Due download insieme, launcher riavviato a metà | revisione del codice |
| 11 | Chiusura della finestra durante un'installazione senza conferma | Installazione interrotta a metà | reale (collaudo UI: compare *Installazione in corso*) |
| 12 | Impostazioni ed elenchi scritti con sostituzione semplice | Con un antivirus che apre il file in quel momento, la modifica andava persa | simulato |
| 13 | Copia dei salvataggi prima di cambiare port sul thread dell'interfaccia | Finestra bloccata per secondi con molti salvataggi | revisione; collaudo UI del cambio di port |
| 14 | Intel Arc considerate integrate, Radeon Vega e serie M dedicate, scelta per VRAM con due schede | Variante del pacchetto sbagliata sui portatili | simulato (15 nomi reali) |
| 15 | DualShock 4 con adattatore wireless (PID 0BA0) non riconosciuto | Icone Xbox con un controller PlayStation | revisione |
| 16 | Icone non aggiornate collegando un controller; tasti HID rimasti premuti dopo un cambio di finestra | Icone sbagliate; movimento continuo nel menu | revisione |
| 17 | Aggiornare la pagina aperta la ricostruiva da capo | Si perdevano scorrimento e testo scritto | reale (collaudo UI) |
| 18 | Nomi riservati di Windows `COM¹`–`COM³`, `LPT¹`–`LPT³` accettati nei pacchetti | File non eliminabili | simulato |
| 19 | Testo di stato troncato nella barra laterale | Messaggio illeggibile | reale (schermate CI) |
| 20 | Ingrandire o ripristinare la finestra mostrava un errore | Messaggio a ogni ingrandimento | reale (collaudo UI) |
| 21 | Una prima installazione interrotta lasciava una cartella scambiata per un port | Port «non valido» da togliere a mano | simulato; reale (collaudo UI: processo terminato, al riavvio *Installazione interrotta*) |
| 22 | Argomenti con un percorso che termina con `\` uniti al successivo | Motore o updater avviati con argomenti sbagliati | simulato |
| 23 | Un `port.json` con l'id scritto con trattini (`collaudo-alfa`) | Aggiornamento rifiutato come «per un port che non è installato» | simulato (test che fallisce sulla 2.0.0); reale (collaudo UI) |
| 24 | La prova `--version` del motore appena installato era scambiata per una partita | *Aggiorna tutti* si fermava con «Gioco in esecuzione» dopo il primo port | reale (collaudo UI, trovato da questo) |
| 25 | Animazioni continue fermate con `BeginAnimation(null)` | Orologi rimasti attivi fino alla raccolta della memoria: WPF continuava a disegnare a ogni aggiornamento del monitor | reale (diagnostica degli orologi nel collaudo UI) |
| 26 | Pulsazione di *Effetti sospesi* lasciata attiva dopo la chiusura del gioco | Disegno continuo nascosto | revisione; collaudo UI |
| 27 | Uso della GPU letto con un contatore per processo e motore | Costo che cresceva con il numero di processi aperti | revisione; reale (pagina Prestazioni nel collaudo UI) |

## Prestazioni grafiche

### Cosa misura davvero la CI

La macchina Windows della CI è una VM Hyper-V **senza scheda video**. Windows dà a WPF il *Microsoft
Basic Render Driver*: WPF vede il livello 2 (accelerazione completa) ma ogni operazione Direct3D è
eseguita da WARP, il rasterizzatore software di Windows, sui core del processore.

Il collaudo lo dimostra con un profilo a campionamento dei thread impegnati. Il tempo sta in thread del
pool di Windows (non del runtime .NET né del thread dell'interfaccia), per metà in codice generato al
volo fuori da ogni DLL e per il resto in `ntdll` e `d3d10warp.dll`: la firma di WARP che compila shader
e rasterizzatore in codice macchina. Il thread dell'interfaccia, nelle stesse misure, è sotto l'1%.

Quindi **sulla CI la «CPU del launcher» comprende il lavoro che sul tuo PC fa la scheda video.** Un
fotogramma della pagina Prestazioni con il vetro costa a WARP secondi di processore; su una RTX 5070 Ti
è una frazione di millisecondo. Le misure che valgono su qualsiasi hardware sono:

- quante volte una pagina viene ricostruita a riposo;
- quanto lavora il thread dell'interfaccia;
- quanti fotogrammi vengono disegnati al secondo quando nulla cambia.

Il collaudo ora giudica le pagine a riposo su queste tre misure e riporta la CPU del processo senza
giudicarla. Non è stato disattivato nessun effetto e il rendering non è stato forzato in software.

### Causa del consumo, trovata un passo alla volta

1. **Controlli all'avvio.** Le prime misure di Home (18–35%) cadevano durante il controllo degli
   aggiornamenti dei port e del launcher, 12 s dopo l'apertura. Atteso il loro termine, Home è allo
   0,0–0,3% in ogni variante.
2. **Orologi delle animazioni continue.** La diagnostica degli orologi attivi ha trovato la barra della
   schermata iniziale ancora in moto, invisibile, per tutta la sessione, e lo stesso per indicatori di
   caricamento già tolti dallo schermo. `BeginAnimation(null)` toglie l'animazione alla proprietà ma
   lascia vivo l'orologio. Ora barra, indicatori e pulsazione sono fermati con il loro controller.
3. **Pagina Prestazioni.** Le letture cambiano ogni secondo, quindi la pagina deve ridisegnarsi. In WPF
   un elemento con un effetto viene ridisegnato per intero se una parte è sporca, e lo sfondo ha tre
   shader a tutta finestra (gradazione dell'immagine, tinta, grana). Ogni lettura li ripassava tutti.
   Ora la scena dello sfondo è composta una volta in una texture (`BitmapCache`) e riusata finché non
   cambia davvero: transizione di scena, parallasse, ridimensionamento.
4. **Coda dei fotogrammi in WARP.** Dopo un cambio di pagina WARP impiega alcuni secondi a finire i
   fotogrammi della transizione: misurare dopo 2,5 s attribuiva quel lavoro alla pagina nuova.

### Effetto per effetto (CI, CPU del processo, 10 s per pagina)

Ogni riga è un avvio separato del launcher con un solo elemento cambiato. I valori variano tra
un'esecuzione e l'altra di ±15 punti sulla pagina Prestazioni (VM a 4 core condivisa), quindi si
leggono le tendenze ripetute in più esecuzioni, non il singolo numero.

{{TABELLA_VARIANTI}}

Le tendenze ripetute in tutte le esecuzioni: a riposo Home costa quasi nulla con qualsiasi effetto; la
pagina Prestazioni costa soprattutto per le sfocature e per gli shader dello sfondo ripassati a ogni
lettura; la rifrazione del vetro liquido (`nolens`) pesa poco.

### Prima e dopo (CI)

{{TABELLA_PRIMA_DOPO}}

### Profilo grafico

Nuova impostazione *Profilo grafico* in *Impostazioni del launcher*:

- **Automatica**: sceglie dal livello di accelerazione di WPF, dalla scheda che pilota lo schermo
  principale (un adattatore senza driver del produttore, come quello della CI, disegna sulla CPU), dal
  desktop remoto, dalla batteria e dal contrasto elevato. Con una scheda con il suo driver e il PC
  alimentato dalla rete sceglie *Qualità massima*.
- **Qualità massima**: vetro liquido con rifrazione, animazioni alla frequenza del monitor (60–240 Hz,
  WPF di base le limita a 60), tutti gli effetti.
- **Risparmio risorse**: vetro leggero (sfocatura senza rifrazione), 60 fotogrammi, letture di
  Prestazioni ogni 2 secondi, sfondo fermo sotto il mouse.

Il disegno della pagina è lo stesso nei tre profili. Su un PC fisso con una RTX 5070 Ti e il driver
NVIDIA, *Automatica* dovrebbe scegliere *Qualità massima*: è ciò che dice il codice, ma non è stato
provato sul tuo PC.

### Frequenza, 4K, HDR e più monitor

- **Frequenza**: il launcher legge la frequenza di ogni monitor collegato al desktop e anima alla più
  alta, entro 60–240 Hz. Su un monitor a 60 Hz affiancato a uno a 144 Hz le animazioni sono calcolate a
  144 e Windows mostra su ogni schermo i fotogrammi che può. La frequenza si legge all'avvio: cambiarla
  in Windows richiede di riaprire il launcher.
- **4K**: layout e testi verificati con schermate a 3840×2160 e scala 125/150/200% (rendering
  software). La cache dello sfondo a 4K occupa circa 48 MB di memoria video; oltre 8192 pixel per
  lato (texture massima) la cache non viene usata e lo sfondo si disegna come prima.
- **HDR**: WPF compone in sRGB a 8 bit. Con HDR attivo Windows converte la finestra come ogni
  applicazione SDR: colori corretti, nessun guadagno di gamma dinamica. Un'interfaccia HDR richiede
  un motore di composizione diverso (sotto).
- **Disegno hardware e software**: se Windows passa da uno all'altro (desktop remoto, aggiornamento
  del driver) il launcher lo rileva (`RenderCapability.TierChanged`) e, su *Automatica*, adegua il
  vetro senza riavvio.
- **Ridotto a icona**: animazioni continue e letture dal vivo si fermano e riprendono al ritorno della
  finestra. Mentre giochi gli effetti restano sospesi.

### Limiti strutturali di WPF e alternative valutate

| Limite di WPF | Conseguenza | Alternativa | Valutazione |
|---|---|---|---|
| Composizione Direct3D 9 su un thread solo, in sRGB a 8 bit | Niente HDR né colori a 10 bit nella finestra | Windows.UI.Composition (Visual layer) via `ICompositorDesktopInterop` | Possibile in una finestra WPF con un'area ospitata; richiede di riscrivere il vetro e lo sfondo per il compositore di sistema. Non ora: il guadagno si vede solo con HDR |
| Un effetto (shader) si ricalcola per intero se una parte del suo contenuto cambia | Le pagine con valori dal vivo costano più del necessario | DirectComposition con superfici separate per sfondo, vetro e contenuto | La cache bitmap dello sfondo ottiene gran parte del beneficio senza riscrivere; resta valida l'idea di separare il contenuto dal vetro se servirà |
| Sfocature sullo sfondo realizzate copiando la scena (`VisualBrush`), non leggendo ciò che c'è dietro | Ogni copia sfocata va aggiornata quando la scena cambia | Backdrop di sistema (Mica/Acrylic di DWM) | Non riproduce il vetro liquido approvato (rifrazione, luce, colori della scena); scartata per non cambiare il design |
| Animazioni a 60 fps salvo impostazione esplicita | Fluidità ridotta oltre i 60 Hz | Impostazione per processo della frequenza (fatto) | Risolto nel profilo *Qualità massima* |
| Direct2D per disegnare grafici o anelli | — | Superficie D2D ospitata | Non necessario: gli elementi dal vivo sono pochi e piccoli |

Conclusione: per il carico di un launcher, WPF con la cache dello sfondo e i profili non è il collo di
bottiglia su una scheda video moderna. Riscrivere il motore di composizione avrebbe senso solo per
supportare l'HDR nell'interfaccia.

## Collaudo dell'interfaccia (UI Automation, CI Windows)

Copia locale di GitHub su 127.0.0.1, pacchetti costruiti con il motore di questa build e nessun file di
terzi. Il launcher è installato e avviato come un utente.

{{TABELLA_SCENARI}}

Durante il collaudo sono emersi e sono stati corretti nel launcher i problemi 23, 24 e 25. Gli altri
fallimenti delle esecuzioni intermedie erano del collaudo stesso: tempi di attesa, dialoghi di esito
lasciati aperti, un controllo letto prima che il log arrivasse.

## Port, salvataggi, ripristino e aggiornamenti: riverifica

| Area | Come | Livello |
|---|---|---|
| Aggiornamento di un port da release GitHub con versioni saltate (FULL) e incrementale (UPDATE) | collaudo UI | simulato (copia locale di GitHub), launcher reale |
| *Aggiorna tutti* con pre-release esclusa | collaudo UI | simulato, launcher reale |
| Download interrotto, ripreso con `Range`, in pausa, annullato; un solo download alla volta | collaudo UI | simulato, launcher reale |
| Installazione interrotta da un arresto forzato e ripristino al riavvio | collaudo UI | reale (processo terminato) |
| Aggiornamento del launcher da 1.3.1 e 1.3.3 a questa build, controllo di salute, ritorno alla versione precedente | job Windows della CI | reale |
| Salvataggi: registro delle operazioni, interruzione in ogni passaggio, profili per cartella | test + self-test | simulato e reale |
| Sicurezza dei pacchetti: percorsi fuori cartella, collegamenti, nomi riservati, rapporto di compressione, programmi non x64, nessuno script eseguito senza consenso e anteprima | test | simulato |

## Da verificare sul tuo PC

1. **Fluidità** con *Qualità massima* sul monitor 4K: animazioni alla frequenza del monitor, vetro
   liquido in tutte le pagine. In *Impostazioni del launcher → Profilo grafico* il testo indica la
   frequenza rilevata.
2. **Consumo a riposo** in Gestione attività, colonne CPU e GPU, con il launcher fermo su Home e su
   Prestazioni. Atteso: CPU vicina allo 0% su Home e GPU bassa; su Prestazioni piccoli picchi ogni secondo.
3. **Mentre giochi**: launcher in secondo piano senza animazioni e senza letture (tranne la pagina
   Prestazioni, se aperta).
4. DualSense via USB e Bluetooth; DualShock 4 con adattatore, se lo hai.
5. Chiusura della finestra durante un'installazione: *Attendi / Chiudi comunque*.
6. Arresto dal Task Manager durante un aggiornamento: alla riapertura il port torna com'era.
7. Disco esterno exFAT o chiavetta: installazione e ripristino.

## Limiti che restano

- **Misure grafiche**: nessuna misura è stata fatta su una scheda video vera. I numeri di questo
  documento vengono da WARP su una VM e servono a confrontare le versioni tra loro, non a prevedere il
  consumo sul tuo PC.
- **Frequenza del monitor**: letta all'avvio; con più monitor si usa la più alta.
- **HDR**: l'interfaccia resta SDR (vedi sopra).
- **Limite di banda**: aggiornamento del launcher e download di un port non possono più sovrapporsi,
  ma ciascuno applica il proprio limite.
- **CodeQL**: l'analisi passa; l'elenco degli avvisi non è leggibile con i permessi di questa sessione.

## Esito dell'ultima CI

{{ESITO_CI}}
