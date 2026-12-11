# Сторонние программы в TuneKit

## ZenTimings — встроен в TuneKit.exe

- Автор: Ivan Rusanov ([irusanov/ZenTimings](https://github.com/irusanov/ZenTimings))
- Лицензия: GNU General Public License v3.0. Полный текст лежит рядом с программой: `%LOCALAPPDATA%\TuneKit\tools\ZenTimings\LICENSE`. Там же лицензии компонентов: InpOut (`InpOut.LICENSE.txt`) и PawnIO (`PawnIO.LICENSE.txt`).
- Исходный код: <https://github.com/irusanov/ZenTimings>. Встроенная версия записана в `%LOCALAPPDATA%\TuneKit\tools\ZenTimings\.tunekit-bundled`, а её исходники — на странице выпуска с тем же тегом: `https://github.com/irusanov/ZenTimings/releases/tag/<версия>`.
- TuneKit не изменяет ZenTimings. В exe лежит официальный архив выпуска, контрольная сумма SHA256 проверяется при сборке.

## TestMem5 — скачивается при первом запуске

- Автор модификации: CoolCmd ([CoolCmd/TestMem5](https://github.com/CoolCmd/TestMem5)), оригинал — Serj.
- Лицензии на распространение у программы нет, поэтому TuneKit не встраивает её. TuneKit сам скачивает её в фоне с официальной страницы при первом запуске.
- Конфиг «Extreme @ anta777» входит в официальный архив TestMem5. Если его нет, TuneKit кладёт свою копию.

## HWiNFO — устанавливается кнопкой

- Автор: Martin Malik, REALiX s.r.o. ([hwinfo.com](https://www.hwinfo.com/)), лицензия проприетарная. Встраивать программу нельзя.
- Кнопка «Установить HWiNFO» на вкладке «Датчики» ставит официальный пакет `REALiX.HWiNFO` через winget. Сам TuneKit ничего не ставит без нажатия. Если HWiNFO уже установлен, повторная установка не запускается.
