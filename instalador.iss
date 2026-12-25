; Crea dist/Instalar-Axentra.exe. Se instala en la carpeta del usuario: no pide permisos y Axentra puede actualizarse sola.
#ifndef Version
  #error Falta /DVersion=x.y.z
#endif

[Setup]
AppId=Axentra
AppName=Axentra
AppVersion={#Version}
AppVerName=Axentra
AppPublisher=Axentra
AppPublisherURL=https://github.com/gervipex/Axentra
DefaultDirName={localappdata}\Programs\Axentra
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
MinVersion=10.0.17763
OutputDir=dist
OutputBaseFilename=Instalar-Axentra
SetupIconFile=src\Axentra\Assets\axentra.ico
UninstallDisplayIcon={app}\Axentra.exe
WizardStyle=modern
; El programa ya viene comprimido.
Compression=none
CloseApplications=yes

[Languages]
Name: es; MessagesFile: compiler:Languages\Spanish.isl

[Tasks]
Name: escritorio; Description: "{cm:CreateDesktopIcon}"

[Files]
Source: dist\Axentra\Axentra.exe; DestDir: {app}; Flags: ignoreversion

[Icons]
Name: {userprograms}\Axentra; Filename: {app}\Axentra.exe
Name: {userdesktop}\Axentra; Filename: {app}\Axentra.exe; Tasks: escritorio

[Run]
Filename: {app}\Axentra.exe; Description: "{cm:LaunchProgram,Axentra}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: {app}\Axentra.exe; Parameters: --desinstalar; RunOnceId: dock; Flags: runhidden

[UninstallDelete]
Type: files; Name: {app}\Axentra.exe.anterior
Type: files; Name: {app}\Axentra.exe.nueva
