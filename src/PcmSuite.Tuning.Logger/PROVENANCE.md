# Where this code comes from

These files are PCM Hammer's logger for Avalonia (`Apps/UI/Avalonia/PCMLoggerAvalonia`, GPLv3, the same licence as the Tuner), taken from the
`extern/PcmHammer` submodule at commit `d71fafd4`. They are copied here so the Tuner does not depend on PCM Hammer's apps; the logging engine itself
(`PcmLibrary`) is still used from the submodule.

Namespaces and file names are kept as they were so the two can be compared with a diff.

## Display follows the selection (Tuner change)

In PCM Hammer's logger the gauges and strip charts come from a dashboard package, separate from the log profile. Here `MainWindowViewModel.RebuildDisplay` / `BuildDisplay` generate them from the enabled Parameters rows (one gauge and one trace each, six traces to a monitor tab), and `StartPlayback` builds them from the loaded recording's columns. A loaded `.plz`/`.adx` supplies only per-value appearance.

## One setup file (Tuner change)

The separate Open/Save Profile and Load/Save Dashboard buttons are replaced by `OpenSetup`/`SaveSetup`, which read and write the shared `LoggerPackage` (.plz): values, gauge layout and chart tabs together. `.LogProfile` and `.adx` still open; Save can write a `.LogProfile`.

## What was changed

- Left out: the phone layout (`MobileMainView`), the Android folders and every `#if ANDROID` block, the app and window shell, and the logger's own theme
  switch (the Tuner follows the system theme itself).
- `Services/NoDevices.cs`: stand-ins for PCM Hammer's Windows-only device layer, so the project builds on every system. They find no devices.
- `Services/DriverCheck.cs` (new): a 32-bit J2534 driver cannot be loaded by this 64-bit program; Connect says so instead of failing with only "Could not initialize J2534".
- `MainWindowViewModel`: `Shutdown()` (let go of the adapter when the Tuner closes) and `DevicesAvailable`.
- `MainView.axaml`: section borders use a plain translucent colour, because the Tuner's theme does not define the logger's border resource.
- The parameter files, `DiagnosticCodes.txt` and the starting profile are copied beside the program in `LiveData` (see the project file).

## Built against PCM Hammer `develop`

The `extern/PcmHammer` pin is now `a8c8d9cb` (PCM Hammer `develop`, 2026-12-12). The copied logger files above are still the ones taken at `d71fafd4`:
they have not been brought up to `develop`'s `PCMLoggerAvalonia`, which has since gained playback controls, Save Log, a remembered profile, the Auxiliary Bus tab, the
Help tab and more. Only the library changed under them: PCM Hammer's `ILogger` gained `StatusUpdateTransferRate`, which the Tuner's own loggers now implement.

When PCM Hammer's logger changes, compare these files with their originals and bring the changes across.
