<p align="center">
  <img src="docs/media/banner.svg" alt="TuneKit — measure, tune and prove it: smoother frames on Windows 10/11" width="100%">
</p>

<p align="center">
  <a href="../../releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/unp1uggedd/TuneKit?style=flat-square&color=2DD4BF&labelColor=0B0F14"></a>
  <a href="../../releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/unp1uggedd/TuneKit/total?style=flat-square&color=38BDF8&labelColor=0B0F14"></a>
  <img alt="Windows 10/11" src="https://img.shields.io/badge/Windows-10%20%7C%2011-2DD4BF?style=flat-square&labelColor=0B0F14">
  <img alt="Languages" src="https://img.shields.io/badge/lang-EN%20%C2%B7%20RU%20%C2%B7%20UK%20%C2%B7%20PL%20%C2%B7%20DE-38BDF8?style=flat-square&labelColor=0B0F14">
</p>

<p align="center">
  <b><a href="../../releases/latest">Download</a></b> ·
  <a href="#features">Features</a> ·
  <a href="#install-and-updates">Install</a> ·
  <a href="#build-from-source">Build</a> ·
  <a href="../../issues">Report a bug</a>
</p>

# TuneKit — free PC optimizer, stability tester and BIOS guide for gaming

**TuneKit** is a free, open-source Windows 10/11 app that helps you get more FPS, smoother frame times and lower input latency in games. It analyzes your PC, shows live sensors, tests CPU and RAM stability (PBO, Curve Optimizer, memory overclocking), tunes Windows for gaming, gives a step-by-step BIOS guide for your motherboard, and measures every change before and after — all in one window.

> **Status: in active development.** TuneKit is still being developed and will keep getting updates: new features and fixes arrive automatically through the built-in updater. Bug reports and ideas are welcome in [Issues](../../issues).

**[⬇ Download TuneKit-Setup.exe](../../releases/latest)** — installer for Windows 10/11 (64-bit). After that TuneKit updates itself.

**Languages:** English (default), Русский, Українська, Polski, Deutsch — switch in the top-right corner of the window or in Settings.

## See it in action

<p align="center">
  <img src="docs/media/demo.gif" alt="TuneKit: live sensors and smooth page transitions" width="100%">
</p>

| Live sensors | Windows settings |
| --- | --- |
| <img src="docs/media/sensors.png" alt="Sensors tab: gauges, charts and per-thread load"> | <img src="docs/media/windows-settings.png" alt="Windows Settings tab: gaming settings and interrupt cores"> |
| **Optimization** | **BIOS guide** |
| <img src="docs/media/optimization.png" alt="Optimization tab: checklist with rollback"> | <img src="docs/media/bios.png" alt="BIOS tab: step-by-step guide for your board"> |

## Features

| Tab | What it does |
| --- | --- |
| Sensors | CPU and GPU load, clocks, temperatures, power and voltage (Ryzen PBO limits PPT/TDC/EDC), VRAM, RAM, network and disks; per-thread load with pinned interrupts. Sensors are built in — no third-party monitoring apps needed. **Record game session**: sensors plus game frames via PresentMon — average FPS, 1% low, 0.1% low, frame time, stutters, display latency, input latency — and the bottleneck (CPU, GPU, power limit or FPS cap). Keep the game on different CPU cores while recording (all except core 0, one thread per core without SMT, P-cores only, a single CCD / L3 group) and compare which works best |
| 1. Analysis | Processor, motherboard and BIOS, memory (is XMP/EXPO on), graphics card (Resizable BAR), disks (health, wear, free space), Windows settings, interrupts, WHEA errors and unexpected shutdowns — with clear advice on what to fix. Also checks the Windows traces that GTA 5 RP server cheat checks look at (Prefetch, recent files, program-run tracking, error reports, logs) and restores them with one click |
| 2. Tests | All-core and per-core CPU stress tests with result checking (catch an unstable PBO / Curve Optimizer and see which core fails), quick RAM test, analysis of recorded game sessions. **Network test**: ping, jitter and packet loss to the router, the provider and the internet at once — shows whether lag is at home (Wi-Fi), at the provider or further. **Windows repair**: flush DNS, network reset, restart audio, clear shader cache |
| 3. Memory | Reads RAM timings with ZenTimings (AMD Ryzen), runs TestMem5 with the Extreme @ anta777 config inside TuneKit, keeps a history of tests with the timings they passed on, and gives DDR4/DDR5 timing tips (tRFC, FCLK, voltages) |
| 4. Windows Settings | Power plan, hardware-accelerated GPU scheduling (HAGS), Game Mode, Xbox Game Bar background recording, MSI mode, CPU cores for GPU / USB / network interrupts (picks the fastest cores using the per-core test) |
| 5. Optimization | Telemetry, ads and Copilot, services, background tasks, startup apps, network and system tweaks, bloatware removal, disk cleanup, Windows repair (SFC/DISM) — as checkboxes, with a restore point and one-click rollback. Items that could look like hiding traces on a GTA 5 RP cheat check are marked with a warning and are not selected by default. **Roll back everything** returns all TuneKit changes |
| 6. BIOS | Step-by-step guide for your board (MSI / ASUS / Gigabyte / ASRock) and CPU: XMP/EXPO, Resizable BAR, PBO limits, Curve Optimizer or Intel power limits, memory timings |
| 7. Benchmarks | The same ~1.5-minute benchmark before and after each step: what changed and how much it gained; differences within the margin of error are marked “≈” |
| Settings | Language, version and auto-update, state of the built-in sensors |

