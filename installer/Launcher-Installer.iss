; GIMZZY Launcher — installer per-utente (Inno Setup 6).
; Viene compilato automaticamente da .github/workflows/release.yml (job "installer")
; su un runner windows-latest: l'output è GIMZZY-Launcher-Setup-<versione>-win-x64.exe.
; Versione e radice del repository arrivano da riga di comando:
;   ISCC.exe /DAppVersion=X.Y.Z /DRepoRoot=C:\percorso\repo installer\Launcher-Installer.iss
; Senza define si usano i valori qui sotto (compilazione manuale dalla radice del repo,
; dopo launcher\build.ps1 che lascia gli eseguibili in out\).
#define AppName "GIMZZY Launcher"
#ifndef AppVersion
  #define AppVersion "2.0.4"
#endif
#define AppPublisher "GIMZZY Launcher (progetto indipendente, non ufficiale)"
#ifndef RepoRoot
  #define RepoRoot GetEnv("GITHUB_WORKSPACE")
#endif
#if RepoRoot == ""
  #define RepoRoot SourcePath + ".."
#endif
#if !FileExists(RepoRoot + "\\out\\GIMZZY Launcher.exe")
  #error "Manca out\GIMZZY Launcher.exe: compila prima con launcher\build.ps1."
#endif
#if !FileExists(RepoRoot + "\\out\\GIMZZY Updater.exe")
  #error "Manca out\GIMZZY Updater.exe: compila prima con launcher\build.ps1."
#endif
#if !FileExists(RepoRoot + "\\out\\APPLICA-FIX.exe")
  #error "Manca out\APPLICA-FIX.exe: compila prima con launcher\build.ps1."
#endif
#if !FileExists(RepoRoot + "\\distribution\\bin\\larp.exe")
  #error "Manca distribution\bin\larp.exe: checkout completo del repository richiesto."
#endif

[Setup]
AppId={{6D24C8DD-ED2D-4109-8A0A-87C1EAF04829}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
VersionInfoVersion={#AppVersion}.0
VersionInfoProductName={#AppName}
VersionInfoProductVersion={#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL=https://github.com/andrew14420100/Launcher
AppSupportURL=https://github.com/andrew14420100/Launcher/issues
AppUpdatesURL=https://github.com/andrew14420100/Launcher/releases
; Il launcher tiene dati, salvataggi, port e aggiornamenti accanto all'eseguibile
; (UserData\, Game\, ports\): serve una cartella dell'utente, scrivibile senza
; permessi di amministratore. Mai Program Files.
DefaultDirName={localappdata}\Programs\GIMZZY Launcher
DefaultGroupName=GIMZZY Launcher
DisableProgramGroupPage=yes
UsePreviousAppDir=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.18362
OutputDir={#RepoRoot}\dist
OutputBaseFilename=GIMZZY-Launcher-Setup-{#AppVersion}-win-x64
SetupIconFile={#RepoRoot}\tools\gimzzy.ico
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
UninstallDisplayName=GIMZZY Launcher {#AppVersion}
UninstallDisplayIcon={app}\GIMZZY Launcher.exe
SetupLogging=yes
CloseApplications=force
RestartApplications=no

[Languages]
Name: "italian"; MessagesFile: "compiler:Languages\Italian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; Gli stessi tre eseguibili (firmati, se SignPath è configurato) prodotti dal job "sign".
Source: "{#RepoRoot}\out\GIMZZY Launcher.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#RepoRoot}\out\GIMZZY Updater.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#RepoRoot}\out\APPLICA-FIX.exe"; DestDir: "{app}"; Flags: ignoreversion

; Payload completo della release FULL (tools/release/package.py): motore, testi,
; licenze e archivio sorgente GPL.
Source: "{#RepoRoot}\distribution\bin\*"; DestDir: "{app}\bin"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#RepoRoot}\distribution\Game\LEGGIMI.txt"; DestDir: "{app}\Game"; Flags: ignoreversion
Source: "{#RepoRoot}\distribution\CHANGES.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#RepoRoot}\distribution\source\gimzzy-larp-src.zip"; DestDir: "{app}\source"; Flags: ignoreversion
; options.ini è dell'utente (il launcher lo modifica): su reinstallazione/aggiornamento resta il suo.
Source: "{#RepoRoot}\distribution\options.ini"; DestDir: "{app}"; Flags: onlyifdoesntexist

; Documentazione della root, come nell'archivio FULL.
Source: "{#RepoRoot}\package\LEGGIMI.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#RepoRoot}\package\LEGGIMI-LAUNCHER.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#RepoRoot}\package\COPYRIGHT-GIMZZY.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#RepoRoot}\package\CREDITS.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#RepoRoot}\package\KEYBOARD.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#RepoRoot}\package\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#RepoRoot}\package\UPDATES-FORMAT.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#RepoRoot}\package\SOURCE-LEGGIMI.txt"; DestDir: "{app}\source"; DestName: "LEGGIMI.txt"; Flags: ignoreversion
Source: "{#RepoRoot}\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[Icons]
Name: "{group}\GIMZZY Launcher"; Filename: "{app}\GIMZZY Launcher.exe"; WorkingDir: "{app}"
Name: "{group}\APPLICA-FIX"; Filename: "{app}\APPLICA-FIX.exe"; WorkingDir: "{app}"
Name: "{group}\{cm:UninstallProgram,GIMZZY Launcher}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\GIMZZY Launcher"; Filename: "{app}\GIMZZY Launcher.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\GIMZZY Launcher.exe"; Description: "{cm:LaunchProgram,GIMZZY Launcher}"; WorkingDir: "{app}"; Flags: postinstall nowait skipifsilent

; Nessun [UninstallDelete]: il disinstallatore rimuove solo i file installati e
; lascia intatti dati utente, salvataggi, port e impostazioni personali.
