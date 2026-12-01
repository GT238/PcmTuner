# To do

## 1. Correct checksums for more PCM families

**Now:** the Tune tab corrects checksums for P01/P59 (`src/PcmSuite.Tuning.Core/Models/ChecksumCalculator.cs`), P04/P04 early,
E38 and P12/P12b (`P04Checksum.cs`, `E38Checksum.cs` and `P12Checksum.cs` next to it), called from
`src/PcmSuite.Tuning/ChecksumService.cs`. For any other type it says "No automatic correction exists here".

**Goal:** correct checksums for the other families PCM Hammer's validator checks, so an edited BIN of those types can be flashed.

**How:** keep the rule the P01/P59 code follows: mirror PCM Hammer's `FileValidator` (in `extern/PcmHammer/Apps/PcmLibrary/Misc/`)
for each family, then run the validator on the result. That way fixing and flash-time checking always agree. Do not ship joukoy's
TunerPro checksum plugins: they are Windows DLLs with no source in their repository, and PcmSuite runs beyond Windows.

Families, roughly in order of how often people tune them (see `FileValidator.cs` around lines 250-380 for each type's layout):
- [x] P04 / P04 early (V6: Impala 3400, Grand Am, Monte Carlo, Venture). Tested on made-up images of each layout and on PCM Hammer's
  three P04 test files (`P04ChecksumTests.cs`); also tried by hand on three stock 2005 V6 BINs.
- [x] E38 (per-segment sum plus CVN table at 0x10000; fix the sum, recompute the stored CVN). Tested on made-up images and on PCM
  Hammer's E38 test file (`E38ChecksumTests.cs`), against the validator's strict verdict (every CVN good, not only the sums).
- [x] P12 / P12b. Tested on made-up images with the records of real ones and on PCM Hammer's P12 and P12b test files
  (`P12ChecksumTests.cs`): an edit under each of the eight checksums is corrected.
- [ ] P10, P08, P11, P05 family, E54, E39/E39a, E92, BlackBox: as needed

**Done when:** for each family, a test edits a byte in a calibration segment of a known-good BIN, corrects it, and PCM Hammer's
validator accepts the result. An unedited BIN comes out byte-identical.

## 2. Show GM CVN matches in the Tune tab

**Now:** PcmSuite checks that checksums are valid, but not whether a calibration is what GM released. A modified file with
corrected checksums looks just as valid as a stock one.

**Goal:** for each segment of an opened BIN, show its part number, its computed CVN, and whether it matches GM's CVN for that part
number: *matches GM*, *modified*, or *no record*. Show the same before flashing, so a user sees "this is not stock" before writing it.

**How:** port the archive's `cvn.py` (Tuning Files repo, about 50 lines of logic). For P01/P59:
- segment table: OS start/end at 0x50C/0x510 (OS CVN covers 0-0x3FFF plus 0x20000 to the OS end), then a start/end pair per
  calibration segment from 0x514 (same table `ChecksumCalculator` already reads);
- part number: big-endian uint32 at 0x504 for the OS, 4 bytes into each calibration segment;
- CVN: CRC-16/ARC (polynomial 0xA001 reflected, initial 0) over the segment, shown high byte first.

Reference values: the archive's `data/gm-cvn-reference.csv` (part_number, cvn, source). It is GPL-3 (seeded from Universal Patcher;
see the archive's `data/README.md`), the same license as PcmSuite, so it can ship with the app; carry its README and credit along.
Add the credit to `CREDITS.md` and the Credits page.

Then other families: E38/E92/E39 already store a CVN per segment (PCM Hammer's `ValidateSumAndCvn` checks it); comparing it with
GM's record is the same lookup.

**Done when:** on the archive's P59/Car-LS stock BINs, PcmSuite's verdicts agree with `python cvn.py` for every segment: today
that is 18 files matching GM and the two Holden GTO files with no record. A file with a changed calibration segment shows
*modified* for exactly that segment.

**Note:** a match proves each segment is genuine GM, not that the segments were shipped together. A whole segment swapped in from
another genuine calibration still matches. The segment swap screen (`SegmentSwapGuard.cs`) could say so.
