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
Filename: {app}\Axentra.exe; Description: "{cm:LaunchProgram,Axentra}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: {app}\Axentra.exe; Parameters: --desinstalar; RunOnceId: dock; Flags: runhidden

[Code]
// Con permiso de administrador, Axentra sigue abierta sin ventana: se le pide que se cierre para poder cambiar el archivo.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Request: String;
  I: Integer;
begin
  Request := ExpandConstant('{localappdata}\Axentra\abrir.txt');
  if DirExists(ExtractFileDir(Request)) and SaveStringToFile(Request, 'salir', False) then
  begin
    I := 0;
    while FileExists(Request) and (I < 20) do begin Sleep(100); I := I + 1; end;
    DeleteFile(Request);
    if I < 20 then Sleep(800);
  end;
  Result := '';
end;

[UninstallDelete]
Type: files; Name: {app}\Axentra.exe.anterior
Type: files; Name: {app}\Axentra.exe.nueva
