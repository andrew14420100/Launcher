# Port: importazione, versioni e formato dei pacchetti

Il launcher installa più port uno accanto all'altro e avvia sempre quello **in uso**. Un port nuovo
non richiede una nuova versione del launcher: basta il suo pacchetto, e se il launcher non lo
riconosce, un profilo JSON.

## Importare un port

Pagina **Gestione port** (gruppo Gestione):

| Da dove | Come |
|---|---|
| File ZIP | *Importa port…* o *Scegli il file…*, oppure trascina lo ZIP sulla finestra |
| Cartella | *Da cartella…*: un port già estratto o installato altrove. Viene copiato; l'originale resta com'è |
| Release GitHub | Aggiungi il repository (`autore/nome` o il suo indirizzo), poi *Cerca aggiornamenti* e *Installa* |

Prima di installare il launcher mostra un'anteprima con:

- **Origine**: *build ufficiale riconosciuta* (lo SHA-256 è nel catalogo), *SHA-256 uguale a quello
  pubblicato* (GitHub ne pubblica uno per il file) oppure *origine non verificata*. Lo SHA-256 lo calcola
  sempre il launcher: non va inserito a mano. Se quello pubblicato è diverso il file viene scartato.
- **Famiglia** e da cosa è stata dedotta: dalla struttura del motore (profilo) o solo dal nome dichiarato,
  indicato come *non verificato*. Il nome o la dimensione del file non decidono mai cosa è un pacchetto.
- **Architettura** letta dall'intestazione del programma (solo x64 è installabile).
- **Dipendenze**: le DLL che il motore importa e che non sono né nel pacchetto né in Windows. Di solito è
  il Visual C++ Redistributable.
- **Aggiornamento o installazione nuova**, con la versione di partenza e di arrivo.
- **Conflitti** che impediscono l'installazione (architettura, versione di base sbagliata, port da
  aggiornare non installato): in quel caso resta solo *Chiudi*.

Per un motore sconosciuto l'anteprima chiede quale programma avvia il gioco e con quali argomenti.
*Ricorda questo motore* salva un profilo in `UserData\port-profiles\utente-<id>.json`, così il pacchetto
successivo dello stesso port viene riconosciuto da solo.

### Installazione transazionale

Analisi → struttura → spazio su disco → dipendenze → estrazione in una cartella temporanea → verifica dei
file → sostituzione → attivazione. Se un passo fallisce, la versione installata torna al suo posto e viene
verificata file per file. Un file del motore tenuto aperto da un altro programma viene atteso, poi
segnalato con il nome del programma, senza modificare nulla.

## Versioni

Ogni aggiornamento conserva la versione sostituita (fino a 4 per port, la più recente di ciascuna; le copie
create a mano non vengono mai eliminate da sole). In *Versioni di …*: **Ripristina**, **Changelog**,
**Elimina**. Ripristinare una versione conserva quella installata.

Gli aggiornamenti del launcher (firmati, pagina Aggiornamenti) e quelli dei port sono separati.

## Isolamento

| Di ogni port | In comune |
|---|---|
| motore e librerie (`ports\<id>\bin`), `options.ini`, cache dei driver (`cache\ports\<id>`), variabili d'ambiente dichiarate, versioni conservate, changelog | preferenze del launcher, contenuti del gioco, shader compilati |

