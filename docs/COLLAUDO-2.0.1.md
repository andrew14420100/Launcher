# Collaudo di GIMZZY Launcher 2.0.1

Stato al 13 dicembre 2026, PR #9. **La versione non è pubblicata.** `Directory.Build.props` resta a
2.0.0 finché la pubblicazione non viene approvata: solo allora si porta a 2.0.1, si mette la data nel
changelog e la PR entra in `main`.

Questo collaudo è partito dalla 2.0.0 pubblicata e ha cercato problemi che i 206 test esistenti non
coprivano. Dove il codice si può eseguire fuori da Windows, il problema ha ora un test che fallisce sulla 2.0.0. Il codice dell'interfaccia WPF non gira nei test su Linux: lì la correzione è indicata come «revisione del codice» ed è compilata ed eseguita solo nel self-test su Windows.

## Livelli di verifica

- **Revisione del codice**: letto e corretto, compilato senza errori, ma nessun test lo esercita direttamente.
- **Reale**: eseguito davvero, con il launcher compilato su Windows (CI) o con dati veri (release
  GitHub di questo repository, motore reale del pacchetto FULL).
- **Simulato**: la logica del launcher è provata, ma l'ambiente è finto: server HTTP scritto dal test,
  report HID costruiti a mano, motori sintetici con intestazione PE valida, interruzioni ottenute
  copiando il disco a metà installazione. Non dimostra la compatibilità con hardware o runtime veri.
- **Sul tuo PC**: non si può verificare senza il tuo computer. Le cartelle del tuo PC risultano non
  raggiungibili da questa sessione cloud, quindi nulla di questa colonna è stato provato.

## Problemi trovati e corretti

