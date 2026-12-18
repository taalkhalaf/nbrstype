[Setup]
AppId={{780FDCD6-F430-426B-AC1B-713E590B68EC}
AppName=nbrstype
AppVersion={#ReleaseVersion}
AppPublisher=nbrstype contributors
DefaultDirName={localappdata}\nbrs\nbrs.Type
DefaultGroupName=nbrstype
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.17763
SetupMutex=Local\nbrstype.Setup
UninstallDisplayIcon={app}\nbrs.Type.exe
SetupIconFile=..\src\NbrsType\Assets\nbrstype.ico
OutputBaseFilename=nbrs.Type-{#ReleaseVersion}-Setup
WizardStyle=modern
Compression=zip
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "arabic"; MessagesFile: "compiler:Languages\Arabic.isl"

[CustomMessages]
english.StartTitle=Run at Windows sign-in
english.StartSubtitle=Choose whether nbrstype starts with Windows.
english.StartDescription=You can change this later under Settings > General.
english.StartOption=Start nbrstype when I sign in to Windows
english.CloseRunning=Exit nbrstype from its notification-area menu, then retry. Settings and saved phrases will be kept.
english.RunError=Setup could not update the Windows sign-in option. You can change it in nbrstype Settings.
arabic.StartTitle=التشغيل عند تسجيل الدخول إلى Windows
arabic.StartSubtitle=اختر ما إذا كنت تريد تشغيل nbrstype مع Windows.
arabic.StartDescription=يمكنك تغيير هذا الاختيار لاحقًا من الإعدادات ← عام.
arabic.StartOption=تشغيل nbrstype عند تسجيل الدخول إلى Windows
arabic.CloseRunning=اختر «خروج» من قائمة nbrstype بجوار الساعة ثم أعد المحاولة. ستبقى الإعدادات والنصوص المحفوظة.
arabic.RunError=تعذر تحديث خيار التشغيل مع Windows. يمكنك ضبطه من إعدادات nbrstype.

[Files]
Source: "{#PayloadPath}\*"; DestDir: "{app}"; Excludes: "*.pdb,*.ps1"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\nbrstype"; Filename: "{app}\nbrs.Type.exe"; WorkingDir: "{app}"

[Run]
Filename: "{app}\nbrs.Type.exe"; Description: "{cm:LaunchProgram,nbrstype}"; Flags: nowait postinstall skipifsilent

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  StateKey = 'Software\nbrstype\Installer';

var
  StartupPage: TInputOptionWizardPage;

function GetCurrentProcessId: Cardinal;
  external 'GetCurrentProcessId@kernel32.dll stdcall';
function ProcessIdToSessionId(ProcessId: Cardinal; var SessionId: Cardinal): Boolean;
  external 'ProcessIdToSessionId@kernel32.dll stdcall';

function IsRunning: Boolean;
var
  SessionId: Cardinal;
  Locator, Wmi, Processes: Variant;
begin
  Result := False;
  if not ProcessIdToSessionId(GetCurrentProcessId, SessionId) then
    Exit;
  try
    Locator := CreateOleObject('WbemScripting.SWbemLocator');
    Wmi := Locator.ConnectServer('.', 'root\cimv2');
    Processes := Wmi.ExecQuery('SELECT ProcessId FROM Win32_Process WHERE Name=''nbrs.Type.exe'' AND SessionId=' + IntToStr(SessionId));
    Result := Processes.Count > 0;
  except
    Log('WMI process check unavailable; the file-in-use check remains active.');
  end;
end;

procedure InitializeWizard;
var
  RunValue: String;
  Initialized, PreviousStartup: Cardinal;
begin
  StartupPage := CreateInputOptionPage(wpSelectDir,
    CustomMessage('StartTitle'), CustomMessage('StartSubtitle'), CustomMessage('StartDescription'), False, False);
  StartupPage.Add(CustomMessage('StartOption'));
  if RegQueryStringValue(HKCU, RunKey, 'nbrstype', RunValue) and (RunValue <> '') then
    StartupPage.Values[0] := True
  else if RegQueryDWordValue(HKCU, StateKey, 'StartupAfterUninstall', PreviousStartup) then
    StartupPage.Values[0] := PreviousStartup = 1
  else
    StartupPage.Values[0] :=
      not RegQueryDWordValue(HKCU, StateKey, 'StartupInitialized', Initialized) and
      not FileExists(ExpandConstant('{localappdata}\nbrstype\settings.json'));
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if IsRunning then
    Result := CustomMessage('CloseRunning');
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Executable: String;
  Success: Boolean;
begin
  if CurStep <> ssPostInstall then
    Exit;
  Executable := ExpandConstant('{app}\nbrs.Type.exe');
  if StartupPage.Values[0] then
    Success := RegWriteStringValue(HKCU, RunKey, 'nbrstype', '"' + Executable + '"')
  else if RegValueExists(HKCU, RunKey, 'nbrstype') then
    Success := RegDeleteValue(HKCU, RunKey, 'nbrstype')
  else
    Success := True;
  if not RegWriteStringValue(HKCU, StateKey, 'InstallExe', Executable) then
    Success := False;
  if not RegWriteDWordValue(HKCU, StateKey, 'StartupInitialized', 1) then
    Success := False;
  RegDeleteValue(HKCU, StateKey, 'StartupAfterUninstall');
  if not Success then
    SuppressibleMsgBox(CustomMessage('RunError'), mbInformation, MB_OK, IDOK);
end;

function InitializeUninstall: Boolean;
begin
  Result := not IsRunning;
  if not Result then
    SuppressibleMsgBox(CustomMessage('CloseRunning'), mbInformation, MB_OK, IDOK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Executable, Installed, RunValue: String;
  PreviouslyEnabled: Boolean;
begin
  if CurUninstallStep <> usPostUninstall then
    Exit;
  Executable := ExpandConstant('{app}\nbrs.Type.exe');
  if not RegQueryStringValue(HKCU, StateKey, 'InstallExe', Installed) or (CompareText(Installed, Executable) <> 0) then
    Exit;
  PreviouslyEnabled := RegQueryStringValue(HKCU, RunKey, 'nbrstype', RunValue) and
    ((CompareText(RunValue, '"' + Executable + '"') = 0) or (CompareText(RunValue, Executable) = 0));
  if PreviouslyEnabled then
    RegDeleteValue(HKCU, RunKey, 'nbrstype');
  RegWriteDWordValue(HKCU, StateKey, 'StartupAfterUninstall', Ord(PreviouslyEnabled));
  RegDeleteValue(HKCU, StateKey, 'InstallExe');
end;
