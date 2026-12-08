# GIMZZY Launcher · Gestione dei provider

Copia di lavoro del sorgente WPF 1.3.4 per Windows. **Home → Avvio rapido** riunisce i selettori di port e mod, l’importazione da ZIP e il controllo di compatibilità. La scelta del port è persistente, così come la scelta della mod per ciascun port. Il pulsante di avvio usa la selezione corrente. La gestione del motore GIMZZY incluso rimane disponibile negli aggiornamenti e il port locale si può usare sugli ZIP senza fonti configurate.

In Home scegli il port e la mod dai due selettori. **Disattiva mod** seleziona Nessuna mod per il port attivo. **Aggiorna GIMZZY da ZIP…** è disponibile in Home e in Aggiornamenti. Riconosce i metadati GIMZZY, mostra la versione e chiede conferma prima di installare con backup e rollback. Se lo ZIP contiene options.ini, il launcher usa quel file integralmente. La directory bin viene sostituita. I fix si applicano su richiesta in Gestione Fix. Salvataggi, cache e percorsi personali restano protetti. Non richiede di incollare uno SHA-256. L’hash calcolato localmente serve a rilevare modifiche allo ZIP dopo l’anteprima.

## Motori installati e profili di avvio

In **Aggiornamenti**, accanto a **Motore GIMZZY**, la scheda **Motori installati** consente di importare, selezionare e avviare i port. Il selettore è condiviso con Home. **Profilo di avvio…** permette di impostare gli argomenti del singolo port e la cartella di lavoro. Ogni riga è un argomento. Le voci {game_exe} e {game_dir} usano il file e la cartella configurati in **File di gioco**.

Per il layout LARP con il contratto di avvio riconosciuto, il launcher usa direttamente quel profilo. Gli script dell’archivio non vengono eseguiti. Il profilo automatico affianca l’avvio diretto per gli altri port e può essere sostituito dalle impostazioni. Installer, loader esterni e port che richiedono un ambiente speciale necessitano di un’integrazione apposita.

## Salvataggi condivisi

Una configurazione con salvataggi condivisi collega la cartella del profilo GIMZZY al percorso scelto, lasciando dove sono la cache e le impostazioni del motore principale. Anche i port LARP con profilo riconosciuto leggono quella cartella. Per altri port il launcher espone PORT_SAVES_DIR e il segnaposto {save_dir}. Il port deve supportare il percorso configurabile e usare il formato del titolo. La cartella comune vale per il titolo e il profilo indicati, e va usata da un motore alla volta.

## Importazione locale

In **Home → Avvio rapido → Importa port ZIP…** si può installare un port senza configurare fonti. Il launcher propone nome e versione dal nome dell’archivio e individua gli eseguibili Windows esaminando l’intestazione PE. Nome e versione sono modificabili. Se lo ZIP contiene più eseguibili, scegli quello del motore. L’installazione richiede conferma e l’avvio si fa dal selettore con **Avvia**.

La modalità locale controlla la struttura dello ZIP e rileva eventuali cambiamenti tra anteprima e installazione. L’identità del distributore e l’integrità rispetto alla release originale non sono verificate. Usa lo stesso nome per aggiornare un port locale. I port locali avviano una copia separata dalla release di ripristino. Se il port modifica la sua cartella di avvio, il launcher blocca gli avvii successivi da quella copia. Alcuni software richiedono un’installazione specifica, file del gioco autorizzati o istruzioni di avvio particolari.

**Controlla compatibilità** verifica architettura, integrità locale della release, presenza dei file del gioco e struttura della mod selezionata. Il launcher espone PORT_GAME_DIR e PORT_GAME_EXE per i port che supportano questo contratto. Compatibilità effettiva e prestazioni richiedono un test con il gioco.

## Mod da ZIP

In **Home → Avvio rapido → Importa mod ZIP…** l’anteprima mostra il contenuto testuale di README, INSTALL, LEGGIMI e nomi analoghi. Puoi salvare lo ZIP nella libreria e riaprire i documenti con **Leggi istruzioni**. Le istruzioni sono testo consultabile. Eventuali comandi non vengono interpretati.

**Avvia con la mod** usa la mod selezionata e il port importato selezionato in **Avvio rapido**. L’avvio è supportato per i port che caricano i dati da mods/ accanto all’eseguibile. Lo ZIP deve avere i dati sotto mods/, anche racchiusa in una cartella contenitore. Il launcher applica una sola mod per avvio e accetta un insieme di formati dati. Gli script, le DLL e gli installer non sono supportati. Le collisioni con file già presenti interrompono l’operazione.

Il launcher prepara una copia separata sotto la directory mod-runs del port. I file della release installata restano disponibili per l’avvio normale e il rollback. Le copie di avvio riuscite rimangono sul disco. I dati passati tramite le variabili PORT_*_DIR vanno in una directory distinta per mod. I port che non rispettano quelle variabili possono gestire i dati altrove.

### Shader per GIMZZY incluso

