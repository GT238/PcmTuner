# To do

## 1. Correct checksums for more PCM families

**Now:** the Tune tab corrects checksums for every type PCM Hammer's validator checks except E92 and E39/E39a: P01/P59
(`src/PcmSuite.Tuning.Core/Models/ChecksumCalculator.cs`), P04/P04 early and the P05 family, P08, P10, P11, E54, BlackBox, E38 and
P12/P12b (`P04Checksum.cs`, `SimpleChecksums.cs`, `E38Checksum.cs` and `P12Checksum.cs` next to it), called from
`src/PcmSuite.Tuning/ChecksumService.cs`. For E92 and E39 it says "No automatic correction exists here".

**Goal:** correct checksums for the other families PCM Hammer's validator checks, so an edited BIN of those types can be flashed.

**How:** keep the rule the P01/P59 code follows: mirror PCM Hammer's `FileValidator` (in `extern/PcmHammer/Apps/PcmLibrary/Misc/`)
for each family, then run the validator on the result. That way fixing and flash-time checking always agree. Do not ship joukoy's
TunerPro checksum plugins: they are Windows DLLs with no source in their repository, and the Tuner is meant to run beyond Windows.

Families, roughly in order of how often people tune them (see `FileValidator.cs` around lines 250-380 for each type's layout):
- [x] P04 / P04 early (V6: Impala 3400, Grand Am, Monte Carlo, Venture). Tested on made-up images of each layout and on PCM Hammer's
  three P04 test files (`P04ChecksumTests.cs`); also tried by hand on three stock 2005 V6 BINs.
- [x] E38 (per-segment sum plus CVN table at 0x10000; fix the sum, recompute the stored CVN). Tested on made-up images and on PCM
  Hammer's E38 test file (`E38ChecksumTests.cs`), against the validator's strict verdict (every CVN good, not only the sums).
- [x] P12 / P12b. Tested on made-up images with the records of real ones and on PCM Hammer's P12 and P12b test files
  (`P12ChecksumTests.cs`): an edit under each of the eight checksums is corrected.
- [x] P10, P08, P11, P05 family (P05 and P05b with the P04 routine on 1 MiB, P05c with its own two sums), E54, BlackBox
  (`SimpleChecksums.cs`). Tested on PCM Hammer's real test file of each type (two for the P11) in `SimpleChecksumTests.cs`: unedited
  files unchanged, and single-byte edits every 0x8000 bytes across each image corrected so the validator accepts them, with only one
  checksum changed (an edit no checksum covers changes nothing). Also tried by hand on a 2005 Saab 9-7x BIN (a P10).
- [ ] E92, E39/E39a: when someone has one to tune. Sums and CVNs like the E38; the E92 also has five 32-bit sums found by a code
  signature, and a protected boot block. One real test file each from PCM Hammer, nothing to check by hand.

**Done when:** for each family, a test edits a byte in a calibration segment of a known-good BIN, corrects it, and PCM Hammer's
validator accepts the result. An unedited BIN comes out byte-identical.

## 2. Show GM CVN matches in the Tune tab

**Done for P01/P59, E38, E92 and E39.** `GmCvn.cs` (in `src/PcmSuite.Tuning.Core/Models/`) works out each segment's part number and CVN (CRC-16/ARC,
high byte first; the OS CVN covers 0-0x3FFF plus 0x20000 to the OS end) and looks the part number up in GM's list,
`src/PcmSuite.Tuner.UI/Data/gm-cvn-reference.csv` (GPLv3, from Universal Patcher; its README there carries the licence and change
notice, and `CREDITS.md` and the Credits page credit it). The Tune tab shows the verdict under the file name (*Matches GM*, *Not stock*
in orange, *No GM record*), worked out when a BIN opens, after Save As (so it describes the file Send to Flash would write) and on Check
checksums, which also lists every segment in the details. Tested in `GmCvnTests.cs`; on 20 real stock P01/P59 BINs every segment's
verdict agreed with the Python `cvn.py` it was ported from (18 files match GM, the two Holden GTO files have no record).