Cambiando port, le impostazioni del motore precedente vanno in
`UserData\backups\impostazioni-motore\` e quelle del nuovo partono dai suoi valori predefiniti.

### Salvataggi

- I port installati prima della 2.0 e quelli della famiglia larp usano `UserData\data`, come prima.
- Un port nuovo con un altro contratto ha i salvataggi in `UserData\ports\<id>\data`.
- Due port condividono i salvataggi solo se dichiarano lo stesso `save_format` e solo se lo scegli
  (*Avvio e salvataggi* in Gestione port). Senza formato dichiarato la condivisione non è disponibile.
- Prima di cambiare port, installare o aggiornare un port, o cambiare la cartella dei salvataggi, il
  launcher ne fa una copia (solo se sono cambiati dall'ultima).
- Ogni backup registra il port e il formato che lo hanno scritto. Un backup di un formato diverso da
  quello del port in uso non viene ripristinato: il launcher non converte, non sposta e non cancella
  salvataggi di runtime diversi.
- *Esporta…* copia un backup dove scegli, senza mai sostituire un file che c'è già.

## `port.json`: cosa il pacchetto dice di sé

Facoltativo, nella cartella principale dello ZIP o in `bin\` (al massimo due livelli di profondità).

```json
{
  "schema": 1,
  "id": "mio-port",
  "name": "Mio Port",
  "family": "LarpCity",
  "version": "1.2.0",
  "type": "full",
  "engine": "larp.exe",
  "arch": "x64",
  "contract": "larp",
  "dependencies": ["SDL3.dll"],
  "env": ["MIOPORT_SHADER_DIR={port_dir}\\shaders"],
  "changelog": "Novità della 1.2.0…",
  "repository": "autore/mio-port",
  "homepage": "https://github.com/autore/mio-port"
}
```

Pacchetto di aggiornamento incrementale (solo i file cambiati):

```json
{ "schema": 1, "id": "mio-port", "type": "update", "base": "1.2.0", "version": "1.2.1",
  "delete": ["vecchia.dll"], "changelog": "Correzioni" }
