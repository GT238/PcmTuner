# gm-cvn-reference.csv

The CVN (Calibration Verification Number) GM assigned to each calibration segment, by the segment's part number. The Tuner works out
the CVN of every segment in an open BIN and compares it with this list. A match means the segment is byte for byte what GM released;
a mismatch means it has been changed.

The file ships with the Tuner (in its `Data` folder) and is read when a BIN is opened, saved or checked.

Columns:

| column | meaning |
|---|---|
| `part_number` | the segment's GM part number, as stored in the segment's header |
| `cvn` | the expected CVN, in hex (for P01/P59 segments: the CRC-16 of the segment, as GM writes it) |
| `source` | where the value came from (see below) |

Sources:

- `snapshot-2026-11`: imported once from the `XML/Reference-CVN.xml` list shipped with
  [Universal Patcher](https://github.com/joukoy/UniversalPatcher) by joukoy and contributors (commit `de421df`, 29 October 2026).
  Nothing is downloaded from that project; this file is a copy.
- Values confirmed or added later go in as new rows with their own `source`, for example `read-<name>-<date>` for a CVN read from a
  PCM by a named contributor. Keep one row per part number and source; if two sources disagree, keep both rows.

## License

Universal Patcher is licensed under the GNU General Public License, version 3, so the `snapshot-2026-11` rows are too. This file as a
whole is distributed under the same license, which is also the Tuner's: the full text is in the `LICENSE` file at the top of the
PcmTuner repository, and `LICENSE.txt` in a release.

**Changes from the original** (made 30 November 2026, as the GPL asks modified copies to say): converted from XML to CSV; leading
zeros removed from each CVN (keeping at least four hex digits); rows sorted by part number; the `source` column added. No part
number or CVN value was changed.

This license covers the data file. The Tuner's code that reads it (`GmCvn.cs`) does not contain Universal Patcher code.
