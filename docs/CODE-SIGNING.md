# Firma Authenticode degli eseguibili (SignPath Foundation)

Windows SmartScreen avvisa per ogni programma scaricato senza una firma digitale con buona
reputazione. [SignPath Foundation](https://signpath.org) offre gratis certificati di firma ai
progetti open source; la pipeline è già pronta a usarli. Finché il progetto non è approvato,
le release escono senza firma Authenticode: aggiornamenti e pacchetti restano comunque protetti
dalla firma RSA del manifesto e dagli hash SHA-256.

## Requisiti di SignPath Foundation da conoscere prima di fare domanda

Sintesi delle [condizioni](https://signpath.org/terms) in vigore a dicembre 2026:

- **Approvazione discrezionale.** SignPath valuta reputazione e notorietà del progetto e può
  rifiutare senza obbligo di motivazione. Un repository giovane, con pochi utenti, ha poche
  probabilità di essere accettato subito.
- **Solo codice open source del progetto.** Si firmano soltanto i programmi compilati da questo
  repository (GIMZZY Launcher, GIMZZY Updater, APPLICA-FIX). Le DLL di terze parti del pacchetto
  completo (DLSS, FidelityFX, Agility SDK, runtime Visual C++) restano firmate dai rispettivi
  produttori; il motore `larp.exe` è un fork di un altro progetto e non rientra nella firma.
  SignPath chiede che nel progetto non ci sia codice proprietario: le DLL NVIDIA e AMD
  distribuite nel pacchetto completo potrebbero essere oggetto di domande in fase di valutazione.
- **Approvazione manuale di ogni release.** Ogni richiesta di firma va approvata da una persona
  sul portale SignPath. La pipeline attende fino a 24 ore e poi prosegue da sola.
- **Autenticazione a due fattori** obbligatoria su GitHub e su SignPath per chi ha ruoli nel
  progetto.
- **Politica di firma pubblicata** nella pagina del progetto (sezione «Code signing policy» del
  README, da completare dopo l'approvazione con la frase indicata più sotto).

## Configurazione dopo l'approvazione

1. Su [app.signpath.io](https://app.signpath.io) crea il progetto collegato a questo
   repository, come *Trusted Build System* scegli GitHub e installa l'app GitHub di SignPath.
2. Incolla come configurazione dell'artefatto il contenuto di
   [.signpath/artifact-configuration.xml](../.signpath/artifact-configuration.xml): firma i tre
   programmi e impone nome del prodotto e versione, come chiede SignPath Foundation.
3. Crea un utente CI con un token API e dagli il permesso di inviare richieste al progetto.
4. Nel repository GitHub, *Settings → Secrets and variables → Actions*:
   - secret `SIGNPATH_API_TOKEN`: il token API;
   - variabili `SIGNPATH_ORGANIZATION_ID`, `SIGNPATH_PROJECT_SLUG`, `SIGNPATH_POLICY_SLUG`.
5. Aggiorna la sezione «Code signing policy» del README con:
   «Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by
   [SignPath Foundation](https://signpath.org/)».

Dalla release successiva il job *Firma degli eseguibili* invia i tre programmi a SignPath e il
job *Pacchetti e collaudo* rifiuta di pubblicare se anche uno solo non ha una firma Authenticode
valida. Il manifesto degli aggiornamenti continua a essere firmato con `LAUNCHER_SIGNING_KEY`:
le due firme sono indipendenti.

## Cosa non cambia

- SmartScreen e Windows Defender non vengono mai disattivati né aggirati.
- Anche con la firma, nelle prime settimane SmartScreen può ancora mostrare l'avviso finché il
  certificato non accumula reputazione.
- Nessun servizio a pagamento: SignPath Foundation è gratuito per i progetti approvati.
