; Inno Setup script for Snipnova.
; Built by .github/workflows/release.yml, which passes:
;   /DAppVersion=x.y.z  /DSourceDir=<publish folder>  /DOutputDir=<output folder>
; Local build (after `dotnet publish src\Snipnova.Desktop -c Release -r win-x64 -o publish`, which compiles the
; application ahead of time and needs the "Desktop development with C++" workload of Visual Studio):
;   iscc /DAppVersion=0.1.0 /DSourceDir=..\publish /DOutputDir=..\dist installer\Snipnova.iss

#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\publish"
#endif
#ifndef OutputDir
  #define OutputDir "..\dist"
#endif

#define AppName "Snipnova"
#define AppExeName "Snipnova.exe"
#define AppPublisher "Igor Babayan"
#define AppUrl "https://github.com/IgorBabayan/snipnova"

[Setup]
; Never change this GUID: Windows and App Launcher (AppCatalog.InnoAppId) recognise the installed app by it.
AppId={{322D06F2-4DE3-4201-8E92-7F2753A24A71}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
AppUpdatesURL={#AppUrl}/releases
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}
VersionInfoDescription={#AppName} Setup
DefaultDirName={autopf}\{#AppName}
DisableProgramGroupPage=yes
LicenseFile=..\LICENSE
UninstallDisplayIcon={app}\{#AppExeName}
OutputDir={#OutputDir}
; App Launcher looks for Snipnova-<version>-win-x64-setup.exe among the release assets.
OutputBaseFilename=Snipnova-{#AppVersion}-win-x64-setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Per user by default (no admin prompt); all users can be chosen in the dialog or with /ALLUSERS.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
; Snipnova keeps running in the tray: an update closes it, and reuses the folder and mode of the last install.
CloseApplications=force
RestartApplications=no
UsePreviousAppDir=yes
UsePreviousPrivileges=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; Without the debug symbols: nothing reads them on the user's machine.
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExeName}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Registry]
; "Start with Windows" is written by the app itself; the uninstaller takes it away again.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "Snipnova"; Flags: dontcreatekey uninsdeletevalue

[Run]
; Not after a silent install: App Launcher starts the app itself when it is asked to.
Filename: "{app}\{#AppExeName}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; The tray instance would keep its files locked.
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM {#AppExeName}"; Flags: runhidden; RunOnceId: "StopSnipnova"
