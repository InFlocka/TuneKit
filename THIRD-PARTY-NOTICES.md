# Сторонние программы в TuneKit

## PresentMon — встроен в TuneKit.exe

- Автор: Intel Corporation ([GameTechDev/PresentMon](https://github.com/GameTechDev/PresentMon))
- Лицензия: MIT. Полный текст с уведомлением об авторских правах лежит рядом с программой: `%LOCALAPPDATA%\TuneKit\tools\PresentMon\LICENSE.txt`.
- Нужен для записи кадров игры (FPS, время кадра, задержки). TuneKit не изменяет PresentMon: в exe лежит официальный файл выпуска, SHA256 сверяется при сборке.

## ZenTimings — встроен в TuneKit.exe

- Автор: Ivan Rusanov ([irusanov/ZenTimings](https://github.com/irusanov/ZenTimings))
- Лицензия: GNU General Public License v3.0. Полный текст лежит рядом с программой: `%LOCALAPPDATA%\TuneKit\tools\ZenTimings\LICENSE`. Там же лицензии компонентов: InpOut (`InpOut.LICENSE.txt`) и PawnIO (`PawnIO.LICENSE.txt`).
- Исходный код: <https://github.com/irusanov/ZenTimings>. Встроенная версия записана в `%LOCALAPPDATA%\TuneKit\tools\ZenTimings\.tunekit-bundled`, а её исходники — на странице выпуска с тем же тегом: `https://github.com/irusanov/ZenTimings/releases/tag/<версия>`.
- TuneKit не изменяет ZenTimings. В exe лежит официальный архив выпуска, контрольная сумма SHA256 проверяется при сборке.

## TestMem5 — скачивается при первом запуске

- Автор модификации: CoolCmd ([CoolCmd/TestMem5](https://github.com/CoolCmd/TestMem5)), оригинал — Serj.
- Лицензии на распространение у программы нет, поэтому TuneKit не встраивает её. TuneKit сам скачивает её в фоне с официальной страницы при первом запуске.
- Конфиг «Extreme @ anta777» входит в официальный архив TestMem5. Если его нет, TuneKit кладёт свою копию.

## LibreHardwareMonitorLib — встроена в TuneKit.exe (датчики)

- Проект [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor), лицензия Mozilla Public License 2.0.
- Встроена библиотека из официального выпуска v0.9.6 без изменений (SHA256 архива сверяется при сборке): `LibreHardwareMonitorLib.dll` и её зависимости — HidSharp (Apache-2.0), BlackSharp.Core, DiskInfoToolkit, RAMSPDToolkit-NDD (MPL-2.0, [Blacktempel](https://github.com/Blacktempel)), System.Buffers, System.Memory, System.Numerics.Vectors, System.Runtime.CompilerServices.Unsafe (MIT, Microsoft).
- Исходный код: <https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/tree/v0.9.6>. Распаковывается в `%LOCALAPPDATA%\TuneKit\lib`.

## PawnIO — драйвер датчиков, ставит установщик

- Автор: namazso ([namazso/PawnIO](https://github.com/namazso/PawnIO)), лицензия GNU GPL v2. Подписанный драйвер, через него LibreHardwareMonitor читает датчики процессора.
- Установщик TuneKit запускает официальный `PawnIO_setup.exe` без изменений (SHA256 сверяется при сборке с GitHub), только если драйвера ещё нет. Исходники: <https://github.com/namazso/PawnIO>, установщик: <https://github.com/namazso/PawnIO.Setup>.
- При удалении TuneKit драйвер остаётся (им могут пользоваться другие программы). Удалить его можно в «Установленных приложениях» → PawnIO.