Seleziona **GIMZZY incluso** in Avvio rapido e importa lo ZIP con gli shader sostitutivi. Sono riconosciuti file .dxil denominati con l’hash di 16 cifre esadecimali e lo stadio vertex, pixel, compute o mesh, con eventuali file .views e .interface abbinati. Lo ZIP può contenere gli shader alla radice o in una cartella shader-replace. Il launcher copia gli shader originali in una directory separata, applica il pacchetto e passa la directory al motore tramite LARP_SHADER_REPLACE. La compatibilità dei binding è verificata dal motore durante l’esecuzione.

## Formato del manifest per verifiche indipendenti

Questo formato è usato dal gestore dei provider e dai test. La schermata Avvio rapido importa ZIP locali e non richiede `providers.json`.

| Campo della voce | Valore |
|---|---|
| `Id` | Identificatore stabile in minuscolo, con lettere ASCII, cifre e trattini |
| `ManifestUrl` | URL HTTPS del manifest ufficiale, senza redirect |
| `RsaModulus`, `RsaExponent` | Facoltativi e utilizzati insieme. Modulo ed esponente della chiave pubblica ufficiale in Base64, ottenuti separatamente da una fonte attendibile |

Il provider pubblica un oggetto JSON per la release corrente. Questo schema richiede una sola variante Windows per fonte. Il controllo aggiornamenti confronta esclusivamente le versioni dello stesso provider. Per installare una nuova release si seleziona il suo ZIP originale, ottenuto separatamente.

| Campo del manifest | Valore |
|---|---|
| `Schema` | Numero 1 |
| `Id` | Identificatore della voce configurata |
| `Version` | Versione major.minor.patch, con prerelease facoltativa |
| `Sha256` | SHA-256 ufficiale di 64 cifre esadecimali dello ZIP originale |
| `EntryPoint` | Percorso esatto di un file .exe nello ZIP, con separatori / |
| `Architecture` | x86, x64 o arm64 |
| `MinimumRamMiB` | RAM fisica minima in MiB, 0 se omessa |
| `MinimumWindowsBuild` | Build Windows minima, 0 se omessa |
| `GpuPciVendor` | Facoltativo, codice esadecimale PCI del produttore GPU di quattro cifre |
| `DataContract` | portable-env-v1, se il motore supporta le directory descritte sotto |

Se si configura una chiave, il publisher deve esporre la firma RSA PKCS#1 v1.5 con SHA-256 dei byte esatti del manifest. La firma è in Base64 all'indirizzo del manifest con suffisso .sig. La mancata verifica blocca il flusso. Con una fonte HTTPS senza firma, la corrispondenza del digest verifica l'integrità rispetto alla fonte configurata. L'interfaccia indica separatamente l'esito della firma e della compatibilità.

Il recupero avviene solo dalle fonti configurate. Una fonte indisponibile o non valida interrompe il riconoscimento. Un archivio privo di riscontro, o attribuito a più provider, viene respinto. Questa revisione supporta il manifest HTTPS ufficiale. L'API release GitHub, i file checksum testuali, altri formati di firma e il download automatico degli ZIP richiedono un adattatore aggiuntivo. Non sono inclusi provider o digest preconfigurati.

## Installazione e avvio

Ogni provider ha una directory propria. Il launcher estrae in una directory temporanea, verifica l'eseguibile PE e commuta il file di stato con una sostituzione atomica sullo stesso volume. La release precedente resta disponibile per il rollback. Le directory config, cache, saves e temp sono persistenti per provider, e i relativi percorsi sono passati come PORT_CONFIG_DIR, PORT_CACHE_DIR, PORT_SAVES_DIR e PORT_TEMP_DIR. Il motore deve rispettare il contratto. È isolamento dei dati tramite percorsi, senza confinamento a livello di sistema. Il rollback seleziona una release e lascia i dati persistenti nella rispettiva directory.

Il launcher ricontrolla i file della release prima di un avvio esplicito o di un rollback. Questi hash locali servono a rilevare modifiche dopo l'installazione. I requisiti dichiarati per architettura, build Windows, RAM e produttore GPU vengono controllati prima dell'installazione e dell'avvio. Il controllo PE conferma l'architettura dichiarata. La compatibilità non include una prova del driver, delle API grafiche o delle prestazioni effettive.

Gli ZIP sono limitati a 4 GiB compressi, 8 GiB estratti e 20.000 voci. L'estrazione respinge percorsi non validi, duplicati Windows, collisioni file/cartella, symlink, reparse point e rapporti di compressione eccessivi. I limiti dei byte valgono anche durante la copia.

## Build e verifica

Compilare con `build-local.ps1` da PowerShell con i Build Tools Visual Studio 2022 e .NET Framework 4.8. L'eseguibile prodotto richiede il file `GIMZZY Launcher.exe.config` affiancato. Per i test dei port usare `--port-selftest` seguito dal percorso assoluto di un file di report in una directory scrivibile. Il test usa ZIP sintetici, una fonte simulata, chiavi generate al momento e un'intestazione PE fittizia. I test end-to-end del proprietario richiedono la distribuzione separata del motore originale.
