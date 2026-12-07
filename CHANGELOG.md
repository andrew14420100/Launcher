# Changelog

Versioni del **launcher** (GIMZZY Launcher, GIMZZY Updater, APPLICA-FIX). Le versioni del
motore contenuto in `bin` sono indipendenti e compaiono nella pagina Aggiornamenti.
Formato: [Keep a Changelog](https://keepachangelog.com/it-IT/1.1.0/), numerazione [SemVer](https://semver.org/lang/it/).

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
