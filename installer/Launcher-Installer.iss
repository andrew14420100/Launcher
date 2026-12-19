; GIMZZY Launcher — installer per-user (Inno Setup 6).
; Viene compilato automaticamente da .github/workflows/release.yml (job "installer")
; su un runner windows-latest: l'output è GIMZZY-Launcher-Setup-<versione>-win-x64.exe.
; AppVersion arriva da riga di comando (/DAppVersion=...); il fallback è solo per uso manuale.
#ifndef AppVersion
  #define AppVersion "2.0.4"
#endif
#define AppName "GIMZZY Launcher"
#define AppPublisher "GIMZZY Launcher (progetto indipendente, non ufficiale)"
#define RepoRoot GetEnv("GITHUB_WORKSPACE")
#if RepoRoot == ""
  #define RepoRoot SourcePath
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
AppId=GIMZZYLauncher_6D24C8DD-ED2D-4109-8A0A-87C1EAF04829
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL=https://github.com/andrew14420100/Launcher
AppSupportURL=https://github.com/andrew14420100/Launcher/issues
AppUpdatesURL=https://github.com/andrew14420100/Launcher/releases
DefaultDirName={userprofile}\GIMZZY Launcher
DefaultGroupName=GIMZZY Launcher
DisableProgramGroupPage=yes
UsePreviousAppDir=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
MinVersion=10.0.18362
OutputDir={#RepoRoot}\dist
OutputBaseFilename=GIMZZY-Launcher-Setup-{#AppVersion}-win-x64
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
UninstallDisplayName=GIMZZY Launcher {#AppVersion}
UninstallDisplayIcon={app}\GIMZZY Launcher.exe
SetupLogging=yes
CloseApplications=force
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "italian"; MessagesFile: "compiler:Languages\Italian.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional shortcuts:"; Flags: unchecked

[Files]
; Gli stessi tre eseguibili firmati prodotti dal job "sign".
Source: "{#RepoRoot}\out\GIMZZY Launcher.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#RepoRoot}\out\GIMZZY Updater.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#RepoRoot}\out\APPLICA-FIX.exe"; DestDir: "{app}"; Flags: ignoreversion

; Payload completo della release FULL: motore, licenze, note e archivio sorgente.
Source: "{#RepoRoot}\distribution\bin\*"; DestDir: "{app}\bin"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#RepoRoot}\distribution\Game\LEGGIMI.txt"; DestDir: "{app}\Game"; Flags: ignoreversion
Source: "{#RepoRoot}\distribution\CHANGES.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#RepoRoot}\distribution\source\gimzzy-larp-src.zip"; DestDir: "{app}\source"; Flags: ignoreversion

; Documentazione della root, come nell'archivio FULL di tools/release/package.py.
Source: "{#RepoRoot}\package\LEGGIMI.txt"; DestDir: "{app}"; DestName: "LEGGIMI.txt"; Flags: ignoreversion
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
Name: "{group}\Uninstall GIMZZY Launcher"; Filename: "{uninstallexe}"
Name: "{autodesktop}\GIMZZY Launcher"; Filename: "{app}\GIMZZY Launcher.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\GIMZZY Launcher.exe"; Description: "Launch GIMZZY Launcher"; WorkingDir: "{app}"; Flags: postinstall nowait skipifsilent

; Nessun [UninstallDelete]: il disinstallatore rimuove solo i file installati e
; lascia intatti dati utente, salvataggi e impostazioni personali.
