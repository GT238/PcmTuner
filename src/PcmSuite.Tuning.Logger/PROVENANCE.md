# Where this code comes from

These files are PCM Hammer's logger for Avalonia (`Apps/UI/Avalonia/PCMLoggerAvalonia`, GPLv3, the same licence as the Tuner), taken from the
`extern/PcmHammer` submodule, first at commit `d71fafd4` and brought up to `develop` `a8c8d9cb` by a three-way merge (below). They are copied here so the Tuner does not depend on PCM Hammer's apps; the logging engine itself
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

## Brought up to PCM Hammer `develop` (a8c8d9cb)

Merged file by file with `d71fafd4` as the common base, so the Tuner changes below were kept and develop's changes came in. From develop: playback controls and the time
axis, Save Log, the remembered last profile and recent profiles, New Profile, the Auxiliary Bus tab, the Help tab (`Assets/help.md`), keyboard access keys and the auto-save
options. The `ILogger.StatusUpdateTransferRate` addition is implemented by the Tuner's own loggers.

Left out on purpose, because they contradict "one list of values drives everything": develop's separate dashboard files (Load/Save Dashboard, the dashboard list, the
unsaved-dashboard prompt, "required by the dashboard" locking of Parameters rows) and its theme switch. Open and Save above the pages handle a setup (.plz), a
.LogProfile or a TunerPro .adx instead. The phone layout (`MobileMainView`) and the Android parts are still not included.

When PCM Hammer's logger changes, compare these files with their originals and bring the changes across.

## Hosting (Tuner change)

`Services/LoggerHost.cs` (new): the Logger as a module a program hosts inside the shared frame. It builds `MainView`, shows a page by name, wires the Device Connection dialog and supplies the Logger menu. It only drives the existing view-model; the Tuner uses it, and so can a standalone PcmLogger.

## Changed after the refresh: links in MarkdownView

`Controls/MarkdownView.cs`: a link to a web address (http or https) now opens in the browser; before, only `#heading` links did anything. Added for the Tuner's Credits page. Not in PCM Hammer's copy.
