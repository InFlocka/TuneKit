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
AppPublisherURL=https://github.com/unp1uggedd/TuneKit
AppSupportURL=https://github.com/unp1uggedd/TuneKit/issues
AppUpdatesURL=https://github.com/unp1uggedd/TuneKit/releases
VersionInfoVersion={#AppVer4}
VersionInfoProductName=TuneKit
VersionInfoDescription=TuneKit Setup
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
; язык установщика — по языку Windows; если такого нет среди перечисленных — английский (первый в списке)
LanguageDetectionMethod=uilanguage

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "uk"; MessagesFile: "compiler:Languages\Ukrainian.isl"
Name: "pl"; MessagesFile: "compiler:Languages\Polish.isl"
Name: "de"; MessagesFile: "compiler:Languages\German.isl"

[CustomMessages]
en.AppComment=PC analysis, tests and tuning for gaming
ru.AppComment=Анализ, тесты и настройка ПК для игр
uk.AppComment=Аналіз, тести й налаштування ПК для ігор
pl.AppComment=Analiza, testy i konfiguracja PC do gier
de.AppComment=Analyse, Tests und Tuning des PCs für Spiele
en.InstallingPawnIO=Installing the PawnIO sensor driver…
ru.InstallingPawnIO=Устанавливаю драйвер датчиков PawnIO…
uk.InstallingPawnIO=Встановлюю драйвер датчиків PawnIO…
pl.InstallingPawnIO=Instaluję sterownik czujników PawnIO…
de.InstallingPawnIO=PawnIO-Sensortreiber wird installiert…
en.NeedNet48=TuneKit needs Microsoft .NET Framework 4.8, which is not installed on this computer (it is usually built into Windows 10 version 1903 and newer and into Windows 11).%n%nOpen the official Microsoft download page? After installing .NET, run the TuneKit installer again.
ru.NeedNet48=Для TuneKit нужен Microsoft .NET Framework 4.8 — его нет на этом компьютере (обычно он уже есть в Windows 10 версии 1903 и новее и в Windows 11).%n%nОткрыть официальную страницу загрузки Microsoft? После установки .NET запустите установщик TuneKit снова.
uk.NeedNet48=Для TuneKit потрібен Microsoft .NET Framework 4.8 — його немає на цьому комп'ютері (зазвичай він уже є в Windows 10 версії 1903 і новіших та в Windows 11).%n%nВідкрити офіційну сторінку завантаження Microsoft? Після встановлення .NET запустіть інсталятор TuneKit знову.
pl.NeedNet48=TuneKit wymaga Microsoft .NET Framework 4.8, którego nie ma na tym komputerze (zwykle jest wbudowany w Windows 10 w wersji 1903 i nowszych oraz w Windows 11).%n%nOtworzyć oficjalną stronę pobierania Microsoft? Po zainstalowaniu .NET uruchom instalator TuneKit ponownie.
de.NeedNet48=TuneKit benötigt Microsoft .NET Framework 4.8, das auf diesem Computer fehlt (normalerweise ist es in Windows 10 ab Version 1903 und in Windows 11 enthalten).%n%nOffizielle Microsoft-Downloadseite öffnen? Starten Sie nach der Installation von .NET das TuneKit-Setup erneut.
en.RevertAsk=Return all Windows settings that TuneKit changed to how they were before TuneKit?%n%nRecommended if you are removing TuneKit for good. Disk cleanup and removed apps cannot be restored.
ru.RevertAsk=Вернуть все настройки Windows, которые менял TuneKit, как было до него?%n%nСоветуем, если удаляете TuneKit насовсем. Очистку диска и удалённые приложения вернуть нельзя.
uk.RevertAsk=Повернути всі налаштування Windows, які змінював TuneKit, як було до нього?%n%nРадимо, якщо видаляєте TuneKit назовсім. Очищення диска та видалені програми повернути не можна.
pl.RevertAsk=Przywrócić wszystkie ustawienia Windows zmienione przez TuneKit do stanu sprzed niego?%n%nZalecane, jeśli usuwasz TuneKit na stałe. Czyszczenia dysku i usuniętych aplikacji nie da się cofnąć.
de.RevertAsk=Alle von TuneKit geänderten Windows-Einstellungen auf den Stand vor TuneKit zurücksetzen?%n%nEmpfohlen, wenn Sie TuneKit endgültig entfernen. Datenträgerbereinigung und entfernte Apps lassen sich nicht wiederherstellen.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#Dist}\TuneKit.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Cache}\PawnIO_setup.exe"; DestDir: "{tmp}"; Flags: deleteafterinstall; Check: NeedPawnIO

[Icons]
Name: "{autoprograms}\TuneKit"; Filename: "{app}\TuneKit.exe"; Comment: "{cm:AppComment}"
Name: "{autodesktop}\TuneKit"; Filename: "{app}\TuneKit.exe"; Tasks: desktopicon

[Run]
Filename: "{tmp}\PawnIO_setup.exe"; Parameters: "-install -silent"; StatusMsg: "{cm:InstallingPawnIO}"; Flags: waituntilterminated; Check: NeedPawnIO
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
      if MsgBox(CustomMessage('NeedNet48'), mbConfirmation, MB_YESNO) = IDYES then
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

// Удаление: если есть резервные копии TuneKit — предложить вернуть все изменения (TuneKit.exe --revert-all)
function InitializeUninstall: Boolean;
var
  rec: TFindRec;
  code: Integer;
begin
  Result := True;
  if UninstallSilent then exit;
  if not FindFirst(ExpandConstant('{userdocs}\TuneKit\backup-*.json'), rec) then exit;
  FindClose(rec);
  if MsgBox(CustomMessage('RevertAsk'), mbConfirmation, MB_YESNO) = IDYES then
    Exec(ExpandConstant('{app}\TuneKit.exe'), '--revert-all', '', SW_HIDE, ewWaitUntilTerminated, code);
end;
