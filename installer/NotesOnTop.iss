; Instalador do Notes on Top (Inno Setup 6).
; Gere com: powershell -ExecutionPolicy Bypass -File installer\build-installer.ps1

#define AppName "Notes on Top"
#define AppExe "NotesOnTop.exe"
#define AppSource "..\publish\" + AppExe
#define AppVersion GetVersionNumbersString(AppSource)

[Setup]
AppId={{6B2E7C1A-4F3D-4C8E-9A51-2D7F0B9E6A13}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Thiago
VersionInfoVersion={#AppVersion}
; instala só para o usuário atual, sem pedir administrador (%LocalAppData%\Programs\Notes on Top)
PrivilegesRequired=lowest
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
SetupIconFile=..\NotesOnTop\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
OutputDir=Output
OutputBaseFilename=NotesOnTop-Setup-{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=no

[Languages]
Name: "ptbr"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[Tasks]
Name: "startup"; Description: "Abrir o Notes on Top junto com o Windows"; GroupDescription: "Opções:"
Name: "desktopicon"; Description: "Criar atalho na área de trabalho"; GroupDescription: "Opções:"; Flags: unchecked

[Files]
Source: "{#AppSource}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; mesmo valor que a opção "Iniciar com o Windows" do menu da bandeja usa
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "NotesOnTop"; \
    ValueData: """{app}\{#AppExe}"""; Tasks: startup; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "NotesOnTop"; \
    Tasks: not startup; Flags: deletevalue uninsdeletevalue

[Run]
Filename: "{app}\{#AppExe}"; Description: "Abrir o Notes on Top agora"; Flags: nowait postinstall

[Code]
// Pede para o app em execução salvar as notas e fechar (NotesOnTop.exe --quit) antes de copiar/remover arquivos.
procedure QuitRunningApp(const ExePath: String);
var
  ResultCode: Integer;
begin
  if FileExists(ExePath) then
  begin
    Exec(ExePath, '--quit', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Sleep(1500);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  // usa o exe novo (extraído em {tmp}) para fechar o app, esteja ele rodando de onde for
  ExtractTemporaryFile('{#AppExe}');
  QuitRunningApp(ExpandConstant('{tmp}\{#AppExe}'));
  Result := '';
end;

function InitializeUninstall(): Boolean;
begin
  QuitRunningApp(ExpandConstant('{app}\{#AppExe}'));
  Result := True;
end;
