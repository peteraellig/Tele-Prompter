; Setup für Prompter4 (Inno Setup 7).
;
; Bauen mit:  setup\build.cmd
; Das veröffentlicht das Programm self-contained (kein .NET auf dem Ziel-PC nötig) und kompiliert dieses Skript.
; Das fertige Setup landet in ..\publish\.
;
; Auf dem Ziel-PC:
;   C:\Program Files\Prompter4      Programm samt .NET-Laufzeit (Steuerseite ist in die exe eingebettet)
;   C:\ProgramData\Prompter4        Texte (documents\), Einstellungen, frame-stats.log, crash.log, WebView2-Profil
;                                   - für alle Benutzer des PCs beschreibbar, bleibt beim Deinstallieren erhalten
;
; Prompter2 und Prompter3 bleiben unberührt (eigene AppId, eigener Ordner); sie können nebeneinander installiert sein.

#define AppName "Prompter4"
#define AppPublisher "Peter Aellig"
#define AppExeName "Prompter4.exe"

; Die Version kommt aus dem gebauten Programm (Prompter4.csproj), das Setup kann keine andere behaupten.
#define AppExePath "app\Prompter4.exe"
#if !FileExists(AppExePath)
  #error Zuerst veröffentlichen. build.cmd benutzen, das veröffentlicht und dann dieses Skript kompiliert.
#endif
#define AppVersion GetVersionNumbersString(AppExePath)

[Setup]
AppId={{D010D03E-1473-432B-8385-D1F8036AFE7B}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
VersionInfoVersion={#AppVersion}
DefaultDirName={autopf}\{#AppName}
DisableDirPage=yes
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
OutputDir=..\publish
OutputBaseFilename=Prompter4-Setup-{#AppVersion}
SetupIconFile=..\Prompter4\teleprompter_2.ico
UninstallDisplayIcon={app}\{#AppExeName}
UninstallDisplayName={#AppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
PrivilegesRequired=admin
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "de"; MessagesFile: "compiler:Languages\German.isl"

[Files]
; Das veröffentlichte Programm, self-contained.
Source: "app\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Dirs]
; Texte, Einstellungen, Logs und WebView2-Profil: für alle Benutzer des PCs, ohne Administratorrechte beschreibbar
Name: "{commonappdata}\Prompter4"; Permissions: users-modify

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExeName}"; WorkingDir: "{app}"
Name: "{group}\Datenordner (Texte, Logs)"; Filename: "{commonappdata}\Prompter4"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; WorkingDir: "{app}"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "Verknüpfung auf dem Desktop erstellen"; GroupDescription: "Zusätzliche Verknüpfungen:"

[Run]
; Firewall: NDI/OMT-Empfänger (auch auf anderen PCs) müssen den Prompter erreichen können. Ohne Regel blockiert
; Windows eingehende Verbindungen still, wenn "Bei neuem Programm nachfragen" aus ist (so auf Peters Laptop, 2026-12-07:
; NDI-Quelle unsichtbar). Erst löschen, damit ein Update keine doppelte Regel anlegt.
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""Prompter4 (NDI/OMT)"""; Flags: runhidden waituntilterminated
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall add rule name=""Prompter4 (NDI/OMT)"" dir=in action=allow program=""{app}\{#AppExeName}"" profile=any enable=yes"; Flags: runhidden waituntilterminated
Filename: "{app}\{#AppExeName}"; WorkingDir: "{app}"; Description: "Prompter4 jetzt starten"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""Prompter4 (NDI/OMT)"""; Flags: runhidden waituntilterminated; RunOnceId: "DelFirewallRule"

[Code]
const
  WebView2Client = '{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';

{ Das Steuerfenster ist ein WebView2: in Windows 11 enthalten, unter Windows 10 kann es fehlen. }
function WebView2Installed: Boolean;
var
  V: String;
begin
  Result :=
    (RegQueryStringValue(HKLM, 'SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\' + WebView2Client, 'pv', V) and (V <> '') and (V <> '0.0.0.0')) or
    (RegQueryStringValue(HKLM, 'SOFTWARE\Microsoft\EdgeUpdate\Clients\' + WebView2Client, 'pv', V) and (V <> '') and (V <> '0.0.0.0')) or
    (RegQueryStringValue(HKCU, 'Software\Microsoft\EdgeUpdate\Clients\' + WebView2Client, 'pv', V) and (V <> '') and (V <> '0.0.0.0'));
end;

function InitializeSetup: Boolean;
begin
  Result := True;
  if not WebView2Installed then
    Result := MsgBox(
      'Die Microsoft Edge WebView2 Runtime wurde auf diesem PC nicht gefunden.' + #13#10#13#10 +
      'Prompter4 zeigt sein Steuerfenster damit an. Sie ist Teil von Windows 11; unter Windows 10 bitte vor dem' + #13#10 +
      'ersten Start bei Microsoft herunterladen ("WebView2 Runtime", Evergreen).' + #13#10#13#10 +
      'Trotzdem weiter?',
      mbConfirmation, MB_YESNO) = IDYES;
end;

{ Ein Update ersetzt die Programmdateien: ein laufender Prompter muss sie zuerst freigeben. }
procedure CurStepChanged(CurStep: TSetupStep);
var
  Code: Integer;
begin
  if CurStep = ssInstall then
  begin
    Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#AppExeName}', '', SW_HIDE, ewWaitUntilTerminated, Code);
    Sleep(1000);
  end;
end;
