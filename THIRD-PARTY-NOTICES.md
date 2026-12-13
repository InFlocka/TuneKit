# Third-party components in TuneKit

## PresentMon — embedded in TuneKit.exe

- Author: Intel Corporation ([GameTechDev/PresentMon](https://github.com/GameTechDev/PresentMon))
- License: MIT. The full text with the copyright notice is placed next to the program: `%LOCALAPPDATA%\TuneKit\tools\PresentMon\LICENSE.txt`.
- Used to record game frames (FPS, frame time, latency). TuneKit does not modify PresentMon: the exe contains the official release file, its SHA256 is verified during the build.

## ZenTimings — embedded in TuneKit.exe

- Author: Ivan Rusanov ([irusanov/ZenTimings](https://github.com/irusanov/ZenTimings))
- License: GNU General Public License v3.0. The full text is placed next to the program: `%LOCALAPPDATA%\TuneKit\tools\ZenTimings\LICENSE`, together with the licenses of its components: InpOut (`InpOut.LICENSE.txt`) and PawnIO (`PawnIO.LICENSE.txt`).
- Source code: <https://github.com/irusanov/ZenTimings>. The embedded version is written to `%LOCALAPPDATA%\TuneKit\tools\ZenTimings\.tunekit-bundled`; its sources are on the release page with the same tag: `https://github.com/irusanov/ZenTimings/releases/tag/<version>`.
- TuneKit does not modify ZenTimings. The exe contains the official release archive, its SHA256 checksum is verified during the build.

## TestMem5 — downloaded on first start

- Author of the modification: CoolCmd ([CoolCmd/TestMem5](https://github.com/CoolCmd/TestMem5)), original by Serj.
- The program has no redistribution license, so TuneKit does not embed it. TuneKit downloads it in the background from the official page on first start.
- The “Extreme @ anta777” config is part of the official TestMem5 archive. If it is missing, TuneKit adds its own copy.

## LibreHardwareMonitorLib — embedded in TuneKit.exe (sensors)

- Project [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor), Mozilla Public License 2.0.
- The library from the official v0.9.6 release is embedded unchanged (the archive SHA256 is verified during the build): `LibreHardwareMonitorLib.dll` and its dependencies — HidSharp (Apache-2.0), BlackSharp.Core, DiskInfoToolkit, RAMSPDToolkit-NDD (MPL-2.0, [Blacktempel](https://github.com/Blacktempel)), System.Buffers, System.Memory, System.Numerics.Vectors, System.Runtime.CompilerServices.Unsafe (MIT, Microsoft).
- Source code: <https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/tree/v0.9.6>. Unpacked to `%LOCALAPPDATA%\TuneKit\lib`.

## PawnIO — sensor driver, installed by the setup

- Author: namazso ([namazso/PawnIO](https://github.com/namazso/PawnIO)), GNU GPL v2. A signed driver that LibreHardwareMonitor uses to read CPU sensors.
- The TuneKit setup runs the official `PawnIO_setup.exe` unchanged (its SHA256 is verified against GitHub during the build), and only if the driver is not installed yet. Sources: <https://github.com/namazso/PawnIO>, installer: <https://github.com/namazso/PawnIO.Setup>.
- When TuneKit is uninstalled, the driver stays (other programs may use it). You can remove it in “Installed apps” → PawnIO.