TuneKit is honest about what it can see: anything it cannot measure on a given PC is shown as “—”, never made up. It does not change BIOS settings (it explains what to set and where) and does not turn off Windows security features.

## Install and updates

1. Download `TuneKit-Setup.exe` from [Releases](../../releases/latest) and run it.
2. Windows SmartScreen may say “Windows protected your PC” because the app has no paid code-signing certificate. Click “More info” → “Run anyway”. Every release also has `.sha256` files to verify the download.
3. TuneKit installs into Program Files and appears in the Start menu and in “Installed apps” (uninstall from there). It asks for administrator rights at start: it reads hardware sensors and changes Windows settings.

**Updates are automatic.** On start TuneKit checks this repository, downloads the new version, verifies its SHA256 and installs it silently when you close the app (or right away with the “Restart and update” button). Settings, reports and benchmarks are kept. Auto-update can be turned off in Settings.

Portable: you can also run `TuneKit.exe` from the same page without installing; the first update will install TuneKit normally.

Requirements: Windows 10 (1903 or newer) or Windows 11, 64-bit. TuneKit runs on .NET Framework 4.8, which is built into these Windows versions.

Everything needed is built in or installed automatically:
- **Sensors** — the [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) library is embedded; the signed [PawnIO](https://github.com/namazso/PawnIO) driver is installed by the setup.
- **Frame capture** — [PresentMon](https://github.com/GameTechDev/PresentMon) (Intel, MIT license) is embedded.
- [ZenTimings](https://github.com/irusanov/ZenTimings) (RAM timings, AMD Ryzen only) is embedded.
- [TestMem5](https://github.com/CoolCmd/TestMem5) is downloaded in the background on first start from the author’s official page (internet needed once).

Licenses and sources of third-party components: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Where files are stored

| Path | Contents |
| --- | --- |
| `Documents\TuneKit` | reports, backups for rollback, benchmarks, game session recordings |
| `Program Files\TuneKit` | TuneKit.exe (installed by the setup) |
| `%LOCALAPPDATA%\TuneKit\update` | downloaded update before it is installed |
| `%LOCALAPPDATA%\TuneKit\tools` | ZenTimings, PresentMon (unpacked from the exe) and TestMem5 |

## Build from source

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

Output: `dist\TuneKit.exe` and `dist\TuneKit-Setup.exe`. TuneKit is written in C# (WPF, .NET Framework 4.8); the sources are in the `app` folder. You need the [.NET SDK](https://dotnet.microsoft.com/download) (`winget install Microsoft.DotNet.SDK.8`) and, for the installer, [Inno Setup 6](https://jrsoftware.org/isinfo.php) (`winget install JRSoftware.InnoSetup`). The script downloads the sensor library, the PawnIO driver, ZenTimings and PresentMon (verifying SHA256) and runs the self-test `TuneKit.exe --selftest` after the build.

Translations are in `app/Resources/lang/*.json` (the Russian text in the code is the key). The self-test checks that every text is translated into every language.

Releasing a new version: change `Version` in `app\App.cs`, then `git tag vX.Y.Z` and `git push --tags`. GitHub Actions builds the exe and the installer and publishes them in Releases — every installed TuneKit then updates itself.

## Keywords

PC optimization for gaming, FPS boost, increase FPS, fix stuttering, 1% low FPS, frame time, input lag, low latency, Windows 11 gaming tweaks, Windows 10 optimizer, debloat Windows, PBO, Precision Boost Overdrive, Curve Optimizer stability test, CPU stress test, Ryzen undervolt, RAM overclocking, memory timings, DDR4, DDR5, XMP, EXPO, FCLK, tRFC, TestMem5, ZenTimings, PresentMon, interrupt affinity, MSI mode, HAGS, Resizable BAR, BIOS guide, AMD Ryzen, Intel Core, NVIDIA GeForce, AMD Radeon, GTA V, GTA 5 RP, FiveM, RAGE MP, CS2, Valorant, Fortnite, Warzone.
