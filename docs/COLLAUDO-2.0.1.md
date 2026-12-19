# Collaudo di GIMZZY Launcher 2.0.1

Stato al 14 dicembre 2026, PR #9. Versione 2.0.1, pubblicata dal workflow Release dopo il merge in
`main` se tutti i controlli sono superati (esito in fondo).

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
| 28 | (introdotto e corretto in questa versione) Cache dello sfondo dimensionata da WPF sui DPI dello schermo principale | Su un secondo monitor con scala più alta lo sfondo sarebbe apparso sfocato | revisione del sorgente di WPF; reale (confronto sullo schermo della CI, un solo monitor) |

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

| Variante | Prestazioni, a74fe7c | Prestazioni, 161b567 | Aggiornamenti, a74fe7c | Aggiornamenti, 161b567 |
|---|---|---|---|---|
| tutto attivo (sfondo in cache) | 56,6% | 34,4% | 33,7% | 17,3% |
| senza animazioni | 23,0% | 6,8% | 7,3% | 0,0% |
| senza shader dello sfondo | 52,1% | 30,9% | 30,7% | 12,1% |
| senza shader del vetro (rifrazione) | 55,8% | 32,7% | 32,2% | 15,8% |
| senza sfocature | 1,7% | 0,9% | 3,0% | 0,6% |
| superfici opache | 29,7% | 21,9% | 14,4% | 9,2% |
| **sfondo senza cache** (come la 2.0.0) | **96,4%** | **96,3%** | 17,6% | 28,2% |
| letture di Prestazioni ferme | 34,1% | 14,4% | 34,1% | 33,8% |

Home resta tra 0,0% e 0,2% in tutte le varianti e in tutte le esecuzioni. Nelle esecuzioni precedenti,
quando la cache non c'era ancora, *tutto attivo* valeva 95–97% su Prestazioni e la variante con la
cache 43–67%.

Le tendenze ripetute in tutte le esecuzioni: a riposo Home costa quasi nulla con qualsiasi effetto; la
pagina Prestazioni costa soprattutto per le sfocature e per gli shader dello sfondo ripassati a ogni
lettura; la rifrazione del vetro liquido (`nolens`) pesa poco.

### Prima e dopo (CI)

Stessa macchina della CI (VM a 4 core, WARP), stesso collaudo. *Prima* è la prima esecuzione del
collaudo UI (d643f27): le correzioni funzionali c'erano già, quelle grafiche no. *Dopo* è 161b567, con
a74fe7c come ripetizione.

| Misura | Prima | Dopo (161b567) | Ripetizione (a74fe7c) |
|---|---|---|---|
| CPU a riposo dopo l'avvio (30 s) | 4,19% | 0,05% | 0,08% |
| Home a riposo | 17,90% | 0,00% | 0,10% |
| Gestione port a riposo | 9,02% | 0,03% | 0,00% |
| Download a riposo | 10,48% | 0,00% | 0,13% |
| Prestazioni a riposo (letture ogni secondo) | 96,00% | 14,83% | 20,05% |
| Aggiornamenti a riposo | 31,13% | 0,00% | 0,03% |
| Prestazioni: thread dell'interfaccia | non misurato | 0,6% | 0,6% |
| Fotogrammi al secondo sulle pagine ferme | non misurato | 0 | 0 |
| Ricostruzioni di pagine a riposo | 0 | 0 | 0 |
| Fine sessione: memoria privata | 673 MB | 419 MB | 416 MB |
| Fine sessione: handle / oggetti GDI | 1132 / 106 | 671 / 58 | 687 / 58 |
| Memoria dal 2° al 4° giro di tutte le pagine | −15,6 MB | +9,4 MB | −50,1 MB |

Le misure per pagina di *prima* erano prese 2,5 s dopo il cambio di pagina, quelle di *dopo* 8 s
dopo. Con il criterio vecchio una parte del valore di *prima* era la coda della transizione (punto 4
sopra), ma il valore all'avvio (stessa misura in entrambi) e quello di Prestazioni (96%, sempre
uguale, anche con 8 s di attesa senza la cache) mostrano lo stesso miglioramento. La memoria tra un
giro e l'altro oscilla di decine di MB senza crescere: nessuna perdita a ogni navigazione.

### La cache dello sfondo: nitidezza, memoria, 4K

- **Nessuna sfocatura** (reale, sullo schermo della CI): il collaudo fotografa Home come la compone
  Windows, con e senza cache, e le confronta. In 161b567 la differenza media di luminosità è 0,47 su
  255 (grana e rumore di WARP) e la nitidezza con la cache è il 100,1% di quella senza. Il controllo
  fallisce sotto il 95%.
