; Setup for both apps. Called by publish.ps1, which passes AppVersion, SourceDir and OutputDir.

[Setup]
AppId={{EE50475F-9467-4D3C-9CA0-C226785B4AAE}
AppName=PCBMiniFactory
AppVersion={#AppVersion}
AppPublisher=VGottselig
AppPublisherURL=https://github.com/VGottselig/PCBMiniFactory
AppSupportURL=https://github.com/VGottselig/PCBMiniFactory/issues
DefaultDirName={autopf}\PCBMiniFactory
DefaultGroupName=PCBMiniFactory
DisableProgramGroupPage=yes
LicenseFile={#SourceDir}\LICENSE
; No administrator needed; the user can choose to install for everyone.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
SetupIconFile=..\src\PCBMiniFactoryGUI\app.ico
UninstallDisplayIcon={app}\PCBMiniFactoryGUI.exe
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
CloseApplications=yes
OutputDir={#OutputDir}
OutputBaseFilename=PCBMiniFactory-{#AppVersion}-setup-win-x64

[Tasks]
Name: desktopicon; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[InstallDelete]
; Libraries of an earlier version that are no longer needed.
Type: files; Name: "{app}\*.dll"
; Former name of SVGMiniFactory.
Type: files; Name: "{app}\PCBMiniFactorySvg.*"
Type: files; Name: "{autoprograms}\PCBMiniFactory SVG.lnk"
Type: files; Name: "{autodesktop}\PCBMiniFactory SVG.lnk"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\PCBMiniFactory"; Filename: "{app}\PCBMiniFactoryGUI.exe"
Name: "{autoprograms}\SVGMiniFactory"; Filename: "{app}\SVGMiniFactory.exe"
Name: "{autodesktop}\PCBMiniFactory"; Filename: "{app}\PCBMiniFactoryGUI.exe"; Tasks: desktopicon
Name: "{autodesktop}\SVGMiniFactory"; Filename: "{app}\SVGMiniFactory.exe"; Tasks: desktopicon

; Settings in %APPDATA%\PCBMiniFactory stay when uninstalling.