One difference from `cvn.py`: for some older P01 part numbers (1999-2000 calibrations, such as PCM Hammer's own P01 test file, OS
12221588) GM's list holds the CVN with its two bytes the other way round, so a stock file misses on every calibration segment by exactly
a byte swap. The Tuner counts that as a match and says so in the segment list; `cvn.py` reports those segments as modified.

Also done:
- [x] E38, E92 and E39/E39a. Their segment headers keep the part number as a big-endian 32-bit number at +5; the CVN is worked out
  from the segment's bytes over the blocks PCM Hammer's validator uses, never read from where the segment stores it (Save As recomputes
  that). PCM Hammer's E38 test file matches GM on all six segments. GM's list has no record for its E92 and E39a test files; on those
  the worked-out CVNs agree with what every segment stores.
- [x] A match proves each segment is genuine GM, not that the segments were shipped together. A whole segment swapped in from another
  genuine calibration still matches. The segment swap screen says so (`SegmentSwapGuard.GmCheckNote`), as do the segment list in
  Check checksums and the Tuner's manual.

## 3. Open items from the four-program check (25 December 2026)

Found while running the Suite on a P01 (Logger connect, Read Properties through the takeover, Logger reconnect), launching the standalone Tuner, Logger and PcmHammer, and comparing menus with the WinForms programs. Read only throughout.

**Fixed in the check:**
- [x] The standalone Logger did not connect at launch after the Suite had run once: the Suite's default ("off") was saved as the person's choice. Fixed in `feature/connect-default-fix`.

