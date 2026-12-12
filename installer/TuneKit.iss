; Установщик TuneKit (Inno Setup 6). Собирает build.ps1:
;   ISCC.exe /DAppVer=1.2.0 /DAppVer4=1.2.0.0 /DDist=<папка с TuneKit.exe> /DCache=<build-cache> TuneKit.iss
; Ставит TuneKit в Program Files, ярлык в «Пуске» (и по желанию на рабочем столе), запись в «Установленных
; приложениях» и драйвер встроенных датчиков PawnIO (если его ещё нет).
; Обновление — тот же установщик с ключами /VERYSILENT /SUPPRESSMSGBOXES (его запускает сам TuneKit):
; ставит поверх в ту же папку, ничего не спрашивает. /RELAUNCH=1 — открыть TuneKit после установки.

#ifndef AppVer
  #define AppVer "0.0.0"
#endif
#ifndef AppVer4
  #define AppVer4 "0.0.0.0"
#endif
#ifndef Dist
  #define Dist "..\dist"
#endif
#ifndef Cache
  #define Cache "..\build-cache"
#endif

[Setup]
AppId={{8C4D2B0E-6F1A-4E57-9B3C-2A7D5E9F1C40}
AppName=TuneKit
AppVersion={#AppVer}
AppVerName=TuneKit {#AppVer}
AppPublisher=TuneKit
AppPublisherURL=https://github.com/InFlocka/TuneKit
AppSupportURL=https://github.com/InFlocka/TuneKit/issues
AppUpdatesURL=https://github.com/InFlocka/TuneKit/releases
VersionInfoVersion={#AppVer4}
VersionInfoProductName=TuneKit
VersionInfoDescription=Установка TuneKit
DefaultDirName={autopf}\TuneKit
DefaultGroupName=TuneKit
DisableProgramGroupPage=yes
DisableDirPage=auto
DisableReadyPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir={#Dist}
OutputBaseFilename=TuneKit-Setup
SetupIconFile=..\launcher\TuneKit.ico
UninstallDisplayIcon={app}\TuneKit.exe
UninstallDisplayName=TuneKit
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
CloseApplications=yes
RestartApplications=no
UsePreviousTasks=yes
ShowLanguageDialog=no

[Languages]
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#Dist}\TuneKit.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Cache}\PawnIO_setup.exe"; DestDir: "{tmp}"; Flags: deleteafterinstall; Check: NeedPawnIO

[Icons]
Name: "{autoprograms}\TuneKit"; Filename: "{app}\TuneKit.exe"; Comment: "Анализ, тесты и настройка ПК для игр"
Name: "{autodesktop}\TuneKit"; Filename: "{app}\TuneKit.exe"; Tasks: desktopicon

[Run]
Filename: "{tmp}\PawnIO_setup.exe"; Parameters: "-install -silent"; StatusMsg: "Устанавливаю драйвер датчиков PawnIO…"; Flags: waituntilterminated; Check: NeedPawnIO
; shellexec: TuneKit.exe требует прав администратора, а «запустить после установки» идёт от имени
; обычного пользователя — через ShellExecute Windows покажет запрос прав (иначе CreateProcess: код 740)
Filename: "{app}\TuneKit.exe"; Description: "{cm:LaunchProgram,TuneKit}"; Flags: nowait postinstall skipifsilent shellexec
Filename: "{app}\TuneKit.exe"; Flags: nowait shellexec; Check: IsRelaunch

[UninstallDelete]
; распакованные копии скриптов и библиотек (пересоздаются при запуске); настройки и замеры не удаляем
Type: filesandordirs; Name: "{localappdata}\TuneKit\app"
Type: filesandordirs; Name: "{localappdata}\TuneKit\lib"
Type: filesandordirs; Name: "{localappdata}\TuneKit\update"

[Code]
function NeedPawnIO: Boolean;
begin
  Result := not RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\PawnIO');
end;

function IsRelaunch: Boolean;
begin
  Result := ExpandConstant('{param:RELAUNCH|0}') = '1';
end;

// Тихое обновление запускается из TuneKit при его закрытии: ждём (до 3 минут), пока TuneKit.exe завершится
// TuneKit 2 — программа на .NET Framework 4.8: он встроен в Windows 10 1903+ и Windows 11.
// На более старой Windows 10 его нет — честно говорим об этом и открываем страницу загрузки.
function HasNet48: Boolean;
var
  rel: Cardinal;
begin
  Result := RegQueryDWordValue(HKLM, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', rel) and (rel >= 528040);
end;

function InitializeSetup: Boolean;
var
  i, code: Integer;
begin
  if not HasNet48 then
  begin
    if not WizardSilent then
      if MsgBox('Для TuneKit нужен Microsoft .NET Framework 4.8 — его нет на этом компьютере (обычно он уже есть в Windows 10 версии 1903 и новее и в Windows 11).' + #13#10#13#10 +
                'Открыть официальную страницу загрузки Microsoft? После установки .NET запустите установщик TuneKit снова.', mbConfirmation, MB_YESNO) = IDYES then
        ShellExec('open', 'https://dotnet.microsoft.com/download/dotnet-framework/net48', '', '', SW_SHOWNORMAL, ewNoWait, code);
    Result := False;
    exit;
  end;
  i := 0;
  while WizardSilent and CheckForMutexes('TuneKitLauncher') and (i < 360) do
  begin
    Sleep(500);
    i := i + 1;
  end;
  Result := True;
end;
