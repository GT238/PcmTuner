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
`src/PcmSuite.Tuning.Views/Data/gm-cvn-reference.csv` (GPLv3, from Universal Patcher; its README there carries the licence and change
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
