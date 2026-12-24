# PCM Tuner (prototype)

Opens a GM PCM's BIN with its XDF to edit tables, compare BINs, correct checksums and save. Editing files needs no adapter and no kernels. On Windows its **Live** tab can read values from a PCM and record them to a log the Tuner opens; it reads values and trouble codes, and the only thing it can change in a PCM is to erase stored trouble codes after you confirm. Nothing in the Tuner writes a PCM's calibration or program.

The Tuner runs on its own (`PcmTuner`). It is built so that a larger program can host it as a tab (see "Inside a host program").

It builds on [PCM Hammer](https://github.com/PcmHammer/PcmHammer): its file validator checks the checksums and its log reader reads Logger files. PCM Hammer is a git submodule in `extern/PcmHammer`. This is not an official PCM Hammer release.

## Try it

Windows testers: download the latest zip from the [Releases](../../releases) page, unzip it anywhere and run `PcmTuner.exe`. Nothing needs installing. Read `TESTING.txt` in the zip first.

Linux testers (x64): download the `linux-x64.tar.gz` from the same page, extract it and run `PcmTuner/PcmTuner`.

To build it yourself you need the **.NET 10 SDK**:

```
git clone --recursive https://github.com/GT238/PcmTuner.git
cd PcmTuner
dotnet run --project src/PcmSuite.Tuner.Desktop -c Release
```

The Logger on its own (live values, recording, trouble codes, playback, no calibration editing) is `src/PcmSuite.Logger.Desktop`.

Use `--recursive`. A plain `git clone` leaves `extern/PcmHammer` empty and the build fails. If you already cloned: `git submodule update --init`.

Tests: `dotnet test PcmTuner.sln`. Tests that need real BIN or XDF files look in `Bin` and `XDF` folders at the top of the repository (never committed) and show as skipped when those files are not there.

`tunecheck` is a command-line tool that checks a tuned BIN before it is shared or flashed; see [docs/TUNECHECK.md](docs/TUNECHECK.md).

## Inside a host program

The projects build against the PCM Hammer in `PcmHammerDir`. On its own that is `extern/PcmHammer`. A program that has PcmTuner as a submodule puts a `PcmHammer.Location.props` in a folder above this one, setting `PcmHammerDir` to its own PCM Hammer, so the Tuner and the host use one copy of PCM Hammer (see `Directory.Build.props`). The `PcmSuite.*` project and namespace names in the code are historical; nothing the user sees uses them.

## Where things are kept

- Projects, the XDF library and the Reference BINs folder: `Documents\PcmTuner Projects`.
- Edited BINs saved outside a project: `Documents\PcmTuner Saves` (Save As refuses to write into a Tuning Files catalogue clone).
- Settings, and crash logs: `%APPDATA%\PcmTuner` (on Linux, the matching folder under `~/.config`).

## Status

A prototype, built by one person. The checksum fixing is tested against PCM Hammer's own validator on P01, P59, P04, P04 early, the P05 family, P08, P10, P11, E54, BlackBox, E38, P12 and P12b images (not yet E92 or E39), but **the Tuner's edits are suggestions you are responsible for**. Flash only to a PCM you can recover. Planned work is in [docs/TODO.md](docs/TODO.md).

## Credits and licence

Licensed under the **GNU General Public License, version 3** (see [LICENSE](LICENSE)). See [CREDITS.md](CREDITS.md) for the people and projects this builds on. Components it ships with are listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
