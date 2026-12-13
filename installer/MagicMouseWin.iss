; Inno Setup 6 script for MagicMouseWin.
; Built by CI (.github/workflows/build.yml):
;   iscc /DAppVersion=x.y.z /DAppDir=<published app> /DDriverDir=<driver .sys + .cer> installer\MagicMouseWin.iss
;
; The driver is not Microsoft-signed yet, so Windows only loads it in Test Mode. If Test Mode
; is off, Setup explains this, asks for consent, turns it on and finishes installing the driver
; after the restart (scripts\enable-testmode.ps1, scripts\setup-driver.ps1). With Secure Boot
; on, Test Mode can't be turned on and Setup stops before changing anything.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef AppDir
  #define AppDir "..\out\app-sc"
#endif
#ifndef DriverDir
  #define DriverDir "..\out\driver"
#endif

[Setup]
AppId={{8E3C2A51-7B4D-4F0A-9C61-2D5E8F1B7A34}
AppName=MagicMouseWin
AppVersion={#AppVersion}
AppVerName=MagicMouseWin {#AppVersion} (preview)
AppPublisher=MagicMouseWin project
AppPublisherURL=https://github.com/kucerajosef/MagicMouseWin
AppSupportURL=https://github.com/kucerajosef/MagicMouseWin/issues
DefaultDirName={autopf}\MagicMouseWin
DisableProgramGroupPage=yes
DisableDirPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\out\installer
OutputBaseFilename=MagicMouseWin-Setup-{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\assets\MagicMouseWin.ico
UninstallDisplayIcon={app}\MagicMouseWin.exe
UninstallDisplayName=MagicMouseWin
CloseApplications=force
RestartApplications=no
UsedUserAreasWarning=no

[Tasks]
Name: autostart; Description: "Start MagicMouseWin when I sign in (scrolling and gestures need the app running)"

[Files]
Source: "{#AppDir}\MagicMouseWin.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion
Source: "{#DriverDir}\MagicMouseFilter.sys"; DestDir: "{app}\driver"; Flags: ignoreversion
Source: "{#DriverDir}\MagicMouseFilter.cer"; DestDir: "{app}\driver"; Flags: ignoreversion
Source: "..\scripts\install.ps1"; DestDir: "{app}\driver"; Flags: ignoreversion
Source: "..\scripts\uninstall.ps1"; DestDir: "{app}\driver"; Flags: ignoreversion
Source: "..\scripts\DeviceFilters.ps1"; DestDir: "{app}\driver"; Flags: ignoreversion
Source: "..\scripts\setup-driver.ps1"; DestDir: "{app}\driver"; Flags: ignoreversion
Source: "..\scripts\enable-testmode.ps1"; DestDir: "{app}\driver"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\MagicMouseWin"; Filename: "{app}\MagicMouseWin.exe"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "MagicMouseWin"; ValueData: """{app}\MagicMouseWin.exe"""; Tasks: autostart
; Without autostart, still start the app once after the Test Mode restart.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\RunOnce"; ValueType: string; ValueName: "MagicMouseWin"; ValueData: """{app}\MagicMouseWin.exe"""; Tasks: not autostart; Check: TestModeSetup

[Run]
Filename: "{app}\MagicMouseWin.exe"; Description: "Start MagicMouseWin now"; Flags: postinstall nowait skipifsilent; Check: DriverReady

[UninstallRun]
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\driver\uninstall.ps1"""; Flags: runhidden waituntilterminated; RunOnceId: "RemoveDriver"

[UninstallDelete]
Type: filesandordirs; Name: "{commonappdata}\MagicMouseWin"

[Code]
const
  KoFiUrl = 'https://ko-fi.com/joku157600';
  MarkerKey = 'Software\MagicMouseWin';
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  RunOnceKey = 'Software\Microsoft\Windows\CurrentVersion\RunOnce';

var
  TestModeNeeded: Boolean;  { Test Mode is off: Setup turns it on, the driver installs after a restart }
  RestartNeeded: Boolean;
  DriverOk: Boolean;
  ConsentPage: TInputOptionWizardPage;

function TestSigningActive: Boolean;
var
  Opts: String;
begin
  Result := RegQueryStringValue(HKLM64, 'SYSTEM\CurrentControlSet\Control', 'SystemStartOptions', Opts) and
            (Pos('TESTSIGNING', Uppercase(Opts)) > 0);
end;

function DwordIsOne(const Key, Name: String): Boolean;
var
  V: Cardinal;
begin
  Result := RegQueryDWordValue(HKLM64, Key, Name, V) and (V = 1);
end;

function SecureBootOn: Boolean;
begin
  Result := DwordIsOne('SYSTEM\CurrentControlSet\Control\SecureBoot\State', 'UEFISecureBootEnabled');
end;

function MemoryIntegrityOn: Boolean;
begin
  Result := DwordIsOne('SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity', 'Enabled');
end;

function TestModeSetup: Boolean;
begin
  Result := TestModeNeeded;
end;

function DriverReady: Boolean;
begin
  Result := DriverOk;
end;

function NeedRestart: Boolean;
begin
  Result := RestartNeeded;
end;

function InitializeSetup: Boolean;
begin
  Result := True;
  TestModeNeeded := not TestSigningActive;
  if TestModeNeeded and SecureBootOn then
  begin
    SuppressibleMsgBox(
      'MagicMouseWin can''t be installed on this PC yet.' + #13#10#13#10 +
      'This preview''s driver is not signed by Microsoft, so Windows only loads it in Test Mode. ' +
      'Test Mode can''t be turned on while Secure Boot is on, and Secure Boot is on here.' + #13#10#13#10 +
      'You can turn off Secure Boot in your PC''s UEFI/BIOS settings and run Setup again, ' +
      'or wait for a Microsoft-signed release, which won''t need any of this.' + #13#10#13#10 +
      'Nothing has been changed on your PC.',
      mbCriticalError, MB_OK, IDOK);
    Result := False;
  end;
end;

procedure InitializeWizard;
var
  Text: String;
begin
  if not TestModeNeeded then
    Exit;
  Text :=
    'Windows only loads drivers that aren''t signed by Microsoft when it runs in Test Mode. To install, Setup will:' + #13#10#13#10 +
    '  - turn on Test Mode: a "Test Mode" note appears in the corner of the desktop,' + #13#10 +
    '  - pause BitLocker for one restart if it''s on, so Windows doesn''t ask for the recovery key,' + #13#10 +
    '  - finish installing the driver automatically after you restart.' + #13#10#13#10 +
    'In Test Mode Windows also accepts other test-signed drivers, which makes your PC somewhat less protected. ' +
    'When you uninstall MagicMouseWin, Setup offers to turn Test Mode off again.';
  if MemoryIntegrityOn then
    Text := Text + #13#10#13#10 +
      'Memory integrity is on (Windows Security > Device security > Core isolation). ' +
      'If the mouse stops working after the restart, turn Memory integrity off and restart again.';
  ConsentPage := CreateInputOptionPage(wpWelcome, 'Windows Test Mode',
    'This preview''s driver is not signed by Microsoft yet', Text, False, False);
  ConsentPage.Add('I understand. Turn on Test Mode and finish after a restart.');
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if TestModeNeeded and (CurPageID = ConsentPage.ID) and not ConsentPage.Values[0] then
  begin
    MsgBox('Without Test Mode Windows won''t load the driver. Tick the box to continue, or click Cancel.',
      mbInformation, MB_OK);
    Result := False;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  R: Integer;
begin
  { An older version may be running; its open handle would keep the old driver loaded. }
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/f /im MagicMouseWin.exe', '', SW_HIDE, ewWaitUntilTerminated, R);
  Result := '';
end;

function RunPs(const Script: String): Integer;
var
  R: Integer;
begin
  if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
              '-NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{app}\driver\') + Script + '"',
              '', SW_HIDE, ewWaitUntilTerminated, R) then
    R := -1;
  Result := R;
end;

function ResultText: String;
var
  S: AnsiString;
begin
  if LoadStringFromFile(ExpandConstant('{commonappdata}\MagicMouseWin\install-result.txt'), S) then
    Result := UTF8Decode(S)
  else
    Result := '(no details)';
  { Drop a UTF-8 byte order mark. }
  if (Length(Result) > 0) and (Ord(Result[1]) = $FEFF) then
    Delete(Result, 1, 1);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  R: Integer;
  LogPath: String;
begin
  if CurStep <> ssPostInstall then
    Exit;
  LogPath := ExpandConstant('{commonappdata}\MagicMouseWin\install.log');
  if TestModeNeeded then
  begin
    WizardForm.StatusLabel.Caption := 'Turning on Test Mode...';
    R := RunPs('enable-testmode.ps1');
    if R = 0 then
    begin
      RegWriteDWordValue(HKLM64, MarkerKey, 'TestModeEnabledBySetup', 1);
      RestartNeeded := True;
    end
    else
      SuppressibleMsgBox('Setup couldn''t turn on Test Mode, so the driver won''t load.' + #13#10#13#10 + ResultText,
        mbError, MB_OK, IDOK);
  end
  else
  begin
    WizardForm.StatusLabel.Caption := 'Installing the driver...';
    R := RunPs('setup-driver.ps1');
    DriverOk := R = 0;
    if R = 2 then
      SuppressibleMsgBox('The driver was installed, but Windows reported a problem:' + #13#10#13#10 + ResultText + #13#10#13#10 + 'Full log: ' + LogPath, mbError, MB_OK, IDOK)
    else if R <> 0 then
      SuppressibleMsgBox('The driver couldn''t be installed:' + #13#10#13#10 + ResultText + #13#10#13#10 + 'Full log: ' + LogPath, mbError, MB_OK, IDOK);
  end;
end;

{ The finish button says what it does: "Restart now" or "Finish". }
procedure UpdateFinishButton(Sender: TObject);
begin
  if WizardForm.YesRadio.Checked then
    WizardForm.NextButton.Caption := 'Restart now'
  else
    WizardForm.NextButton.Caption := SetupMessage(msgButtonFinish);
end;

procedure OpenKoFi(Sender: TObject);
var
  ErrorCode: Integer;
begin
  if not ShellExecAsOriginalUser('open', KoFiUrl, '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode) then
    MsgBox('Could not open your browser. You can visit ' + KoFiUrl + ' manually.', mbInformation, MB_OK);
end;

procedure CurPageChanged(CurPageID: Integer);
var
  SupportButton: TNewButton;
begin
  if CurPageID <> wpFinished then
    Exit;

  { Use the empty left side of the footer so restart options remain unobstructed. }
  if (DriverOk or RestartNeeded) and not WizardSilent then
  begin
    SupportButton := TNewButton.Create(WizardForm);
    SupportButton.Parent := WizardForm;
    SupportButton.Caption := 'Support on Ko-fi...';
    SupportButton.SetBounds(ScaleX(12), WizardForm.NextButton.Top, ScaleX(125), WizardForm.NextButton.Height);
    SupportButton.Anchors := [akLeft, akBottom];
    SupportButton.OnClick := @OpenKoFi;
  end;

  if not RestartNeeded then
    Exit;
  WizardForm.FinishedHeadingLabel.Caption := 'Restart to finish installing MagicMouseWin';
  WizardForm.FinishedLabel.Caption :=
    'MagicMouseWin is installed, but the driver can only start after Windows restarts in Test Mode. ' +
    'Until then the Magic Mouse works as a normal mouse, without scrolling or gestures.' + #13#10#13#10 +
    'After the restart, "Test Mode" shows in the corner of the desktop, the driver finishes installing ' +
    'and MagicMouseWin starts in the tray.' + #13#10#13#10 +
    'Save your work in other programs before restarting.';
  WizardForm.FinishedLabel.AdjustHeight;
  WizardForm.YesRadio.Top := WizardForm.FinishedLabel.Top + WizardForm.FinishedLabel.Height + ScaleY(12);
  WizardForm.NoRadio.Top := WizardForm.YesRadio.Top + WizardForm.YesRadio.Height + ScaleY(4);
  WizardForm.YesRadio.Caption := 'Restart now (recommended)';
  WizardForm.NoRadio.Caption := 'I''ll restart later';
  WizardForm.YesRadio.Font.Style := [fsBold];
  WizardForm.YesRadio.OnClick := @UpdateFinishButton;
  WizardForm.NoRadio.OnClick := @UpdateFinishButton;
  UpdateFinishButton(nil);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  V: Cardinal;
  R: Integer;
begin
  if CurUninstallStep = usUninstall then
  begin
    { The app manages its own autostart entry, so it may exist even without the Setup task. }
    RegDeleteValue(HKCU, RunKey, 'MagicMouseWin');
    RegDeleteValue(HKCU, RunOnceKey, 'MagicMouseWin');
  end;
  if CurUninstallStep = usPostUninstall then
  begin
    if RegQueryDWordValue(HKLM64, MarkerKey, 'TestModeEnabledBySetup', V) and (V = 1) then
    begin
      if SuppressibleMsgBox('Setup turned on Windows Test Mode for the MagicMouseWin driver. Turn it off again?' + #13#10#13#10 +
           'This takes effect after the next restart. Choose No if another driver you use needs Test Mode.',
           mbConfirmation, MB_YESNO, IDYES) = IDYES then
      begin
        Exec(ExpandConstant('{sys}\manage-bde.exe'), '-protectors -disable ' + ExpandConstant('{sd}') + ' -RebootCount 1',
          '', SW_HIDE, ewWaitUntilTerminated, R);
        if not Exec(ExpandConstant('{sys}\bcdedit.exe'), '/set testsigning off', '', SW_HIDE, ewWaitUntilTerminated, R) or (R <> 0) then
          MsgBox('Couldn''t turn off Test Mode. Run "bcdedit /set testsigning off" as administrator.', mbError, MB_OK);
      end;
    end;
    RegDeleteKeyIncludingSubkeys(HKLM64, MarkerKey);
  end;
end;
