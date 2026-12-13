TuneKit — PC analysis, tests and tuning for gaming
==================================================

TuneKit is still in development and will keep being updated: new features and fixes arrive through
the built-in auto-update. Bug reports and ideas: https://github.com/unp1uggedd/TuneKit/issues

Interface languages: English (default), Русский, Українська, Polski, Deutsch. Switch the language in the
top-right corner of the window or on the Settings page; TuneKit restarts in the chosen language.

Installation: download TuneKit-Setup.exe (https://github.com/unp1uggedd/TuneKit/releases/latest) and run it.
TuneKit installs into Program Files and appears in the Start menu (and, optionally, on the desktop) and in
“Installed apps” — uninstall it from there. Requires Windows 10 (1903 or newer) or 11, 64-bit;
TuneKit runs on .NET Framework 4.8, which is built into Windows — nothing else to install.
Updates: on start TuneKit checks GitHub, downloads the new version, verifies its checksum and installs it
silently when you close the program (or right away with the “Restart and update” button at the top).
No manual reinstall needed. To turn it off: Settings page → auto-update checkbox.
Without installing: TuneKit.exe from the same page is a single file; the first update installs TuneKit normally.
The sensor libraries are embedded in TuneKit.exe; ZenTimings, PresentMon and TestMem5 are kept in
%LOCALAPPDATA%\TuneKit\tools.
Reports, backups and benchmarks are saved in “Documents\TuneKit” — updates do not touch them.

What is already inside
• Built-in sensors: CPU temperature, power and voltage, TDC/EDC currents and PBO limits (Ryzen),
  temperature/power/clock of AMD and Intel graphics cards (NVIDIA — directly from the driver). The source is
  the LibreHardwareMonitor library; it needs the PawnIO driver, which the TuneKit setup installs (if the driver
  is missing — the “Install sensor driver” button). No third-party sensor programs are needed.
• PresentMon (Intel, MIT) is embedded — it records game frames for the game session analysis.
• ZenTimings is embedded in TuneKit.exe. TestMem5 is downloaded automatically in the background on first
  start from the author’s official GitHub page. If there was no internet — the “Download …” button on the
  “3. Memory” tab (or the download page and the folder to unpack into will open).
  Until TestMem5 is there — use the quick memory test on tab 2.
• The “Extreme @ anta777” config is built into TuneKit: if TestMem5 is present but the config is not,
  TuneKit puts it into TestMem5\bin.
• Anything that cannot be measured on a particular PC is shown as “—”, never made up.

Tabs
Sensors — opens first: processor load and clock, graphics card (load, temperature, clocks, power,
   video memory, fan), memory, network, disks; 2-minute charts; load of every CPU thread (physical
   core number, P/E on hybrid Intel) and which thread has pinned interrupts (GPU/USB/NET).
   NVIDIA graphics cards — directly from the driver; AMD and Intel — load and video memory from Windows
   (as in Task Manager), temperature and power — built-in sensors.
   CPU temperature, power and voltage, and on Ryzen the PBO limits (PPT/TDC/EDC in % of the limit, where the
   processor reports them) come from TuneKit’s built-in sensors (administrator rights and the PawnIO driver
   are needed).
   “Record game session” — TuneKit records the sensors once per second and the game frames via PresentMon
   (FPS, 1% low, 0.1% low, frame time, stutters, display and input latency). Choose on which cores to keep
   the game while recording; make several recordings with different options in the same place in the game,
   and TuneKit shows a comparison table. After “Stop” the CSV is saved (Documents\TuneKit\session-*.csv)
   and the analysis appears on tab 2.
Settings — interface language, version, auto-update, state of the built-in sensors and a list of
   everything they see.
1. Analysis — processor, board and BIOS, memory (is XMP/EXPO working), graphics card
   (Resizable BAR), disks (health, wear, space), Windows settings, interrupts,
   WHEA errors and unexpected restarts in the last 7 days. On the right — what to fix.
2. Tests
   • “All-core test” — load on all threads with checking of the calculation results:
     checks the PBO limits and overall stability.
   • “Per-core test” — one core at a time under load (it boosts to the maximum):
     this is how an unstable Curve Optimizer is caught. Shows which core made an error.
   • “Memory test” — a quick RAM check with patterns. A full check — TestMem5.
   • “Open saved session” — a CSV recorded while gaming: hitting the PPT/TDC/EDC limits,
     temperatures, GPU load, video memory, FPS and the conclusion where the bottleneck is.
   After every test new WHEA errors are checked.
3. Memory — ZenTimings and TestMem5 inside TuneKit (the programs are kept in the tools folder).
   ZenTimings works only with AMD Ryzen and needs administrator rights; TestMem5 works on any
   processor. The tips cover DDR4 and DDR5; the tRFC numbers are guidelines — only a test shows
   the limit of particular modules.
   • “Read timings” — TuneKit opens ZenTimings, reads all timings, clocks and voltages and closes
     it. Every reading is saved; changes since the last time are highlighted (hover — “was”).
     Below — what can be improved (tRFC, FCLK, voltages).
   • TestMem5 — choose the config (Extreme @ anta777 by default), start and stop, live progress:
     elapsed/remaining, cycle, test, errors; a warning if the test cannot start.
     The result is saved to the history together with the timings.
4. Windows Settings — power plan, HAGS, Game Mode, Xbox background recording,
   MSI mode for the graphics card, pinning graphics card/USB/network interrupts to cores.
   Only what is checked is changed. Before applying — a restore point and a backup of the values.
   The “Roll back” button returns everything as it was.
5. Optimization — as checkboxes and with rollback:
   • Windows corruption check: SFC /scannow and DISM (repair if corrupted);
   • telemetry, ads and tips, Bing/Copilot/Recall, activity history;
   • telemetry services — off, rarely needed ones — “manual”; Windows/NVIDIA telemetry background tasks;
   • startup: the list of programs that start with Windows — turn off the ones you do not need;
   • fast startup and hibernation, NTFS last access, Nagle’s algorithm, network throttling, mouse acceleration;
   • cleanup: temporary files, update cache, dumps and logs, driver leftovers, WinSxS,
     optionally — the Recycle Bin and browser caches;
   • removal of built-in ad/trial apps.
   Items that are already done are marked “✔ already done”. The check and cleanup run in the background,
   the log is in the window and in “Documents\TuneKit\optimize-*.log”.
   The checkboxes you set or clear are remembered (Documents\TuneKit\choices.json) and are not reset
   on the next start; “Select recommended” brings back the defaults.
   Only cleanup and app removal cannot be undone with the button (reinstall apps from the Microsoft Store).
6. BIOS — a step-by-step guide for your board (MSI/ASUS/Gigabyte/ASRock) and processor:
   XMP/EXPO, Resizable BAR, PBO limits, Curve Optimizer (Ryzen) or Intel limits, memory timings,
   the order of steps and the tests after each step. On laptops it warns that most of these
   options are not in the BIOS.
7. Benchmarks — “before / after” for every step. Click “Run benchmark” before any changes
   (“Initial state”), then after each step (Windows optimization, interrupt cores,
   PBO/Curve Optimizer, XMP, memory timings and voltage) — in any order.
   A benchmark takes ~1.5 min, each test 3 times: Windows background (CPU load, RAM, processes), system
   responsiveness (thread wake-up), memory latency and speed, processor in 1 and in all threads, CPU clock
   under load. For each metric — a chart by stage and the difference from the first benchmark;
   a difference smaller than the margin of error is marked “≈” (that is noise, not a gain).
   TuneKit remembers what changed between benchmarks: power plan, HAGS, Game Mode,
   Xbox recording, memory integrity, interrupt cores, memory clock and timings, VDIMM, BIOS,
   graphics driver, number of applied optimization items.
   Windows cannot see PBO/Curve Optimizer — write them in the “Note” field.
   FPS: after a benchmark record a game session (“Sensors” → “Record game session”),
   the same scene every time — the FPS is added to the latest benchmark.
   Before a benchmark close games and the browser: if something loads the processor, TuneKit warns
   and marks the stage as less accurate. Benchmarks are stored in “Documents\TuneKit\measures.json”
   and are included in the HTML report.

What the program does NOT do
• It does not change BIOS settings — it only explains what to set and where.
• It does not turn off Windows protection (memory integrity) — it only reports it.
• The built-in tests are a quick check. For final stability use
  CoreCycler overnight (Curve Optimizer) and TestMem5 “Extreme @ anta777” (memory).

Workflow
1) Analysis → 2) fix the red items → 3) BIOS step by step, a test after each step →
after each memory step — “Read timings” and TestMem5 on tab 3 →
4) Windows settings and optimization → restart → “Scan” again →
5) “Sensors” → “Record game session” → analysis on tab 2 → “Save report (HTML)”.
On tab 7 make a benchmark before the first step and after each one — you will see what gave a gain.
