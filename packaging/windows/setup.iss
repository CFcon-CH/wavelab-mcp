; Windows package for one user, without administrator rights and without a signature.
; The build passes both values: ISCC /DAppVersion=<version> /DPublishDir=<folder with app and adapter>
#ifndef AppVersion
  #error AppVersion is missing
#endif
#ifndef PublishDir
  #error PublishDir is missing
#endif
#define AppTitle "WaveLab MCP Bridge"
#define AppExe "WaveLabMcpBridge.exe"

[Setup]
; Never change the AppId: updates and the uninstaller find the installation by it.
AppId={{78AE16A1-844D-4A10-AB42-DBF07929AB19}
AppName={#AppTitle}
AppVersion={#AppVersion}
AppPublisher=CFcon
VersionInfoVersion={#AppVersion}
DefaultDirName={autopf}\{#AppTitle}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Name from RunningMark.cs. Setup and uninstaller wait until the bridge and every adapter have ended. They end nothing themselves.
AppMutex=CFcon.WaveLabMcpBridge.Running
CloseApplications=no
SetupIconFile=..\..\src\App\Icons\AppIcon.ico
UninstallDisplayName={#AppTitle}
UninstallDisplayIcon={app}\{#AppExe}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Languages]
Name: "de"; MessagesFile: "compiler:Languages\German.isl"

[Messages]
BeveledMessage=Kein Produkt von Steinberg.

[Files]
; ignoreversion: a return to an older version has to replace newer files as well.
Source: "{#PublishDir}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppTitle}"; Filename: "{app}\{#AppExe}"

[Run]
Filename: "{app}\{#AppExe}"; Description: "{#AppTitle} starten"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; Only if nothing is left in it. Journal and proof of the setup are in folders of their own and always stay.
Type: dirifempty; Name: "{localappdata}\CFcon\WaveLabMcpClients"

[Code]
{ The app removes its own, unchanged entries at the clients and writes down what it did. The uninstaller only shows that. }
procedure CurUninstallStepChanged(Step: TUninstallStep);
var
  Report, Text, Extension, Prepared, Proof: String;
  Lines: TArrayOfString;
  Code, I: Integer;
begin
  if Step <> usUninstall then
    Exit;
  Report := ExpandConstant('{tmp}\clients.txt');
  if Exec(ExpandConstant('{app}\{#AppExe}'), '--remove-clients "' + Report + '"', '', SW_HIDE, ewWaitUntilTerminated, Code)
    and (Code = 0) and LoadStringsFromFile(Report, Lines) then
  begin
    for I := 0 to GetArrayLength(Lines) - 1 do
      Text := Text + Lines[I] + #13#10;
  end
  else
    Text := 'Die Einträge bei Claude Code und Codex konnten nicht geprüft werden. Sie bleiben stehen.'
      + ' Von Hand entfernen: claude mcp remove --scope user wavelab und codex mcp remove wavelab.'
      + ' Eine Erweiterung in Claude Desktop entfernen Sie dort selbst.';
  Log(Text);
  if UninstallSilent then
    Exit;
  MsgBox(Text, mbInformation, MB_OK);
  { Names from ClaudeDesktopExtension.cs. All files stay unless the user says that the extension is gone. }
  Extension := ExpandConstant('{localappdata}\CFcon\WaveLabMcpClients\WaveLabMcpBridge.mcpb');
  Prepared := ExpandConstant('{localappdata}\CFcon\WaveLabMcpClients\claude-desktop-prepared.txt');
  Proof := ExpandConstant('{localappdata}\CFcon\WaveLabMcpClients\claude-desktop.txt');
  if (FileExists(Extension) or FileExists(Prepared) or FileExists(Proof))
    and (MsgBox('Ist WaveLab in Claude Desktop schon entfernt?' + #13#10#13#10
      + 'Bei Ja werden die vorbereitete Erweiterung und ihr Herkunftsnachweis gelöscht. Im Zweifel Nein wählen, dann bleiben beide liegen.',
      mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES) then
  begin
    DeleteFile(Extension);
    DeleteFile(Prepared);
    DeleteFile(Proof);
  end;
end;