```

| Campo | Regole |
|---|---|
| `id` | `a-z`, `0-9`, `-`; inizia con lettera o cifra; massimo 40 caratteri |
| `type` | `full` o `update`. Un `update` richiede `version`, e `base` se vuole limitarsi a una versione |
| `contract` | `larp` (`<motore> run <gioco> --execute`, `LARP_DATA_DIR`, `LARP_CACHE_DIR`) o `custom` |
| `args` | solo `custom`: argomenti, con `{game_exe}` e `{game_dir}` |
| `env` | `NOME=valore`, `NOME` in maiuscolo; `{port_dir}` e `{bin_dir}`. `LARP_DATA_DIR`, `LARP_CACHE_DIR` e `PATH` non si possono cambiare |
| `delete` | percorsi relativi a `bin\`, mai fuori; il motore non può essere eliminato |

La versione del manifest prevale su quella scritta nel nome del file o della cartella.

Il repository da cui arrivano gli aggiornamenti si dichiara con `repository` (accettati anche `repo`,
`github`, `updates`, oppure `homepage` se è un indirizzo github.com), come `autore/nome` o come indirizzo
github.com. Se è valido, all'installazione il port viene collegato a quel repository in modo permanente:
da lì in poi le nuove versioni si leggono dalle sue release GitHub e in *Gestione port* compare il
pulsante *Aggiorna*, senza ZIP da inserire a mano. Un valore che non nomina un repository viene ignorato
e non blocca il pacchetto; un'associazione già fatta dall'utente non viene mai sostituita da quella
dichiarata da un pacchetto successivo. Se il pacchetto non dichiara nessun repository, l'utente può
scriverlo una volta sola nell'anteprima di importazione o con *Collega GitHub…* in *Gestione port*.

## Profili: riconoscere un port nuovo

Un file `.json` in `UserData\port-profiles\` (pulsante *Apri la cartella*) con un profilo o un elenco di
profili. Un profilo con lo stesso `id` di uno integrato lo sostituisce.

```json
{
  "id": "vodka",
  "name": "Vodka",
  "family": "Vodka",
  "engines": ["vodka.exe"],
  "files": ["vodka-runtime.dll"],
  "markers": ["Vodka engine"],
  "contract": "custom",
  "args": "--game \"{game_exe}\"",
  "dependencies": ["vcruntime140.dll"],
  "official": [ { "sha256": "<64 cifre esadecimali>", "version": "1.0.0", "what": "build pubblicata dall'autore" } ],
  "priority": 30
}
```

Un profilo riconosce un pacchetto **solo dalla struttura**: almeno un programma in `engines` e almeno una
verifica tra `files` (tutti in `bin\`), `markers` (testi tutti presenti nel programma) o `env_any`
(almeno una variabile letta dal programma). Un profilo senza verifiche (`aliases`) dà solo il nome alla
famiglia e non basta a dichiarare un port compatibile. Con più profili validi vince `priority` più alta.
Un profilo con errori viene ignorato e segnalato, senza bloccare gli altri.

## `runtime`: come si avvia un runtime nuovo, senza ricompilare il launcher

Un profilo o un `port.json` può descrivere l'avvio con un oggetto `runtime`. È un elenco di dati, non
un programma: il launcher esegue solo le operazioni qui sotto e rifiuta l'intera descrizione se una
regola non è rispettata.

```json
"runtime": {
  "exe": "bin/vodka.exe",
  "workdir": "{port_dir}",
  "args": ["--game", "{game_exe}", "--data", "{data_dir}"],
  "env": ["VODKA_CACHE={cache_dir}"],
  "config": ["bin/vodka.ini"],
  "saves": "{data_dir}/saves",
  "save_format": "vodka-1",
  "cache": "{cache_dir}",
  "allowed": ["{game_dir}"],
  "requirements": { "windows_build": 19041, "ram_gb": 16, "vram_gb": 6, "gpu": ["nvidia", "amd"], "cpu": ["avx2"] },
  "graphics": { "upscalers": ["fsr", "dlss"], "frame_generation": true, "hdr": true, "controllers": ["xinput", "dualsense"] },
  "prepare": [
    { "op": "mkdir", "path": "{data_dir}/saves" },
    { "op": "copy_if_missing", "from": "bin/vodka.default.ini", "path": "bin/vodka.ini" },
    { "op": "ini_set", "path": "bin/vodka.ini", "section": "paths", "key": "cache", "value": "{cache_dir}" }
  ],
  "verify": [
    { "op": "file_exists", "path": "bin/vodka-runtime.dll" },
    { "op": "sha256", "path": "bin/vodka.exe", "sha256": "<64 cifre esadecimali>" },
    { "op": "run", "args": ["--version"], "exit": 0, "expect": "Vodka", "timeout_s": 20 }
  ]
}
```

| Campo | Regole |
|---|---|
| `exe` | `.exe` relativo alla cartella del port, senza `..`. È l'unico programma che il launcher avvia |
| `args`, `env`, percorsi | segnaposto ammessi: `{port_dir}` `{bin_dir}` `{game_exe}` `{game_dir}` `{data_dir}` `{cache_dir}` `{saves_dir}`; altri vengono rifiutati |
| `env` | `NOME=valore`; non si possono cambiare `PATH`, `PATHEXT`, `COMSPEC`, `SYSTEMROOT`, `WINDIR`, `TEMP`, `TMP`, `USERPROFILE`, `APPDATA`, `LOCALAPPDATA`, `PROGRAMDATA`, `LARP_DATA_DIR`, `LARP_CACHE_DIR` |
| `config` | file di impostazioni del runtime, relativi e senza `..` |
| `allowed` | cartelle assolute in più (anche con segnaposto); usabili solo dopo la tua autorizzazione |
| `prepare` | solo `mkdir`, `copy_if_missing` (non sovrascrive mai), `ini_set` (solo `.ini`, `.cfg`, `.conf`, `.toml`) |
| `verify` | solo `file_exists`, `sha256`, `run` (il programma del port, timeout da 1 a 120 s) |
| `requirements` | confrontati con quello che il launcher legge del PC; un dato non leggibile non conta come mancante |
| `graphics` | funzioni dichiarate da chi distribuisce il port: mostrate, non provate |

Ogni percorso, dopo i segnaposto, deve restare nella cartella del port, del gioco, dei dati o della cache
del port, oppure in una cartella `allowed` autorizzata: altrimenti l'operazione si ferma.

**Autorizzazione.** Prima di installare, la finestra mostra le operazioni nell'ordine in cui avverranno, i
requisiti non soddisfatti e le funzioni grafiche dichiarate. Se la descrizione usa cartelle `allowed` o
passi `run`, chiede un consenso esplicito (casella non spuntata in partenza). Il consenso vale per quella
descrizione esatta (impronta SHA-256): se un aggiornamento la cambia, il launcher lo chiede di nuovo. Senza
consenso il port si installa ma non si avvia. In Gestione port: *Autorizza…*, *Revoca*, *Verifica ora*.

## Download dalle release GitHub

- Ogni port è collegato al repository che il suo pacchetto dichiara in `port.json` (`repository`, `repo`,
  `github`, `updates` o `homepage` github.com): l'associazione avviene da sola all'installazione, anche se
  il port è arrivato da uno ZIP o da una cartella, e subito dopo il launcher controlla se c'è già un
  aggiornamento. Se il pacchetto non dichiara nessun repository, l'utente lo scrive una volta sola
  nell'anteprima di importazione o con *Collega GitHub…* nella scheda *Aggiornamenti dei port* (per un
  port che lo dichiara ma non è ancora collegato c'è il collegamento in un clic); anche in quel caso il
  controllo parte subito. L'associazione resta nel registro dei port (`UserData\ports.json`: `release`,
  `releaseTag`, `channel`, `gpuVariant`) e non richiede modifiche al launcher per repository nuovi.
- Solo file `.zip` di release pubblicate (mai bozze), scaricati da github.com. Le pre-release si leggono
  solo per i port impostati su *Anche prerelease*.
- *Controlla aggiornamenti* legge i repository di tutti i port associati e confronta la release installata
  con quelle pubblicate. La versione si legge dal tag o dal titolo (`v1.2`, `1.2.3-beta.1`,
  `release-2024.05`, `Build 2.1`…); per un port installato da release vale il tag, perché il numero del
  motore può essere diverso da quello del repository.
- Il pacchetto si sceglie dal nome degli asset: un aggiornamento per la versione installata
  (`update`, `patch`, `incremental`, `from-1.2`) se c'è, altrimenti il completo (`full`, `complete`,
  o senza indicazioni). Tra varianti per scheda video (`nvidia`, `amd`/`radeon`, `intel`/`arc`) prende
  quella della scheda principale o quella scelta per il port; ignora sorgenti, simboli e build di debug.
  Se l'aggiornamento non si applica alla versione installata, ripiega una volta sul completo della stessa
  release.
- *Aggiorna* mostra novità, file, dimensione e se GitHub pubblica lo SHA-256; poi scarica, verifica,
  copia i salvataggi e installa con la stessa procedura transazionale dello ZIP: in caso di errore la
  versione precedente torna al suo posto. Impostazioni del motore modificate dall'utente restano.
- All'apertura il launcher controlla (al massimo ogni 6 ore; disattivabile). L'installazione automatica è
  spenta di base; se attiva, installa solo aggiornamenti con SHA-256 pubblicato, dello stesso port, con
  motore riconosciuto, senza dipendenze mancanti né conflitti e non precedenti a quello installato, e mai
  durante una partita. Gli altri restano in attesa di conferma, con una notifica.
- I repository aggiunti come fonte senza un port installato restano elencati con *Installa*.
- L'importazione manuale degli ZIP resta disponibile in ogni caso.
- Il download riprende da dove si è fermato, si mette in pausa, si annulla e rispetta il limite di
  velocità e la pausa durante il gioco di *Opzioni di download*. La pagina Download mostra percentuale,
  quantità, velocità e tempo rimanente.
- Finito il download, lo SHA-256 viene confrontato con quello pubblicato da GitHub (`digest` dell'asset,
  presente per i file caricati da giugno 2025); se manca, l'anteprima lo indica.
- La cronologia (ultimi 40 eventi) è in `UserData\downloads.json`.