| # | Problema nella 2.0.0 | Effetto per chi usa il launcher | Verifica |
|---|---|---|---|
| 1 | Con il gioco avviato, l'installazione di un aggiornamento in coda usciva senza avvisare | *Aggiorna tutti* restava bloccato fino al riavvio del launcher | revisione del codice |
| 2 | Un controllo già in corso non chiudeva la richiesta successiva | Pulsante *Controlla aggiornamenti* senza risposta | revisione del codice |
| 3 | Limite di richieste GitHub (403 con `X-RateLimit-Remaining: 0`, 429) trattato come errore di rete e ritentato | Altre richieste sprecate; il controllo veniva segnato come eseguito e non ripetuto per 6 ore | simulato (server scritto dal test) |
| 4 | Risposta 416 alla ripresa di un download | Il file parziale restava e ogni tentativo falliva | simulato |
| 5 | Un errore 5xx durante la ripresa veniva letto come file corrotto | Messaggio sbagliato («integrità») e download ricominciato inutilmente | simulato |
| 6 | Pre-release confrontate come testo (`rc10` prima di `rc2`); numeri oltre 2³¹ | Proposta una versione più vecchia come aggiornamento | simulato (test con release reali e casi costruiti) |
| 7 | *Versioni* usava una scelta del pacchetto diversa da quella dell'aggiornamento automatico | Poteva proporre un UPDATE per una base non installata o la variante sbagliata della scheda video | simulato |
| 8 | Interruzione improvvisa durante un'installazione | Port lasciato a metà: `bin` spostato, file mescolati tra vecchia e nuova versione | simulato (disco copiato a metà installazione, poi ripristino) |
| 9 | Interruzione durante l'importazione dei salvataggi | Cartella dei salvataggi assente alla riapertura (i dati restavano nella copia `.prima-*`) | reale (self-test su Windows) |
| 10 | L'aggiornamento del launcher poteva partire durante il download di un port | Due download insieme, banda divisa, launcher riavviato a metà | revisione del codice |
| 11 | Chiusura della finestra durante un'installazione senza conferma | Installazione interrotta a metà (ora comunque recuperabile, vedi 8) | revisione del codice; da provare sul tuo PC |
| 12 | Impostazioni ed elenchi scritti con sostituzione semplice | Se un antivirus apriva il file in quel momento, la scrittura falliva e la modifica andava persa | simulato (test della scrittura; l'antivirus non è riproducibile qui) |
| 13 | Copia dei salvataggi prima di cambiare port eseguita sul thread dell'interfaccia | Finestra bloccata per secondi con molti salvataggi | revisione del codice; da provare sul tuo PC |
| 14 | Intel Arc considerate integrate; Radeon Vega e serie M considerate dedicate; con due schede si sceglieva per VRAM | Variante del pacchetto sbagliata sui portatili con due schede | simulato (nomi reali delle schede, 15 casi) |
| 15 | DualShock 4 con adattatore wireless (PID 0BA0) non riconosciuto | Icone Xbox con un controller PlayStation | revisione (il lettore HID lo riconosceva già, l'elenco dei dispositivi no) |
| 16 | Collegando un controller con le scorciatoie aperte, le icone non cambiavano; tasti HID rimasti premuti dopo un cambio di finestra | Icone sbagliate; movimento continuo nel menu al ritorno | revisione del codice |
| 17 | Aggiornare la pagina aperta la ricostruiva da capo | Si perdeva lo scorrimento e il testo appena scritto | revisione; self-test e schermate CI senza regressioni |
| 18 | Nomi riservati di Windows `COM¹`–`COM³`, `LPT¹`–`LPT³` accettati nei pacchetti | Un pacchetto poteva creare file non eliminabili | simulato |
| 19 | Testo di stato troncato nella barra laterale | Messaggio illeggibile | reale (schermate CI) |

## Aree verificate senza problemi

| Area | Come | Livello |
|---|---|---|
| Sicurezza dei pacchetti: percorsi fuori cartella, collegamenti, nomi riservati, dimensione e rapporto di compressione, programmi non x64 | test + revisione del codice | simulato |
| Script e variabili d'ambiente dei port: nulla si esegue senza consenso esplicito, anteprima delle operazioni | test + revisione | simulato |
| Aggiornamento del launcher: preparazione, sostituzione, controllo di salute e ritorno alla versione precedente | da 1.3.1 e 1.3.3 a 2.0.0 sulla CI | reale |
| Aggiornamento di un port da release GitHub, SHA-256, associazione permanente al repository | release vere di questo repository sulla CI | reale |
| Pacchetti FULL e UPDATE: base controllata, file da togliere dichiarati | test | simulato |
| Salvataggi incompatibili: mai cancellati, convertiti o spostati in automatico | test + revisione | simulato |
| Pulsanti: ogni pulsante ha un'azione, nessuna pagina vuota | revisione + self-test | reale |
| Timer delle pagine: partono all'apertura, si fermano alla chiusura | revisione | — |
| Un solo download alla volta per i port | test | simulato |
| Layout a 1280×720, 1080p, 1440p, 4K, scala 125/150/200% | schermate CI | reale (rendering software di Windows Server) |
| Avvio e memoria | misure CI, vedi sotto | reale (macchina CI, non il tuo PC) |

## Prestazioni (CI Windows, 2.0.0 pubblicata)

| Misura | Valore |
|---|---|
| Primo fotogramma a freddo | 1088 ms |
| Primo fotogramma a caldo (mediana) | 819 ms |
| Memoria all'avvio (mediana) | 228 MB |
| CPU a riposo | 0,36% di un core (la 1.3.4 ne usava il 368%) |
| Memoria dopo 10 giri di tutte le pagine | stabile, 258–272 MB privati |

La CI non ha una scheda video: le animazioni sono disegnate in software. La loro fluidità reale va
vista sul tuo PC.

## Da verificare sul tuo PC

1. DualSense via USB e via Bluetooth: icone, scorciatoie, nessun tasto bloccato dopo Alt+Tab.
2. DualShock 4 con adattatore wireless, se lo hai.
3. Scheda NVIDIA, AMD o Intel reale: variante del pacchetto scelta, avvio del motore.
4. Portatile con scheda integrata più dedicata: deve essere scelta la dedicata.
5. Fluidità delle animazioni a 4K e con scala al 150–200%.
6. Chiusura della finestra durante un'installazione: deve comparire la richiesta *Attendi / Chiudi comunque*.
7. Interruzione reale (chiusura dal Task Manager durante un aggiornamento): alla riapertura il port deve
   tornare com'era, con un avviso.
8. Limite reale di GitHub: molti controlli ravvicinati senza token devono mostrare l'ora in cui riprovare.
9. Disco esterno exFAT o chiavetta: installazione e ripristino.

## Limiti che restano

- **Cambio di profilo dei salvataggi**: tra due rinomine c'è una finestra di pochi millisecondi. Un
  crash proprio lì lascia i dati nella cartella di parcheggio e nella copia ZIP, ma non li rimette a
  posto da solo.
- **Primo port in assoluto interrotto**: un'installazione nuova (non un aggiornamento) interrotta lascia
  una cartella incompleta, che compare come port non valido da rimuovere a mano.
- **Limite di banda**: aggiornamento del launcher e download di un port applicano ciascuno il proprio
  limite; ora non possono più sovrapporsi (punto 10), quindi in pratica non si sommano.
- **Pagine trattenute in memoria**: dopo il giro completo restano vive 4 pagine (una per tipo), sempre
  le stesse; la memoria non cresce nei giri successivi.
- **CodeQL**: l'elenco degli avvisi non è leggibile con i permessi di questa sessione.

## Esito dell'ultima CI

Vedi la sezione aggiornata nella PR #9.
