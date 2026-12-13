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
| motore e librerie (`ports\<id>\bin`), `options.ini`, cache dei driver (`cache\ports\<id>`), variabili d'ambiente dichiarate, versioni conservate, changelog | salvataggi (`LARP_DATA_DIR`), preferenze del launcher, contenuti del gioco, shader compilati |

Cambiando port, le impostazioni del motore precedente vanno in
`UserData\backups\impostazioni-motore\` e quelle del nuovo partono dai suoi valori predefiniti. Nessuna
installazione, aggiornamento, ripristino o rimozione elimina o sovrascrive i salvataggi.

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

## Download dalle release GitHub

- Solo repository aggiunti a mano, salvati in `UserData\port-sources.json`; solo file `.zip` delle release
  pubblicate (mai bozze; pre-release no), scaricati da github.com.
- Le release si leggono quando premi *Cerca aggiornamenti*, non in sottofondo.
- Il download riprende da dove si è fermato, si mette in pausa, si annulla e rispetta il limite di
  velocità e la pausa durante il gioco di *Opzioni di download*. La pagina Download mostra percentuale,
  quantità, velocità e tempo rimanente.
- Finito il download, lo SHA-256 viene confrontato con quello pubblicato da GitHub (`digest` dell'asset,
  presente per i file caricati da giugno 2025); se manca, l'anteprima lo indica.
- La cronologia (ultimi 40 eventi) è in `UserData\downloads.json`.