- **Monitor con scale diverse** (revisione del codice WPF, correzione 28): WPF dimensiona la cache sui
  DPI dello schermo principale, letti una volta all'avvio (`DpiScale::PrimaryDisplayDpi`, sorgente
  pubblico di WPF). Su un secondo monitor con una scala più alta lo sfondo sarebbe stato ingrandito.
  Ora la cache si crea alla risoluzione del monitor della finestra e si ricalcola quando la finestra
  cambia monitor. La CI ha un solo schermo al 100%: questo caso va provato sul tuo PC.
- **Memoria video**: la cache copre la finestra più il 20% (le luci dello sfondo escono dai bordi).
  A 1440×900 sono 1728×1080 pixel, circa 7 MB; a 4K (3840×2160 fisici, a qualsiasi scala) 4608×2592,
  circa 48 MB. Oltre 8192 pixel per lato la cache non si usa e lo sfondo si disegna come nella 2.0.0.
- **Memoria del processo**: invariata (419 MB a fine sessione contro i 416 MB della ripetizione e i
  673 MB di prima).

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

Esito su 161b567 (20 scenari su 20) e sulla ripetizione a74fe7c (20 su 20).

| Scenario | Esito | Cosa è stato verificato |
|---|---|---|
| Avvio e inattività | OK | CPU a riposo 0,05% nei 30 s dopo l'apertura, 382 MB privati |
| Navigazione tra tutte le pagine, 4 giri | OK | 14 pagine, mediana 395–506 ms per pagina dopo il primo giro, memoria stabile |
| Ricerca nelle impostazioni | OK | «Risoluzione» trovata, apre *Avvio e audio* |
| Importazione di un port da ZIP | OK | anteprima e installazione di Collaudo Alfa 1.0.0 |
| Repository GitHub associato al port | OK | associazione salvata e usata dai controlli |
| Aggiornamento con una versione saltata (FULL) | OK | da 1.0.0 a 1.2.0 con il pacchetto completo |
| Installazione da una fonte GitHub, senza ZIP manuale | OK | port nuovo dalla release |
| *Aggiorna tutti*: incrementale, pre-release esclusa | OK | Alfa 1.2.0 → 1.3.0 con il pacchetto UPDATE (462 byte), Beta 1.1.0 FULL; pre-release ignorata |
| Download: uno alla volta, interruzione e ripresa, pausa, annullamento | OK | ripresa con `Range` a 19 MB, secondo download rifiutato con un messaggio, pausa a 0 byte |
| Chiusura della finestra durante un'installazione | OK | compare *Installazione in corso*, *Attendi* la completa |
| Cambio del port attivo e ritorno | OK | Collaudo Alfa 1.3.0, poi di nuovo GIMZZY 0.1.0, pronti per giocare |
| Testo e scorrimento dopo un aggiornamento della pagina | OK | conservati dopo due aggiornamenti |
| Pagine a riposo | OK | 0 ricostruzioni; thread dell'interfaccia ≤ 0,6%; 0 fotogrammi/s sulle pagine ferme |
| Errori: server, limite di richieste, repository non valido | OK | errore 500 spiegato, nessuna lettura sprecata dopo il limite, repository non valido segnalato |
| Disinstallazione con conferma | OK | port rimosso dopo conferma |
| Profilo grafico ed effetti: cambio e ritorno | OK | *Risparmio risorse* (letture ogni 2 s), *Opaco* e ritorno ad *Automatica* |
| Ogni pulsante di ogni pagina | OK | 51 pulsanti premuti, 9 dialoghi aperti e chiusi, nessun errore; esclusi avvio del gioco, rimozioni, cartelle e siti esterni |
| Chiusura forzata durante un'installazione e ripristino | OK | processo terminato; al riavvio *Installazione interrotta* proposta per il port |
| Causa del consumo di CPU, un effetto alla volta | OK | 8 varianti misurate (tabella sopra) e confronto di nitidezza con e senza cache |
| Fine sessione: memoria e risorse | OK | 419 MB, CPU 0,08%, 671 handle, 58 oggetti GDI |

