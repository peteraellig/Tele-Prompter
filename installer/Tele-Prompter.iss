#ifndef AppVersion
  #define AppVersion "1.0.2.2"
#endif
#ifndef PublishDir
  #define PublishDir "..\artifacts\publish"
#endif

[Setup]
AppId={{89C6C1DD-0B7E-4F36-AAB1-72D47353CC24}
AppName=Tele-Prompter
AppVersion={#AppVersion}
AppPublisher=Tele-Prompter
AppPublisherURL=https://github.com/peteraellig/Tele-Prompter
AppSupportURL=https://github.com/peteraellig/Tele-Prompter/issues
DefaultDirName={localappdata}\Programs\Tele-Prompter
DefaultGroupName=Tele-Prompter
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
DisableProgramGroupPage=yes
LicenseFile=..\LICENSE
SetupIconFile=..\Teleprompter\teleprompter_2.ico
UninstallDisplayIcon={app}\Teleprompter.exe
OutputDir=..\artifacts\installer
OutputBaseFilename=Tele-Prompter-Setup-{#AppVersion}-win-x64
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
AppMutex=Teleprompter-SingleInstance-b6e6a6a2-2f0b-4b8b-9b0e-9b6b9f0b6a2e

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "german"; MessagesFile: "compiler:Languages\German.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\artifacts\prerequisites\MicrosoftEdgeWebview2Setup.exe"; Flags: dontcopy

[Icons]
Name: "{group}\Tele-Prompter"; Filename: "{app}\Teleprompter.exe"; WorkingDir: "{app}"
Name: "{group}\User Guide - Bedienungsanleitung"; Filename: "{app}\docs\Teleprompter_user_guide.pdf"
Name: "{autodesktop}\Tele-Prompter"; Filename: "{app}\Teleprompter.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\Teleprompter.exe"; Description: "{cm:LaunchProgram,Tele-Prompter}"; Flags: nowait postinstall skipifsilent

[Code]
function HasWebView2: Boolean;
var
  Version: String;
  Key: String;
begin
  Key := 'Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';
  Result := (RegQueryStringValue(HKLM32, Key, 'pv', Version) and (Version <> '') and (Version <> '0.0.0.0')) or
            (RegQueryStringValue(HKCU, Key, 'pv', Version) and (Version <> '') and (Version <> '0.0.0.0'));
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ExitCode: Integer;
begin
  Result := '';
  if not HasWebView2 then
  begin
    ExtractTemporaryFile('MicrosoftEdgeWebview2Setup.exe');
    if not Exec(ExpandConstant('{tmp}\MicrosoftEdgeWebview2Setup.exe'), '/silent /install', '', SW_HIDE, ewWaitUntilTerminated, ExitCode) then
      Result := 'Microsoft Edge WebView2 could not be installed. Please install the WebView2 Runtime and run setup again.'
    else if not HasWebView2 then
      Result := 'Microsoft Edge WebView2 is required. Check your internet connection, install the WebView2 Runtime and run setup again.';
  end;
end;
