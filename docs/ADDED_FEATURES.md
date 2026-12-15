# Added features

A running list of features added to the Tuner after the initial build, newest first, so they are easy to find again.
Each entry names where the feature lives and what it does.

## 2026-12-14

**Export every value to a text file** - `Tune > Records > Export data to text file...`

- Writes each single value as a `SCALAR:` line and each table as a `TABLE:` block (axis headings, then every row) for the open BIN and definition.
- The layout follows TunerPro's "Export Data To Text File", so the two programs' exports of the same BIN and definition can be compared.
- Found while doing that comparison on the 12587603 BIN: whole-number division in equations and the low-byte-first flag (`0x02`) were read differently from TunerPro; both are fixed.

## 2026-12-04

**Save a calibration segment as a file** - `Tune > Tools > Segment files...`

- Tick one or more P01/P59 calibration segments and save each as `<bin>.seg<N>-<name>.segment.bin`.
- Beside each fragment is a `.json` sidecar with the source file, OS id, segment index and name, range, length,
  stored checksum, GM part number, CVN and GM verdict.
- The sidecar says `"flashable": false`: a fragment is one segment, not a whole BIN, and cannot be flashed on its own.
- Saves never overwrite an earlier export; a second save gets `(2)` before the suffix.
- The sidecar is written before the fragment, so a save that fails part-way never leaves a `.segment.bin` that
  cannot be put back.
- The whole-image entry (segment 0) is not offered; use Save As for the BIN itself.

**Put a saved segment back** - same screen, `Put a segment back...`

- Reads the `.segment.bin` and its `.json` sidecar. A fragment without a sidecar is refused; nothing is guessed from a file name.
- Refuses unless the range and length match the open BIN's own segment table and the sidecar's OS id matches the open BIN's.
- The change is made in memory and can be undone with `Undo segment swap`; Save As then corrects the checksum.
- Logged in the change log as a segment put back.
