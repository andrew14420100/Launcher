# distribution/

File che, insieme agli eseguibili compilati, formano il pacchetto completo
`GIMZZY-Launcher-X.Y.Z-FULL-win-x64.zip` (vedi `tools/release/package.py`).

| Percorso | Contenuto |
|---|---|
| `bin/` | motore larp (build GIMZZY) con le librerie ridistribuibili: DLSS, Streamline e Reflex (NVIDIA), FidelityFX (AMD), D3D12 Agility SDK e Visual C++ runtime (Microsoft), SDL3, shader correttivi. `manifest.sha256` elenca l'hash di ogni file. |
| `Game/LEGGIMI.txt` | la cartella dei contenuti dell'utente: nel pacchetto è vuota |
| `options.ini` | opzioni di avvio con i valori predefiniti del launcher |
| `CHANGES.txt` | modifiche del motore |
| `source/gimzzy-larp-src.zip` | sorgente completo di `bin/larp.exe` (GPL-3.0-or-later), da distribuire insieme al programma |

Non vanno mai qui: `UserData`, `cache`, salvataggi, configurazioni personali, file di gioco,
chiavi. `package.py` rifiuta di creare il pacchetto se ne trova.

## Aggiornare il motore

1. Sostituisci il contenuto di `bin/` con la nuova build (senza file aggiunti dall'utente, come
   `bin/mfg` o `bin/ultrawide`, e con `larp.exe` senza icone personalizzate).
2. Aggiorna `bin/version.ini`, `CHANGES.txt` e `source/gimzzy-larp-src.zip`.
3. Rigenera `bin/manifest.sha256`:

   ```bash
   python3 tools/release/manifest-bin.py distribution/bin
   ```

Il test `DistributionTests` verifica che manifest e file coincidano.
