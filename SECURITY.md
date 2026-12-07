# Sicurezza

## Segnalare una vulnerabilità

Usa **Security → Report a vulnerability** in questo repository (segnalazione privata). Non aprire
issue pubbliche per problemi che permettono di installare codice non autorizzato, uscire dalla
cartella del launcher o leggere dati dell'utente. Indica versione del launcher, passi per
riprodurre e, se serve, un archivio di prova senza file di gioco.

Viene supportata solo l'ultima versione stabile.

## Come sono protetti gli aggiornamenti del launcher

- Il manifesto `launcher-update.json` è firmato con RSA-3072 (SHA-256, PKCS#1 v1.5). La chiave
  pubblica è compilata nel launcher ([tools/launcher-signing-public.pem](tools/launcher-signing-public.pem));
  la chiave privata esiste solo come secret `LAUNCHER_SIGNING_KEY` di GitHub Actions e non è mai
  nel repository.
- La firma viene verificata prima di leggere qualunque campo. Il manifesto deve indicare canale
  `stable`, una versione successiva a quella installata e un download nelle release di questo
  repository.
- Download solo via HTTPS, solo da `github.com` e dagli host di GitHub per i file delle release;
  ogni reindirizzamento viene controllato. Lo ZIP deve avere SHA-256 e dimensione del manifesto e
  contenere solo i file del launcher.
- La sostituzione avviene a launcher chiuso, dopo un backup; se il nuovo launcher non conferma
  l'avvio entro il tempo previsto, l'updater ripristina la versione precedente. Non servono
  privilegi di amministratore e l'antivirus non viene toccato.

## Pacchetti del motore

Lo ZIP scelto dall'utente viene confrontato con lo SHA-256 indicato prima di essere aperto.
L'estrazione rifiuta percorsi assoluti o con `..`, lettere di unità e percorsi UNC, flussi
alternativi NTFS, nomi riservati di Windows, collegamenti simbolici, voci duplicate, archivi
sproporzionati e file di gioco; ogni file estratto è verificato con il suo CRC. I dati
dell'utente sono esclusi dall'aggiornamento e ogni installazione si annulla da sola in caso di
errore.

## Sostituire la chiave di firma

Il launcher accetta un elenco di chiavi pubbliche (`UpdateSource.GitHub().Keys`), così una chiave
si cambia senza costringere nessuno a reinstallare:

1. Genera la nuova coppia fuori dal repository
   (`openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:3072 -out nuova.pem`).
2. Aggiungi la nuova chiave pubblica all'elenco, **lasciando quella attuale**, e pubblica una
   versione firmata ancora con la chiave attuale. I launcher installati la ricevono normalmente
   e da quel momento riconoscono entrambe le chiavi.
3. Quando quella versione è stata distribuita, sostituisci il secret `LAUNCHER_SIGNING_KEY` con la
   nuova chiave privata e `tools/launcher-signing-public.pem` con la nuova pubblica.
4. In una versione successiva togli la vecchia chiave dall'elenco.

## Se la chiave di firma è compromessa

Chi possiede la chiave può firmare aggiornamenti accettati dai launcher installati, ma solo se
riesce anche a pubblicarli nelle release di questo repository: il launcher scarica solo da lì.

1. Revoca subito il secret `LAUNCHER_SIGNING_KEY` e controlla le release pubblicate.
2. Pubblica, firmata con la chiave compromessa (l'unica che i launcher installati accettano), una
   versione che contiene soltanto la nuova chiave pubblica; poi firma tutto con la nuova.
3. Se anche il repository è compromesso, la nuova versione va installata a mano dal pacchetto
   completo: indicalo nelle note di rilascio.