**Wiring and behaviour to look at:**
- [ ] The flasher's Cancel button stays enabled (red) after Read Properties finishes, with nothing running. Check whether upstream does the same.
- [ ] The Suite's flasher page shows "Version: 0.3.0+d305a94..." while the standalone PcmHammer shows "0.6.0+...". Find where the Suite's build takes its version from.
- [x] The Suite's and the Tuner's header shows no interface chip ("OBDX Pro on COM3"), unlike the standalone Logger. Decide whether the middle slot should show it.
- [x] (By design: tooltip points to the Flasher page.) The Tuner toolbar's Read ECU and Write Cal stay greyed in the Suite, although the Flasher is in it (`AppIdentity.CanFlash` is never set). Wire them to the Flasher page, or hide them.
- [x] There is no menu item for Read Properties (WinForms calls it Identify PCM); only the button on the Flasher page.
- [x] (By design: the two files are the upstream apps' own settings, and `DeviceChoices` keeps them in step.) The Logger and the Flasher still keep two saved device choices, kept in step by `DeviceChoices`. One saved choice would finish the shared connection.
- [ ] The Suite and the standalone PcmLogger share `%APPDATA%\PCMLogger\settings.json`, so a Logger setting changed in one shows in the other. Probably right (it is the same logger), but worth saying in the manual.

**Parity with the WinForms programs (menu level only):**
- [x] PcmHammer's flasher view-model has PCM Recovery read and write commands (Bus Monitor and User Defined Key are now in the Flasher menu) that our Flasher screen and menu do not offer. WinForms has all three.
- [ ] The WinForms Logger's other items (Clear Log, Open Log Folder, auxiliary bus, profiles, dashboard, debug, units, Record, Save Log) are all present. A feature-by-feature comparison with a real session has not been done.

**Mobile:**
- [ ] The phone was not found (`adb devices` is empty and Windows lists no phone). Turn on USB debugging and allow this computer, then run the Android Logger and Flasher on it. The Android apps are PCM Hammer's own and do not use our libraries, so our changes cannot reach them; the Hammer workflow builds them and is green.

**Carried over:**
- [ ] A build from the repository contains no PCM kernels unless `Kernels\build` is populated first (they are built with `Kernels\BuildAll.cmd`, not committed), and then Read PCM, Write PCM and PCM Recovery fail with "Failed to load kernel from file". Found in the Recovery bench test. Add a kernel-build step to the release process, and check that the release packages carry the Kernels folder. Also: `PcmSuite.Hammer.UI.csproj` has the kernel block twice.
- [x] The Park to Drive AFR equation at 0xC878 (`1024/X * Stoich/Stoich`) comes from the community 12212156 XDF as well (checked against `12212156 OS - v.8.xdf`), so it is not a user error: `Stoich` is declared but never defined, and divided by itself it cancels. The Tuner now reads it as `1024/X`.
- [ ] `DesktopBluetoothPorts` from upstream PR #225.
- [x] PcmLoggerApp in the release workflow: decided against. The Tuner's Live tab already does everything the standalone Logger does, so releases carry only the Tuner. `v0.2.13-prototype` did include PcmLogger downloads (Windows and Linux) as a one-off; the workflow change that added them was reverted. Add it back only if someone wants a logging-only download.
- [ ] PCM Hammer's operation dialogs are still its own windows. Restyle them once the code shares a repository.
- [ ] The UI write-up in `docs/ui-overview` (not committed) and the note to Antus.
- [ ] A `SuiteTest` project for the bench-test scripts.
- [ ] Two local branches not merged: `feature/chart-follows-new-value` and `feature/live-release-text`. Merge or delete.
- [ ] Remove the `PcmTuner-wt` worktree and the scratch builds when finished.

## 4. Menu and button audit (25 December 2026)

Run in the Suite on a P01 (OBDX Pro, read only) and on the phone. The Suite carries the Tuner, Logger and Flasher screens, and the standalone programs use the same screens, so the Suite is the main pass; the standalone programs were launched and their menus read (Tuner, Logger, PcmHammer) but not repeated item by item.

**Checked and working**
- Suite File, Edit, View, Configuration, Logger, Tuner, Flasher, Tools, Help, Credits and About menus open. Opened and worked: Settings, Device Connection, Flasher Screen, Read Properties (takeover, read, Logger reconnect), the Flasher's Read PCM confirmation (Cancel leaves the Logger logging), Calibration Details, Check Checksums, Review Before Saving, Table Properties, Edit Table Definition, VE Wizard, Hex View, Paste with Multiply, Compare (file dialog), Difference Report (file dialog), Help (tabs The Flasher, The Tuner, The Logger), Credits, About.
- Logger pages in the Suite with a live connection: Parameters, Live Values, Dashboard (17 gauges), Monitors, Trouble Codes, Debug, Help.
- Phone (Galaxy S25 Ultra, `adb`): the installed PCM Logger and PCMHammer Android apps (built 17 December) start and every tab opens; no crash in the log. No interface was in range, so they report "No supported interface found" and "OBDX Pro device not found". They are PCM Hammer's own apps and do not use our libraries.

- Bench test on a P01 (OS 12212156, 512 KiB Intel 28F400B, OBDX Pro on COM3, power connected, 25 December 2026), in the standalone PcmHammer built with the PCM Hammer kernels: Flasher > PCM Recovery > Read (512 KiB, all ranges verified against the PCM, 2 min 10 s); PCM Recovery > Write of that same file (all ranges identical, nothing to rewrite, flash successful); Write PCM (Calibration) of a copy with two bytes changed (one byte in a block of 0xFF filler in the calibration area, and the corrected checksum): only the calibration range differed, it was erased and rewritten, the PCM reported the new CRC, 51 s; then Write PCM (Calibration) of the original again, CRC back to the original, 51 s. Read Properties answered normally after every step. Bus Monitor captured VPW traffic and User Defined Key set and cleared. Not covered: Write Parameters, Write OS/Calibration/Boot, Write Full Flash, Change VIN, Brute Force Unlock, Halt Running Kernel, Verify (all of which act on the PCM), and any write from the Suite's own Flasher page.
- Bench test of the Android apps (upstream's own PCMHammer and PCM Logger, build 2026-12-17, Galaxy S25 Ultra) on the same P01 over Bluetooth with the OBDX Pro VT, 25 December 2026: PCM Logger connected, Live, Dash and Debug worked and Read Codes returned none; PCMHammer auto-connected, Properties returned the correct PCM data, Read took 3 min 2 s with every range verified and the file was byte-identical to the Windows read; Write of the identical file was a no-op (all ranges identical, flash successful, 24 s); Write of the two-byte-changed file erased, wrote and verified the calibration range (1 min 9 s); Write of the original put it back (2 min 12 s). Note: a Write opened about 30 seconds after a flash said "Could not detect a PCM"; after a short wait Properties and the next write worked. With the adapter plugged into the PC's USB at the same time the phone could not detect it; unplugging it from the PC fixed that.
- Menu items checked in the real Tuner on a P59 BIN and XDF (25 December 2026, scratch copies and scratch settings): Definition > Check Against BIN, Create from This BIN's Code, Find Tables from a Similar BIN, New Table, Bulk Edit, Undo Definition Change, Save Edits into XDF File, Save as My Definition, Import from CSV, Export to CSV, Compare Two XDF Files; Segments > Copy Segments from Another BIN, Undo Segment Copy, Save Segments to Files; Selected Cells > Add an Amount, Set Equal to the First Cell, Blend Across and Blend Down (a 3 by 5 block: edge cells kept, inner cells interpolated per row and per column, 9 and 5 cells reported); Favorites; File > Projects (New Project), Export Change History, Show Change Log, Export Data to Text File, Export Notes. Show XDF Folder uses the same folder-launch call as Open Project Folder and was not opened. Fixed on the way: Save Segments count one tick behind; header chips overlapping with a project open; Shift + arrow selection; Add an Amount focus.

**Not done, on purpose**
- Bench-tested on 25 December 2026 on a P01 (OS 12212156, OBDX Pro, 15.4 V bench supply), from the Suite: Verify PCM, Write Parameters, Write OS + Calibration, Write Full Flash (Clone), Write PCM from the Flasher page (Calibration) and Halt Running Kernel all passed, each writing the PCM's own original image back. Change VIN to a test value worked and read back; the VIN is stored outside the flash image that Read PCM covers (a read after the change was byte-identical to the original), so a file write does not undo it. The bench PCM was left with the test VIN 1G1TEST0000000001 (it read as 17 `?` before). Test Write was run on 26 December 2026 from the Suite's Flasher page on the same PCM (15.35 V, OBDX Pro on COM3, the PCM's own original image): it is a dry run ("Pretending to erase", "Pretending to write"), the calibration CRCs matched before and after, every write request succeeded on the first try, and the PCM returned to normal mode. It also clears stored trouble codes at the end, and its confirmation says "This will update your PCM" although nothing is written. Brute Force Unlock was not run.
- Verify PCM, Test File Checksums, Save Results/Debug Log, Open/Save Setup, Load Log for Playback, the Record button with data, Segments, Selected Cells, Favorites and Definition submenus, File > Projects and the export items, Use Online Catalogue, Download File from the Web.
- Android: install the current build and repeat with an interface in range.

**Found**
- [x] About PcmSuite still says "Edits BIN files; it does not write to a vehicle. Use your flash tool for that." The Suite has a Flasher now.
- [x] Some Tools items give no feedback on the screen where you are: with no calibration loaded, Compare Tune Files, Difference Report, Hex View and the Tire/Gear/VSS Wizard do nothing visible; Identify BIN in Catalogue says "The online catalogue is off..." only in the Output Log. With a BIN loaded, the Tire/Gear/VSS Wizard still did nothing (no dialog, no log line), and Edit > Go To Address did nothing. Show a message where the person is looking.
- [x] 12 of the 20 XDFs in the Tuning Files catalogue are not XML (all 11 in `GM/512K-PCM`, which are binary), and the Tuner says only "Could not parse XDF - all strategies failed. Last: Microsoft.XMLDOM: A name contained an invalid character." Say plainly that the file is not an XML XDF, and decide whether the catalogue should hold files the Tuner cannot open.
- [x] The Controller chip and Calibration Details say "P01 (GM PCM)" for the P59 test file (12592433, 1 MiB), while Check Checksums says P59. Check what the chip calls each family.
- [x] Esc does not close the Tuner's dialogs; only Close or the X does.
- [ ] The Flasher's "Version:" line in the Suite shows the Suite's version (0.3.0), not PCM Hammer's (the standalone shows 0.6.0).
- [ ] While a Flasher confirmation is open, the Suite's main window still reports as the active window, so an unattended script cannot tell a dialog is open. Only matters for test scripts.

