# Pubblicare una versione del launcher

## Una tantum: la chiave di firma

Il workflow firma il manifesto con il secret `LAUNCHER_SIGNING_KEY` e si ferma se manca.

1. *Settings → Secrets and variables → Actions → New repository secret*.
2. Nome `LAUNCHER_SIGNING_KEY`, valore: l'intero contenuto del file PEM della chiave privata,
   righe `-----BEGIN PRIVATE KEY-----` e `-----END PRIVATE KEY-----` comprese.
3. Conserva una copia della chiave fuori da GitHub (gestore di password o supporto cifrato).
   Se va persa i launcher installati non accetteranno più aggiornamenti automatici: vedi
   [SECURITY.md](../SECURITY.md).

Per generare una nuova coppia (solo in caso di sostituzione):

```bash
openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:3072 -out launcher-signing-key.pem
openssl pkey -in launcher-signing-key.pem -pubout -out tools/launcher-signing-public.pem
```

La chiave pubblica va poi riportata anche in `UpdateSource.GitHub()`; il test
`PublicKeyInRepositoryMatchesTheOneBuiltIntoTheLauncher` segnala se i due valori divergono.

## Ogni versione

1. Aggiorna `<Version>` in `Directory.Build.props` (SemVer: correzioni → patch, funzioni →
   minor, cambi incompatibili → major).
2. Aggiungi in `CHANGELOG.md` la sezione `## [X.Y.Z] - AAAA-MM-GG`: diventa la nota della
   release e il testo «Novità» mostrato nel launcher.
3. Unisci tutto in `main` dopo che la CI è verde.
4. Crea e pubblica il tag:

   ```bash
   git tag -a vX.Y.Z -m "GIMZZY Launcher X.Y.Z"
   ```

   ```bash
   git push origin vX.Y.Z
   ```

Il workflow [release.yml](../.github/workflows/release.yml):

1. controlla che il tag sia `vX.Y.Z`, uguale a `Directory.Build.props`, presente nel changelog e
   successivo all'ultima release;
2. esegue la CI completa (build e test su Windows con .NET Framework 4.8 e .NET 8, test su Linux)
   e CodeQL;
3. compila gli eseguibili Windows x64 e ne controlla la versione;
4. crea `GIMZZY-Launcher-X.Y.Z-win-x64.zip`, `SHA256SUMS.txt` e `launcher-update.json`;
5. firma il manifesto, verifica la firma con la chiave pubblica del repository e controlla
   l'intera release con lo stesso codice del launcher (`tools/release/verify`);
6. pubblica la release come «latest» solo dopo aver caricato tutti i file.

Se un passaggio fallisce la release non viene creata e i launcher installati non vedono nulla.
Dopo aver corretto il problema: *Actions → Release → Run workflow*, scegliendo il tag in «Use workflow from».

I tag con suffisso (`v1.4.0-beta.1`) vengono rifiutati: il launcher segue solo il canale stabile.

## Requisito minimo

Se una versione richiede che prima sia installata una versione intermedia, aggiungi
`--min-version X.Y.Z` alla chiamata di `tools/release/manifest.py` nel workflow: i launcher più
vecchi mostreranno un messaggio invece di aggiornarsi.
