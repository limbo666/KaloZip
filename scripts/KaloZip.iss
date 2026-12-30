; KaloZip Installer Script (Inno Setup 6)
; Per-user installation — no administrator privileges required.

#ifndef MyAppVersion
  #define MyAppVersion "0.4.5.3"
#endif

#define MyAppName "KaloZip"
#define MyAppPublisher "Hand Water Pump"
#define MyAppURL "http://www.georgousis.info"
#define MyAppRepo "https://github.com/limbo666/KaloZip"
#define MyAppExeName "KaloZip.App.exe"
#define PortableDir "..\dist\KaloZip-v" + MyAppVersion + "-win-x64-portable"

[Setup]
AppId={{8D6F72B3-5C41-4A1E-9B0F-3E1F7C2A8D91}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppRepo}
AppUpdatesURL={#MyAppRepo}/releases
DefaultDirName={localappdata}\Programs\{#MyAppName}
DefaultGroupName={#MyAppName}
PrivilegesRequired=lowest
DisableProgramGroupPage=yes
OutputDir=..\dist
OutputBaseFilename=KaloZip-Setup-v{#MyAppVersion}
SetupIconFile=..\src\KaloZip.App\Assets\kalozip.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; GroupDescription: "Additional options:"
Name: "contextmenu"; Description: "Add KaloZip to Windows Explorer right-click & right-drag menus"; GroupDescription: "Windows integration:"; Flags: checkedonce
Name: "fileassoc"; Description: "Associate common archive types (.zip, .7z, .rar, .tar…) with KaloZip"; GroupDescription: "Windows integration:"; Flags: unchecked

[Files]
Source: "{#PortableDir}\*"; DestDir: "{app}"; Excludes: "KaloZipShellExt.dll"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#PortableDir}\KaloZipShellExt.dll"; DestDir: "{app}"; Flags: ignoreversion restartreplace uninsrestartdelete

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
; Explorer cascading KaloZip submenu on folders & files (per-user HKCU)
Root: HKCU; Subkey: "Software\Classes\Directory\shell\KaloZipMenu"; ValueType: string; ValueName: "MUIVerb"; ValueData: "KaloZip"; Flags: uninsdeletekey; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\Directory\shell\KaloZipMenu"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\Directory\shell\KaloZipMenu"; ValueType: string; ValueName: "SubCommands"; ValueData: ""; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\Directory\shell\KaloZipMenu\shell\01_Add"; ValueType: string; ValueName: "MUIVerb"; ValueData: "Add to archive…"; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\Directory\shell\KaloZipMenu\shell\01_Add"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\Directory\shell\KaloZipMenu\shell\01_Add\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" --add ""%1"""; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\Directory\shell\KaloZipMenu\shell\02_QuickZip"; ValueType: string; ValueName: "MUIVerb"; ValueData: "Add to ZIP (instant)"; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\Directory\shell\KaloZipMenu\shell\02_QuickZip"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\Directory\shell\KaloZipMenu\shell\02_QuickZip\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" --quick-zip ""%1"""; Tasks: contextmenu

Root: HKCU; Subkey: "Software\Classes\*\shell\KaloZipMenu"; ValueType: string; ValueName: "MUIVerb"; ValueData: "KaloZip"; Flags: uninsdeletekey; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\*\shell\KaloZipMenu"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\*\shell\KaloZipMenu"; ValueType: string; ValueName: "SubCommands"; ValueData: ""; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\*\shell\KaloZipMenu\shell\01_Add"; ValueType: string; ValueName: "MUIVerb"; ValueData: "Add to archive…"; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\*\shell\KaloZipMenu\shell\01_Add"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\*\shell\KaloZipMenu\shell\01_Add\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" --add ""%1"""; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\*\shell\KaloZipMenu\shell\02_QuickZip"; ValueType: string; ValueName: "MUIVerb"; ValueData: "Add to ZIP (instant)"; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\*\shell\KaloZipMenu\shell\02_QuickZip"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\*\shell\KaloZipMenu\shell\02_QuickZip\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" --quick-zip ""%1"""; Tasks: contextmenu

; Native COM right-drag extraction handler (per-user HKCU)
Root: HKCU; Subkey: "Software\Classes\CLSID\{{B6D4E5B2-7D3A-4C9E-9A51-6E8F2C1D4A77}"; ValueType: string; ValueName: ""; ValueData: "KaloZip Drag & Drop Extract Handler"; Flags: uninsdeletekey; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\CLSID\{{B6D4E5B2-7D3A-4C9E-9A51-6E8F2C1D4A77}\InprocServer32"; ValueType: string; ValueName: ""; ValueData: "{app}\KaloZipShellExt.dll"; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\CLSID\{{B6D4E5B2-7D3A-4C9E-9A51-6E8F2C1D4A77}\InprocServer32"; ValueType: string; ValueName: "ThreadingModel"; ValueData: "Apartment"; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\Directory\shellex\DragDropHandlers\KaloZipDrop"; ValueType: string; ValueName: ""; ValueData: "{{B6D4E5B2-7D3A-4C9E-9A51-6E8F2C1D4A77}"; Flags: uninsdeletekey; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\Folder\shellex\DragDropHandlers\KaloZipDrop"; ValueType: string; ValueName: ""; ValueData: "{{B6D4E5B2-7D3A-4C9E-9A51-6E8F2C1D4A77}"; Flags: uninsdeletekey; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\Directory\Background\shellex\DragDropHandlers\KaloZipDrop"; ValueType: string; ValueName: ""; ValueData: "{{B6D4E5B2-7D3A-4C9E-9A51-6E8F2C1D4A77}"; Flags: uninsdeletekey; Tasks: contextmenu

; Optional archive file associations (per-user HKCU)
Root: HKCU; Subkey: "Software\Classes\KaloZip.Archive"; ValueType: string; ValueName: ""; ValueData: "KaloZip Archive"; Flags: uninsdeletekey; Tasks: fileassoc
Root: HKCU; Subkey: "Software\Classes\KaloZip.Archive\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: fileassoc
Root: HKCU; Subkey: "Software\Classes\KaloZip.Archive\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: fileassoc
Root: HKCU; Subkey: "Software\Classes\.zip"; ValueType: string; ValueName: ""; ValueData: "KaloZip.Archive"; Tasks: fileassoc
Root: HKCU; Subkey: "Software\Classes\.7z"; ValueType: string; ValueName: ""; ValueData: "KaloZip.Archive"; Tasks: fileassoc
Root: HKCU; Subkey: "Software\Classes\.rar"; ValueType: string; ValueName: ""; ValueData: "KaloZip.Archive"; Tasks: fileassoc
Root: HKCU; Subkey: "Software\Classes\.tar"; ValueType: string; ValueName: ""; ValueData: "KaloZip.Archive"; Tasks: fileassoc
Root: HKCU; Subkey: "Software\Classes\.gz"; ValueType: string; ValueName: ""; ValueData: "KaloZip.Archive"; Tasks: fileassoc
Root: HKCU; Subkey: "Software\Classes\.bz2"; ValueType: string; ValueName: ""; ValueData: "KaloZip.Archive"; Tasks: fileassoc
Root: HKCU; Subkey: "Software\Classes\.xz"; ValueType: string; ValueName: ""; ValueData: "KaloZip.Archive"; Tasks: fileassoc
Root: HKCU; Subkey: "Software\Classes\.cab"; ValueType: string; ValueName: ""; ValueData: "KaloZip.Archive"; Tasks: fileassoc
Root: HKCU; Subkey: "Software\Classes\.iso"; ValueType: string; ValueName: ""; ValueData: "KaloZip.Archive"; Tasks: fileassoc
Root: HKCU; Subkey: "Software\Classes\.001"; ValueType: string; ValueName: ""; ValueData: "KaloZip.Archive"; Tasks: fileassoc

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Launch {#MyAppName}"; Flags: nowait postinstall skipifsilent
