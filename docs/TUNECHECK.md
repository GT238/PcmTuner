# tunecheck: checking a tuned BIN

`tunecheck` checks a tuned BIN before it is shared or flashed. It is built on PCM Hammer's own `FileValidator`, so it agrees with what
PCM Hammer accepts at flash time. There are two parts: the checks themselves are a library (`src/PcmSuite.TuneCheck`), used by the Tuner's
**Check tune** button, and a small command-line tool (`src/PcmSuite.TuneCheck.Cli`, the `tunecheck` program) for use in scripts and CI.

```
dotnet run --project src/PcmSuite.TuneCheck.Cli -- <tune.bin> --stock <folder of stock BINs> [--xdf-dir <folder> | --xdf <file>] [--json report.json]
```

In the Tuner, **Check tune** (next to Save As) runs the same checks on the open BIN as it would be saved (checksums corrected on a copy),
comparing it with the project's base BIN and the Reference BINs folder.

Exit code: `0` pass, `1` needs a person to review, `2` fail, `3` bad command line or unreadable file.

## What it checks

1. **The image is sound.** PCM Hammer recognises it, reads its OS id, and every checksum is correct. If not: **fail**.
2. **It can be compared with stock.** Stock BINs of the same OS id and size are looked up in the folders given with `--stock`
   (the closest one is used). None found: **review**, because what changed cannot be checked.
3. **The OS code is unchanged (P01 and P59).** The OS code is what the OS checksum covers: everything except the factory area
   `0x4000-0x1FFFF`, where the calibration lives. Any byte that differs from stock outside that area: **fail**, even when the
   checksums are correct. (A changed OS with fixed checksums looks perfectly valid to a checksum test.)
4. **What changed is reported.** With an XDF, in terms of tables. Changed bytes that belong to no table in the XDF: **review**.
   With at least three stock files of the OS, a table whose highest value is more than twice the stock maximum, or that goes negative
   when stock never does: **review**.

Other PCM types (P04, E38, E92, ...) get the checksum and OS-id checks only, and a **review** note that the OS-code check is not there for them.

## Running it on a file archive

`--expect-os <number>` fails a BIN whose own OS id is not the one it is filed under, for archives that file a BIN under its OS id.
An archive can run `tunecheck` on every BIN a pull request adds or changes, with `--stock` pointing at the stock files *as they were
before the pull request* (so a pull request cannot vouch for itself with a doctored "stock" file) and only at stock files (so a tune
is never measured against another tune). A CI job that builds `tunecheck` from this repository should pin the commit it builds, so the
rules cannot change under an open pull request. Commit `13983e3` had the tool as the single project `src/PcmSuite.TuneCheck`; later
commits split it, so a pin to a newer commit must build `src/PcmSuite.TuneCheck.Cli` instead.

This repository does not depend on any archive: its tests build made-up P01 and P59 images that PCM Hammer's validator accepts
(`tests/PcmSuite.Tests/SyntheticPcm.cs`), so they need no real calibration data.

## Where the rule in step 3 comes from

Measured on 22 factory files (1 MiB P59 images, stock files only) of four operating systems. For each OS with more than one file, the
bytes that differ between files:

| OS | files | differ below 0x4000 | differ in 0x4000-0x1FFFF | differ from 0x20000 up |
|---|---|---|---|---|
| 12592618 | 14 | 0 | 57,820 | 0 |
| 12587603 | 3 | 0 | 50,508 | 0 |
| 12585950 | 3 | 0 | 27,795 | 0 |
| 12587604 | 2 | 0 | 9,173 | 0 |

So between factory files of one OS, only the calibration area ever varies. The rule is proven for these four OS ids. It is the same
region the checksum code skips, which is why it should hold for other P01/P59 files, but a P01 (512 KiB) file was not available to check.

## What it cannot tell you

A file can pass every check and still be a bad tune: values inside the calibration area are not judged beyond the crude checks above.
`pass` means the file is a sound image of the right OS with only calibration changed; it does not mean the tune is safe for an engine.
Use the report to decide what a person should look at, and test on a car.