Criteri invariati rispetto all'esecuzione che falliva su Prestazioni (2,2% del thread dell'interfaccia
contro un limite del 2%): il valore è sceso a 0,6% perché le barre ora si muovono con una
trasformazione invece di cambiare il ritaglio, che obbligava a ricalcolare l'impaginazione a ogni
fotogramma.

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
| Aggiornamento del launcher da 1.3.1, 1.3.3 e 2.0.0 a questa build con il profilo di un utente, controllo di salute, ritorno alla versione precedente | job Windows della CI | reale (pacchetti pubblicati, passaggio all'updater fatto dallo strumento di collaudo) |
| Aggiornamento trovato da sé dal launcher 2.0.0 su GitHub, con impostazioni, personalizzazione, salvataggi, configurazioni del motore, un secondo port attivo e il suo repository | workflow *Verifica della release pubblicata*, dopo la pubblicazione | reale (release pubblicata) |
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
8. Con due monitor a scale diverse: lo sfondo resta nitido spostando la finestra sul monitor con la
   scala più alta (correzione 28).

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

Ultima CI della PR (9e55753, stesso codice del launcher della release):

| Controllo | Esito |
|---|---|
| Test automatici (265, Linux e Windows) | superati |
| Self-test del launcher installato da zero | superato |
| Aggiornamento reale da 1.3.1, 1.3.3 e 2.0.0 a 2.0.1 con il profilo di un utente | superato |
| Impostazioni grafiche con il motore del pacchetto e con un port 3.0.0 | superate |
| Collaudo dell'interfaccia, 20 scenari, compreso il confronto di nitidezza della cache | superato |
| Schermate di tutte le pagine (1080p, 1440p, 4K, scala 125/150/200%) | superate |
| Pacchetti, manifesto firmato con chiave di prova e verifica con il codice del launcher (Linux) | superati |
| CodeQL (C#, Python, Actions) | superato |

Il primo tentativo della prova da 2.0.0 (4655904) era fallito perché il registro dei port
(`UserData\ports.json`) era confrontato byte per byte. La differenza era solo nella scansione del
motore che il launcher tiene nel registro: la 2.0.0 lo aveva letto prima di scriverci le icone
personalizzate e la 2.0.1 lo ha riletto (dimensione, data e hash del programma, che è identico prima e
dopo). Ora il collaudo confronta tutti i campi dei port dell'utente (id, nome, versione, cartella,
motore, fonte, repository, release, canale, salvataggi), il port attivo e il proprietario delle
impostazioni, e stampa le differenze del file: superato.

Il workflow Release ripete CI e CodeQL prima di pubblicare. Dopo la pubblicazione il workflow
*Verifica della release pubblicata* controlla i file pubblicati e l'aggiornamento trovato da sé dal
launcher 2.0.0 originale.

## Verifica dopo la pubblicazione (14 dicembre)

Release: https://github.com/andrew14420100/Launcher/releases/tag/v2.0.1 (workflow Release
49187981248, tutti i job verdi). Workflow *Verifica della release pubblicata*, run 49194021670:

| Controllo | Esito |
|---|---|
| `releases/latest` di GitHub indica v2.0.1 | superato |
| SHA-256 dei due pacchetti (FULL 173.755.273 byte, aggiornamento 1.016.294 byte) uguale a `SHA256SUMS.txt` | superato |
| Firma del manifesto verificata con la chiave pubblica del repository (`openssl`) e con il codice del launcher | superato |
| Il manifesto punta al pacchetto leggero, con dimensione e SHA-256 corretti; nessun salvataggio, cache, chiave o file di gioco nei pacchetti | superato |
| Launcher 2.0.0 originale, scaricato dalla release v2.0.0, con il profilo di un utente: trova da solo la 2.0.1 su GitHub, la scarica, la verifica e la passa all'updater, senza reinstallazione | superato: 31 s dall'avvio alla conferma della 2.0.1 |
| Dati dell'utente dopo l'aggiornamento: impostazioni, personalizzazione, salvataggi, configurazioni del motore, cache shader, due port | identici, 439 file su 439 |
| Port attivo (`collaudo-secondo`), proprietario delle impostazioni e repository GitHub associato (`gimzzy-collaudo/port-di-prova`, v1.0.0) | conservati |
| Riavvio normale della 2.0.1: nessun nuovo aggiornamento proposto | superato |
| Controllo degli aggiornamenti dei port verso la vera API di GitHub | eseguito: risposta reale di GitHub per il repository associato |

Le prime due esecuzioni della verifica sono fallite per errori dello script di collaudo, non del launcher:
- un errore di sintassi PowerShell (`$From:`);
- `Set-Ini` con `$null` che scriveva `launcher_update_auto = ` vuoto invece di togliere la chiave. Il
  parametro era tipizzato `[string]`, e la 2.0.0 legge un valore vuoto come «disattivato».

Corretto lo script, il launcher ha seguito il comportamento predefinito. Nella terza esecuzione il job
dei file si è bloccato perché il runner di GitHub era stato perso (nessun registro disponibile);
rieseguito, è passato in 40 secondi.

Limite: l'aggiornamento di un port scaricando un vero pacchetto da una release GitHub non è verificato
dal vivo, perché non esiste un repository pubblico di port che siamo autorizzati a distribuire. Il
repository associato nel collaudo non esiste e GitHub risponde 404; il flusso completo di download,
FULL, UPDATE e *Aggiorna tutti* è verificato con la copia locale di GitHub nei 20 scenari del collaudo
dell'interfaccia.
