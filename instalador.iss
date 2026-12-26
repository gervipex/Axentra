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
Compression=lzma2/max
SolidCompression=yes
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
Filename: {app}\Axentra.exe; Description: "{cm:LaunchProgram,Axentra}"; Flags: nowait postinstall skipifsilent; Check: OpensHere

[UninstallRun]
Filename: {app}\Axentra.exe; Parameters: --desinstalar; RunOnceId: dock; Flags: runhidden

[Code]
// Con permiso de administrador, Axentra sigue abierta sin ventana. Se le avisa: aparta su archivo y abre ella la versión nueva, sin perder el permiso.
// Las anteriores a la 0.8.13 no saben hacerlo y solo se les pide que se cierren.
var
  HandedOver: Boolean;

function Ask(What: String): Boolean;
var
  Request: String;
  I: Integer;
begin
  Request := ExpandConstant('{localappdata}\Axentra\abrir.txt');
  Result := False;
  if not DirExists(ExtractFileDir(Request)) or not SaveStringToFile(Request, What, False) then Exit;
  I := 0;
  while FileExists(Request) and (I < 20) do begin Sleep(100); I := I + 1; end;
  Result := I < 20;
  DeleteFile(Request);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Exe: String;
  I: Integer;
begin
  Result := '';
  Exe := ExpandConstant('{app}\Axentra.exe');
  if not FileExists(Exe) or not Ask('relevo') then Exit;
  I := 0;
  while FileExists(Exe) and (I < 30) do begin Sleep(100); I := I + 1; end;
  HandedOver := not FileExists(Exe);
  if not HandedOver and Ask('salir') then Sleep(800);
end;

function OpensHere: Boolean;
begin
  Result := not HandedOver;
end;

[UninstallDelete]
Type: files; Name: {app}\Axentra.exe.anterior
Type: files; Name: {app}\Axentra.exe.nueva
