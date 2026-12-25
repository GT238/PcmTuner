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
- [ ] The Suite's and the Tuner's header shows no interface chip ("OBDX Pro on COM3"), unlike the standalone Logger. Decide whether the middle slot should show it.
- [ ] The Tuner toolbar's Read ECU and Write Cal stay greyed in the Suite, although the Flasher is in it (`AppIdentity.CanFlash` is never set). Wire them to the Flasher page, or hide them.
- [ ] There is no menu item for Read Properties (WinForms calls it Identify PCM); only the button on the Flasher page.
- [ ] The Logger and the Flasher still keep two saved device choices, kept in step by `DeviceChoices`. One saved choice would finish the shared connection.
- [ ] The Suite and the standalone PcmLogger share `%APPDATA%\PCMLogger\settings.json`, so a Logger setting changed in one shows in the other. Probably right (it is the same logger), but worth saying in the manual.

**Parity with the WinForms programs (menu level only):**
- [ ] PcmHammer's flasher view-model has Bus Monitor, PCM Recovery read and write, and User Defined Key commands that our Flasher screen and menu do not offer. WinForms has all three.
- [ ] The WinForms Logger's other items (Clear Log, Open Log Folder, auxiliary bus, profiles, dashboard, debug, units, Record, Save Log) are all present. A feature-by-feature comparison with a real session has not been done.

**Mobile:**
- [ ] The phone was not found (`adb devices` is empty and Windows lists no phone). Turn on USB debugging and allow this computer, then run the Android Logger and Flasher on it. The Android apps are PCM Hammer's own and do not use our libraries, so our changes cannot reach them; the Hammer workflow builds them and is green.

**Carried over:**
- [ ] The Park to Drive AFR (Stoich) equation in definition (3) at 0xC878: check against another XDF.
- [ ] `DesktopBluetoothPorts` from upstream PR #225.
- [ ] PcmLoggerApp in the release workflow (when you tag a release).
- [ ] PCM Hammer's operation dialogs are still its own windows. Restyle them once the code shares a repository.
- [ ] The UI write-up in `docs/ui-overview` (not committed) and the note to Antus.
- [ ] A `SuiteTest` project for the bench-test scripts.
- [ ] Two local branches not merged: `feature/chart-follows-new-value` and `feature/live-release-text`. Merge or delete.
- [ ] Remove the `PcmTuner-wt` worktree and the scratch builds when finished.

## 4. Menu and button audit (25 December 2026) - started, not finished

**Done so far**
- Suite: every top-level menu opened and read (File, Edit, View, Configuration, Logger, Tuner, Flasher, Tools, Help); Configuration > Settings and Device Connection; Flasher > Flasher Screen and Read Properties (takeover confirmation, read, Logger reconnect); Tuner > Calibration Details and Check Checksums with a real BIN and XDF loaded (P59 test file, matching the Hammer test data).
- Phone (Galaxy S25 Ultra, `adb`): the installed PCM Logger and PCMHammer Android apps (built 17 December) start, show their tabs (Live, Params, Dash, Monitors, DTCs, Debug, Help; Results, Help, Credits, Debug) and the Flasher's command list, and log no crash. No interface was in range, so Logger says "No supported interface found" and the Flasher "OBDX Pro device not found". They are PCM Hammer's own apps and do not use our libraries.
- Not done: the rest of the Tuner menu (Review Before Saving, Table Properties, Edit Table Definition, VE Wizard, Segments, Selected Cells, Favorites), the Tools items on a loaded BIN (Compare, Difference Report, Identify BIN, Hex View, Tire/Gear/VSS Wizard), File items with a real project, Edit, the Logger pages in the Suite and every button on them with a live PCM, and the same pass in the standalone Tuner, Logger and PcmHammer. My scripted clicks on dialogs were stopped by the tool's safety check, so each dialog has to be opened and closed one at a time.

**Found**
- [ ] Nothing visible happens for some Tools items when no calibration is loaded: Compare Tune Files, Difference Report, Hex View and the Tire/Gear/VSS Wizard. The reason ("Open a calibration first...") only goes to the Output Log tab, which may not be on screen. Show it where the person is looking (a message box or the status line).
- [ ] 12 of the 20 XDFs in the Tuning Files catalogue are not XML (all 11 in `GM/512K-PCM`, which are binary), and the Tuner says only "Could not parse XDF - all strategies failed. Last: Microsoft.XMLDOM: A name contained an invalid character." Say plainly that the file is not an XML XDF, and decide whether the catalogue should hold files the Tuner cannot open.
- [ ] The Controller chip and Calibration Details say "P01 (GM PCM)" for the P59 test file (12592433, 1 MiB), while Check Checksums says P59. Check what the chip calls each family.
- [ ] Esc does not close the Tuner dialogs (Calibration Details, Check Checksums); only their Close button or X does.
- [ ] "Use Online Catalogue (on/off)" and "Download File from the Web" were not run (they contact the network).
- [ ] Android: both installed apps are 17 December builds. Install the current build and repeat the pass with an interface in range.

