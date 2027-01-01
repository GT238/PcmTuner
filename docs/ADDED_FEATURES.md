# Added features

A running list of features added to the Tuner after the initial build, newest first, so they are easy to find again.
Each entry names where the feature lives and what it does.

## 2027-01-01 (segment library reader)

- **An address the person adds is no longer wiped.** The clean-up of the address that earlier versions saved as a built-in default ran on every load, so typing that same address (the Tuning Files catalogue's own) into Settings was undone the next time the settings were read, and the wizard's online button never appeared. It now runs once: the settings file records that it has been done (`FormerDefaultCatalogueChecked`), and after that the address is kept. Tested in `CatalogueDefaultTests`.
- **Reads the Tuning Files segment library.** `SegmentLibraryManifest` (`src/PcmSuite.Tuning.Core/Catalogue/SegmentLibrary.cs`) reads one OS manifest of the catalogue's segment library (its `spec/SEGMENTS.md`, section 10): the options for each kind of segment, where each sits in the image, the byte ranges outside the segments (which come from the customer's own read) and the combinations seen in real stock reads. It refuses a file that is not a manifest, or that uses a newer format than the Tuner knows, and says to update.
- **Suggests the rest of an image.** `Propose` takes the engine and transmission a person picked and suggests the other segments from the stock reads that held them, and says when that pair was never seen together. In the first OS looked at (12587603) Fuel, System, Speedometer and the two Diag segments do not follow from the engine, so they cannot be skipped.
- **Builds an image from library segments.** `SegmentAssembler` puts chosen segments into the customer's own read, changing only the chosen ranges and checking each segment's sha256 against the library before it is used. `BinBuilder` (`src/PcmSuite.Tuning/BinBuilder.cs`) adds the Tuner's own checks: a base that runs another operating system, or whose system cannot be identified, is refused, and the result gets the usual checksum check and GM CVN check. Checksums are reported, never quietly corrected.
- **The catalogue and the Tuner agree on where segments sit.** A test compares the catalogue's manifest for OS 12592433 with the Tuner's own segment reader on PCM Hammer's P59 test file: every calibration segment is at the same addresses, and the segments and the bytes outside them tile the image with no gap or overlap. Putting a file's own segments back into a copy with them wiped gives the file again.
- **Build a BIN from a Segment Library (Tuner > Segments).** A window that asks, in order: the library folder (a copy on disk, remembered), the operating system, the engine and the transmission, the other segments (suggested from real stock reads; each can be changed or set to keep what is in the person's read), and the person's own read of the PCM as the base. It then builds, shows what the checks said (which segments came from the library, checksums, GM CVN check) and saves only as a new file. It refuses a base that runs another operating system, never overwrites the base, and offers Save only when the checksums are valid. A thin operating system is shown with a warning, and a combination never seen together in a stock read says so. Segments whose file is not in the library folder are listed as missing and are not used. The logic is `BinWizardViewModel` (`src/PcmSuite.Tuning`), tested in `BinWizardTests`; `SegmentLibraryFolder` reads the folder and never follows a path out of it.
- **Reads the library from the online catalogue too.** When the online catalogue is switched on (Tools > Use Online Catalogue, with its address set), the window offers **Use the online catalogue**. Nothing is contacted until that button is pressed, and only the address of a public file is sent. The library's index and manifests are fetched from `library/` beside the catalogue's index and kept for offline use; a segment's bytes are fetched only when Build needs them and are used only if their sha256 is the id the manifest lists (anything else is refused and not kept). Addresses are resolved under the library's own address and never followed elsewhere. If the site does not answer, the last good copy is used; if it has no library yet, the window says so. `OnlineSegmentLibrary` (`src/PcmSuite.Tuning.Core/Catalogue`), tested in `OnlineSegmentLibraryTests` with a fake server.
- **The catalogue and the Tuner agree on the format.** Tests load a copy of the catalogue's own example manifest, so a format change there shows up as a failing test (`SegmentLibraryTests`).

## 2026-12-27 (PCM Hammer pin moved forward; Test Write is in the Write dialog)

- **PCM Hammer pin moved to upstream develop (`7354bab8`).** It brings desktop Bluetooth, the keep-awake rework (`AwayMode`), Android hardening and the Flasher (Avalonia) changes that make it match WinForms.
- **No separate Test Write button.** PCM Hammer removed its own (#220), because WinForms has none: Test Write is one of the write types in the Write PCM dialog, offered when the PCM supports it. The Hammer page follows, so its Test Write button and command are gone.

## 2026-12-26 (Live tab follows a newly ticked value)

- Ticking a value in the **Live** tab while it is logging or showing charts now brings forward the chart tab that holds that value, so it is seen straight away.

## 2026-12-25 (Tuner Screen menu item, standalone PcmHammer menu)

- The **Tuner** menu in the Suite and the Tuner now starts with **Tuner Screen**, which brings the tables back from the Flasher or Logger page (like **Flasher Screen** in the Flasher menu).
- The standalone **PcmHammer** no longer shows **Flasher Screen** in its Flasher menu (the flasher is its only screen). **Configuration > Settings** is now a switch with a check mark: choose it again, or choose anything from the Flasher menu, to come back to the flasher.

## 2026-12-25 (equation with a name divided by itself)

- An equation such as `1024/X * Stoich/Stoich` (Park to Drive Enrichment AFR Threshold, found in the community 12212156 XDF) now works: a name divided by itself cancels, so the table shows `1024/X` instead of the raw numbers, and a CSV import no longer rejects the row. A name used only once is still reported as a mistake.

## 2026-12-25 (Save Segments count, header with a project open)

- **Save Segments to Files** now shows the right "N of M segment(s) ticked" as you tick (it ran one tick behind).
- **The header chips shrink to fit** when a project chip is shown, instead of running over the program name and the interface chip.

## 2026-12-25 (keyboard selection in tables)

- **Shift + arrow keys (and Home, End, Page Up, Page Down) stretch the cell selection** in a table grid, the way dragging with the mouse does. Before, they only highlighted rows, so Selected Cells, Smooth and Interpolate acted on a single cell. A cell being edited keeps its own keys.
- **The Add an Amount box (and every other one-line prompt) takes typing as soon as it opens**, with the suggested value selected, and Enter confirms it.

## 2026-12-25 (PCM Recovery)

- **Flasher > PCM Recovery > Read... and Write...** run PCM Hammer's recovery commands for a PCM stuck in its boot loader. Both always ask first (Read says it uploads a kernel and changes nothing; Write says it writes the whole flash without detecting the PCM and can leave it unusable), then PCM Hammer asks for the PCM type and the file. Only VPW types are supported, as upstream.

## 2026-12-25 (no built-in catalogue)

- **The Tuner no longer ships with a catalogue address.** The online catalogue was off by default but pointed at the Tuning Files archive; now Configuration > Settings > Online catalogue has an empty address box, and Use Online Catalogue and Identify BIN in Catalogue say so until the person adds one and allows it. The Tuner is then never responsible for what a catalogue holds. An address saved by earlier versions (the built-in one) is cleared on first load, with the catalogue switched off.

## 2026-12-25 (interface chip in the header)

- **The Tuner and Suite header show the chosen interface** (for example "OBDX Pro on COM3"), as the standalone Logger's header does, next to the connection state. Clicking it opens Device Connection.

## 2026-12-25 (User Defined Key)

- **Flasher > User Defined Key...** sets a key of your own for the next operations in the session, with a check mark while one is set; choosing it again removes the key. It runs PCM Hammer's own command, so it needs the adapter once to have a vehicle to attach the key to.

## 2026-12-25 (Bus Monitor)

- **Flasher > Bus Monitor...** opens PCM Hammer's passive bus monitor from the Flasher menu (Suite and PcmHammer). It only listens; the usual question appears only when the Logger has the adapter and would have to let go of it.

## 2026-12-25 (log folder default)

- **A program's default log folder is no longer saved as the person's choice.** The Tuner, Suite and PcmLogger each set where recordings go at start-up, which wrote that folder into the shared `%APPDATA%\PCMLogger\settings.json` and replaced a folder chosen earlier. `ApplyLogFolderDefault` now uses the saved folder when there is one and otherwise applies the default without saving it.

## 2026-12-25 (Identify PCM menu item)

- **Flasher > Identify PCM (Read Properties)** runs the same command as the Read Properties button, as the WinForms program offers under Identify PCM. It is greyed while another operation holds the adapter.

## 2026-12-25 (fixes from the menu and button check)

- **About** says what the app really does: the Suite's About mentions the Flasher; the standalone Tuner's says it does not read or write the PCM.
- **Esc closes a dialog** in every app (any window that has an owner; main windows are left alone). Installed once from `ThemeSettings.Apply` in `DialogEscape.cs`.
- **Tools items with nothing to act on now say so in a dialog** (Compare, Difference Report, Hex View, Identify BIN in Catalogue when the online catalogue is off, Go To Address with no match), not only in the Output Log. The Tire / Gear / VSS Wizard item had no wizard behind it and is removed.
- **The Controller chip names the real family** (P59 is no longer shown as P01), through `ChecksumService.FamilyName`.
- **A definition that is not an XML XDF says so**: "This definition is not an XML XDF ... protected or older TunerPro definition" instead of "all strategies failed". Files that clean up and load are unaffected.

## 2026-12-25 (help in PcmHammer)

- **The standalone PcmHammer's Help window was empty.** The flasher now adds PCM Hammer's own help page ("The Flasher", read from PCM Hammer's sources) to the Help window. The Suite shows it too, next to the Logger's manual.
- Links inside bold text (the OBDX Pro Store link) now show as links in the Help and Credits windows instead of raw text.

## 2026-12-25 (credits in PcmHammer)

- **The standalone PcmHammer's Credits window was empty.** Only the Logger added PCM Hammer's credits page; the flasher did not. Now the page ("PCM Hammer and PCM Logger", read from PCM Hammer's own sources) is added by whichever of the two a program hosts, once (`PcmHammerCredits` in the connection library).

## 2026-12-25 (connection library, part 2)

- **The Logger no longer talks to the device layer directly.** Picking a default serial port and opening the auxiliary-bus interface now go through `PcmSuite.Connection` (`DeviceLists.PreferredPort`, `DeviceOpener.CreateAsync`), like the main connection.
- **The adapter arbiter moved into the library** (`DeviceArbiter` and `IDeviceUser`, which decide whether the Logger or the Flasher has the adapter). Nothing changes in how they behave.

## 2026-12-25 (the Logger can connect when the program starts)

- **New option "Connect when the program starts"** in the Logger's Settings (Options). The WinForms logger connects at startup; now the Avalonia one can too.
- **Defaults differ by program.** On in the standalone PcmLogger, off in the Suite and the Tuner (so the Flasher page and the adapter are not taken without a click). A choice you make is remembered and wins.
- A failed connect only shows its reason in the status line. Nothing connects when the interface is set to None.

## 2026-12-24 (picker and hint fixes in the Suite)

- **The Logger's device picker knows when the flasher has the adapter.** Test and Auto Detect are greyed out then, as they already are in the Flasher's picker when the Logger holds it, instead of failing on a busy port.
- **The greyed-out Read and Write buttons in the Suite's Tuner now point to the Flasher page** instead of saying the feature is not built yet.

## 2026-12-24 (one connection library)

- **The Logger and the Flasher open the adapter through the same code.** The new `src/PcmSuite.Connection` library holds the port and J2534 lists, the driver check, the picker's Auto Detect and Test (`PcmDeviceProbe`) and `DeviceOpener`, which opens and initializes a chosen interface. Before this, the Logger and the Flasher each had their own copy.
- **No change in what you see.** The same messages, timeouts (30 s detect, 20 s initialize) and cleanup on a failed open apply to both. The Logger no longer references the Windows device libraries directly; it gets them through the connection library.

## 2026-12-24 (the Flasher's buttons take the adapter)

- **Opening the Flasher page changes nothing.** The Logger keeps its connection. The Flasher's operation buttons (Read Properties, Read PCM, Write PCM, Verify PCM, Halt Running Kernel, and the same items in the Flasher menu) are enabled whenever a device is chosen, whether or not the flasher has the adapter.
- **A click asks first, then takes the adapter.** Each button shows a confirmation that says what the operation does. Read PCM, Verify, Halt Kernel, Brute Force Unlock and every write ask every time; the writes use a red button and Cancel is the default. Read Properties asks only when it would take the adapter from the Logger. The question also says when the Logger is logging or recording, which will stop. After OK the Logger lets go, the flasher waits six seconds for the PCM to settle (a device opened straight after the Logger stops finds no PCM) and opens the saved device, and then PCM Hammer's own operation runs with its own dialogs. Cancelling the question changes nothing.
- **The Logger's Connect is greyed out while the flasher is busy.** The header Connect button and the Logger menu's Connect item are disabled while the flasher reads, writes or restores a device, and their tooltip says why. They are enabled again when the operation ends. `DeviceArbiter` gained `Register`, `BusyReasonFor`, `ReleaseWarningFor` and `BusyChanged` for this, and the Base has a `ConfirmDialog`.
- Tried on a P01 (OBDX Pro, read only): with the Logger logging, Read Properties took the adapter and read the PCM; Read PCM then read 512 KiB (identical to the earlier read, all six CRC ranges matching) while Connect was greyed out; Cancel on the questions for Read Properties and Write PCM changed nothing.

## 2026-12-24 (the Logger connects when a device is chosen)

- **OK in the Logger's Device Connection dialog now connects**, as the WinForms logger does: it connects to the chosen interface and, with auto-start on, begins logging. If it was already connected it lets go and reconnects to the new choice, trying up to four times, four seconds apart, because the PCM does not answer for a few seconds after a logging session ends. Choosing None only disconnects. Cancel changes nothing. Before this OK only remembered the choice and Connect in the header did the rest. The flasher's choice reaching the Logger (see "one device choice") still only remembers it.
- **A connect that fails no longer keeps the port.** When the Logger opened the adapter but then could not initialize it or find a PCM, it left the port open, and every later try said "Access to the path 'COM3' is denied" until the program was restarted. It now closes the adapter when a connect does not complete.
- Not done: the WinForms logger also connects when it starts; the Avalonia Logger still waits for Connect.

## 2026-12-24 (one device choice)

- **An interface chosen in the Logger or in the flasher is chosen for both.** `DeviceChoices` (Base) passes the choice from the picker's OK to the other side, which remembers it in its own settings: the Logger's choice goes into PCM Hammer's saved device, and the flasher's into the Logger's. Only the remembered choice moves; nothing connects or lets go of the adapter because of it, and a program with just one of them is unchanged.

## 2026-12-24 (the flasher finds its kernels)

- **The Hammer UI library copies PCM Hammer's kernels** from `Kernels/build` in PCM Hammer's sources into a `Kernels` folder next to every program built on it (PcmHammer, PcmSuite). PCM Hammer builds them with `Kernels\BuildAll.cmd` and does not commit them, so before this a Read PCM stopped at "Failed to load kernel from file". With no kernels built the build warns and carries on. `-p:PcmHammerKernelsDir=<folder>/` (trailing slash) uses kernels built elsewhere.
- **Tried on a P01** (OBDX Pro, read only): Read PCM uploaded the P01 kernel, read 512 KiB in 2 minutes 10 seconds, all six CRC ranges matched the PCM, and the PCM went back to normal mode.

## 2026-12-24 (the Flasher in the Suite)

- **A Flasher slot.** A host can register a screen with `ModulePages.Add(page)` (`IModulePage`: a title, a view and a menu). The Tuner's window adds each registered menu between Tuner and Tools and shows the page in the work area; choosing Tuner or Logger shows those again. PcmSuite registers PCM Hammer's `HammerHost`, so the Suite now has Flasher next to Tuner and Logger. The standalone Tuner registers nothing and is unchanged.
- **One adapter, taken in turns.** `DeviceArbiter` (Base) keeps track of who holds the adapter (`IDeviceUser`). The Logger's Connect and the Flasher's Device Connection each ask first; the other one lets go of the adapter, and says why when it cannot. The Flasher refuses to let go while it reads, writes or restores a device. The device picker greys Auto Detect and Test while the other side holds the port.
- **The Logger and PCM Hammer keep their own saved device choice**, and pass a new choice to each other (see "one device choice").
- Menu item "Write OS, Calibration & Boot" no longer shows a doubled ampersand.

## 2026-12-24 (the first PcmHammer screens)

- **A PcmHammer program on its own** (`src/PcmSuite.Hammer.Desktop`, built as `PcmHammerApp.exe`) over a new **Hammer UI library** (`src/PcmSuite.Hammer.UI`). The screen is ours: the shared header and menu bar, then Device, Operations and Kernel cards on the left, Results and Debug logs on the right and a status line with the progress along the bottom, all following the Style setting. What it drives is PCM Hammer's own flasher view-model (`PCMHammerAvalonia`, referenced and unchanged) and PcmLibrary, so no flashing code was written or copied. `HammerHost` builds the screen and the Flasher menu, the way `LoggerHost` does for the Logger.
- **Device Connection and Settings are the Base's.** Select Device and Configuration > Device Connection open the same picker the Logger uses (`DeviceSelectDialog`, with `HammerDeviceProbe` as the flasher's side of `IDeviceProbe`). On OK the chosen device is opened and initialized, saved in PCM Hammer's settings and given to the flasher; cancelling or a failed choice brings the previous device back. The flasher's options (log folder, BIN folder, ask where to save a log, save the logs on exit) are a **PCM Hammer** box on the Base Settings page, next to Device and Appearance. They are PCM Hammer's own settings file, so the two programs agree.
- **Built from its own solution, `PcmHammer.sln`** (the Hammer UI library, the PcmHammer program, the bridge test, and PCM Hammer's flasher projects). PCM Hammer's flasher builds on Windows only (and has an Android target the CI machines cannot build), so `PcmTuner.sln` and its CI do not include it. Build it with `dotnet build PcmHammer.sln -c Release`.
- **Closing the PcmHammer program** saves the Results and Debug logs when the Settings boxes ask for it, then lets go of the adapter (`HammerHost.ShutdownAsync`), the same as PCM Hammer's own window does. It waits for that before it closes, and a second click on X while it works does nothing. First run on a real adapter and a P01 PCM, read-only: Device Connection OK, Cancel, Test and Re-Initialize, and Read Properties.
- **A workflow for the Hammer screens** (`.github/workflows/hammer.yml`): on Windows it installs the Android workload, then builds and tests `PcmHammer.sln`. It runs only when the Hammer projects, the Base UI, the PCM Hammer pin or the workflow itself change.
- **A stop-gap bridge.** PCM Hammer's flasher view-model has no public way to be given a device, so `FlasherBridge` calls three of its private members by name; `FlasherBridgeTests` fails if a PCM Hammer update renames one. It goes away when the projects share a repository and the members can be made public. Still PCM Hammer's for now: the dialogs the operations open (write type, VIN, brute force). Nothing here has been run against a PCM yet.

## 2026-12-23 (the standalone PcmLogger)

- **A PcmLogger program on its own** (`src/PcmSuite.Logger.Desktop`, built as `PcmLoggerApp.exe`): the shared header and menu bar around the Logger's own screen. The menu bar is File, Configuration, Logger, Credits, Help and About; there is no Tuner menu, no calibration chips and no table toolbar. Configuration has Device Connection and the Settings page (Device, Appearance, Paths, View, Options). It opens in the **Classic** style until you pick another (`ThemeSettings.DefaultStyle`), keeps its look in `%APPDATA%\PcmLoggerApp`, and logs to `Documents\PcmLogger\Live logs`. The logging itself is the same Logger code and PcmLibrary the Tuner uses; nothing was copied or changed there.
- **Help and Credits for the Logger are registered once** by `LoggerHelpAndCredits` in the Logger library (the Logger's manual and PCM Hammer's credits page), which the Tuner and the PcmLogger both call.

## 2026-12-23 (a second style: Classic)

- **A Style choice next to Theme on the Settings page.** Ignition is the original look. **Classic** is the plain look of the PCM Hammer and PCM Logger apps (neutral greys, lavender accent, no gradients). Both work with System, Dark and Light. A style only changes brushes, so the layout is identical; a key a style leaves out keeps the Ignition value. The choice is saved with the theme in `settings.json` (`Style`). `GMPCMTUNER_STYLE=Ignition|Classic` forces one for a run, like `GMPCMTUNER_THEME`.
- **Adding a style is two files** in `src/PcmSuite.Base.UI/Styles/Themes` (a Dark and a Light brush set), two lines in `AppTheme.axaml` and an entry in `ThemeSettings.Styles`. Controls that draw their own colours (the gauges, bar gauges, monitor charts and the Help view) now ask `ThemeSettings.IsDark`, so they follow every style's dark variant.

## 2026-12-23 (Read ECU and Write Cal hidden in the standalone Tuner)

- **The standalone PcmTuner no longer shows Read ECU and Write Cal**, in the toolbar or the File menu (with their dividers), because it can never flash. PcmSuite and PcmHammer still show them, greyed out until the host sets `AppIdentity.CanFlash`. `AppIdentity.ShowFlashCommands` decides which programs show them.

## 2026-12-23 (Settings page built from sections)

- **The Settings page is now built from sections** (`SettingsPage`, `SettingsSection`, `SettingsCatalog` in the Base UI). The Base supplies Device (a button to Device Connection plus the chosen device) and Appearance (the theme); the Logger's four boxes (auxiliary device, Paths, View, Options) are sections declared in its XAML and now share the card look with small-caps headings; the Tuner adds Folders (projects and XDF) and Online catalogue. A module adds its own section by declaring one or registering it.
- **The separate theme window is retired.** View > Theme... and Tools > Options... open the Settings page.

## 2026-12-23 (theme setting and data folder in the Base UI)

- **The theme choice (System, Dark, Light) and the folder it is saved in moved into the Base UI** (`ThemeSettings`, `AppFolders`), so every program shares them. A host still points the data folder somewhere else through `TunerPaths.DataFolderOverride`, which now passes straight through to the Base. Nothing looks or behaves differently.

## 2026-12-23 (Device Connection picker in the Base UI)

- **The Device Connection dialog moved into the Base UI** (`DeviceSelectDialog`). It draws the choices (none, serial port and type, J2534, 4x) and reports the results of Auto Detect and Test; the Logger supplies the device types and does the port opening through a small `IDeviceProbe` (`LoggerDeviceProbe`). The wording of every message is unchanged, and so is the auxiliary-bus picker that uses the same dialog.

## 2026-12-23 (shared header)

- **The header strip now comes from the Base UI** (`ShellHeader`). The Base owns the logo, the program name and kind (from `AppIdentity`), dragging the window and the minimize, maximize and close buttons. The Tuner window only fills the middle (file, project, OS, controller, VIN chips) and the right (connection status and Connect button). Nothing looks or behaves differently.

## 2026-12-23 (Help and Credits in the Base UI)

- **The Help and Credits windows, their catalogues, the Markdown view and the HTML reader moved into the Base UI.** The catalogues start empty and each module adds its own part (the Tuner registers its manual, the Logger's manual and the two credits pages). Nothing looks or behaves differently; Hammer can add its parts later without touching the Tuner. The Logger project now references the Base UI.

## 2026-12-23 (Credits and About on the menu bar)

- **Credits and About are now top-level menus**, after Change History, with Help between them (Credits, Help, About). The Base UI's `ShellMenu` owns them, so every program has them; the host only supplies what each one opens. Help keeps Documentation.

## 2026-12-23 (shared menu bar)

- **The menu bar now comes from the Base UI** (`ShellMenu` in PcmSuite.Base.UI). The Base owns the bar: File, Edit, View, Configuration, the module menus (Logger, Tuner, and Flasher later), Tools, Output Log, Change History, Help. The Tuner window only fills the slots with its own items; a program without a module leaves that menu out. Nothing looks or behaves differently.

## 2026-12-23 (shared Base UI layer)

- **New project PcmSuite.Base.UI**, the shared layer under every program. This first step moves into it the icon and header image, the theme and styles (the theme file is now Styles/AppTheme.axaml), AppIdentity, and the plain dialogs (info, prompt, confirm, unsaved changes). Nothing looks or behaves differently. The plan for the rest is in docs/ARCHITECTURE.md.

## 2026-12-23 (Settings page on its own)

- **Configuration > Settings now shows only the settings** (Paths, View, Options). The Logger header, its toolbar (Start Logging, Record, Open, Save) and the tab row are hidden on that page; choosing any Logger page brings them back, and the Tuner menu goes back to the tables.

## 2026-12-23 (header Connect button)

- **Connect / Disconnect button in the header**, beside the connection status, so it is always in view whichever screen is open. The Logger screen's own Connect button is gone. It reads Disconnect (red) while connected. The status dot now lines up with its label and the status chip is no longer stretched to the header height.

## 2026-12-23 (Configuration menu)

- **Configuration menu now holds Connect / Disconnect, Device Connection... and Settings.** Settings is the Logger's old Configuration page (log folder, which pages show, theme, options), opened from the menu; its tab header inside the Logger screen is gone and the Logger screen starts on Parameters. The Logger menu lost its Configuration, Connect / Disconnect, Set Log Folder and Open Log Folder items. The Devices box on that page now shows only the auxiliary device, and only while the auxiliary bus is on.

- **Header and icons follow the program.** The line under the name now says CALIBRATION TUNER in the standalone Tuner (CALIBRATION SUITE in PcmSuite, LOGGER for PcmLogger, FLASHER for PcmHammer), chosen from the program name in AppIdentity, also in the About box. Every window and dialog, including the Logger device picker and gauge editor, now carries the PCM Hammer icon.

- **New Configuration menu** in the menu bar, for settings shared by the logger and (later) the flasher. First item: **Device Connection...**, the dialog that picks the adapter (None, serial port or J2534, device type, 4x). It moved out from under the Logger's Configuration page, which now just shows the chosen device and points to the new menu. The auxiliary bus device stays on the Logger page.

## 2026-12-23 (table toolbar)

- **NOTES, UNITS and the status (Ready) moved off the toolbar** to the line under it, beside the heat colour bar (with the table's info button). The LIVE button made the toolbar too wide and cut them off; the Units box is also wider now.

## 2026-12-22 (LIVE button and playback bar on the tables)

- **LIVE button on every table's toolbar**, as in the old PcmTuner. It switches the outline of the cell the engine is in (white box) on or off, and a readout beside it says where the engine is ("2800 rpm, 75 kPa"), or "Logger idle". It is greyed out, with a tool tip saying why, on a table that is not engine speed against manifold pressure.
- **A playback bar under the tables** appears whenever a log is loaded: to the start, one frame back, play or pause, one frame forward, to the end, and a slider with the time. The cell moves round the VE table as the log plays, without leaving the table. The same playback is still on the Logger's Monitors page.

## 2026-12-22 (playback in the menu)

- **Logger > Load Log for Playback...** The logger's playback (play, pause, step, to the start or end, a slider, the gauges following it) was only reachable through the Load Log button on the Monitors page. The Logger menu now has it: it opens the Monitors page and asks for the saved log. Described in the Tuner manual.

## 2026-12-22 (name case)

- **The program's name in the header and the About box reads "PcmTuner" / "PcmSuite"**, not in capitals.

## 2026-12-22 (grey out flash)

- **Read ECU and Write Cal are greyed out.** Neither the Tuner nor the Suite can read or write a PCM yet, so the two toolbar buttons and the two File menu items are disabled, and a tool tip says where it is available (the standalone PCM Hammer or PcmSuite; in PcmSuite, "not built in yet"). The Logger menu is unchanged. A host sets `AppIdentity.CanFlash` when it can flash.

## 2026-12-22 (LTFT maximum labels)

- **Fix: the two LTFT Maximum Correction entries of the P01 and P59 libraries were swapped.** The code reads the idle limit first (P01 12212156: 0xD456) and the normal limit second (0xD45A), but the library's "B3806 - LTFT Maximum Correction" signature found the idle cell and its "Idle LTFT Maximum Correction" signature found the normal one. The two signatures now trade places in `p01.json` and `p59.json`. Checked on 12212156, 12208322 and 12221588 (P01) and 12585950, 12587603 and 12592618 (P59); the minimum pair was already right. A definition made from a BIN before this fix has the two maximums the wrong way round.

## 2026-12-22 (credits)

**A Credits page: one page, a section for each module (version 0.6.0)** - Help > Credits...

- Help > Credits... opens one page with a section for each module: **PCM Hammer and PCM Logger** (PCM Hammer's own "Who To Thank For What" page, read from the PCM Hammer sources and not copied, so it stays Antus's text) and **PcmTuner** (our page, now also crediting the logger code it carries). A host with more modules adds a section through `CreditsCatalog.Add`; the PcmSuite shows the same page.
- Links to web addresses on the page (and in the manual) now open in the browser.

## 2026-12-22 (title)

**The program's name is set by its host (version 0.5.2)** - window title, header, About box

- The window title, the header and the About box read the name from `AppIdentity.Name`: "PcmTuner" in the standalone, and the PcmSuite host sets "PcmSuite". The About box also shows the real version and commit, and its text now describes this program (it said "UI shell", "Avalonia 11" and "BIN/XDF read/write active").

## 2026-12-22 (help parts)

**The manual is one window with a tab for each module (version 0.5.1)** - Help > Documentation, F1

- The Help window now has a tab per module: **The Tuner** (our manual) and **The Logger** (PCM Hammer's own logger manual, as shipped with the logger). Each module keeps its own text; a host that carries more modules adds its part through `HelpCatalog.Add` before the window opens. The PcmSuite will add the flasher's part the same way, so its manual is the three modules in one window.
- Fixed: the logger's own Help page looked for its text under the name of PCM Hammer's project and so could not find it here; it now finds it by this assembly's own name.

## 2026-12-22 (manual)

**A new manual for the Tuner and the Logger (version 0.5.0)** - Help > Documentation, F1

- Help > Documentation (or F1) opens a manual written for the screens as they are now, covering the Tuner and the Logger together: opening a BIN and its XDF, editing tables, compare and copy, saving and checksums, definitions, segments, hex view, the Logger, the VE wizard, settings and what to do when something goes wrong. It is `src/PcmSuite.Tuner.UI/Assets/tuner-help.md`, shown with the Logger's own markdown viewer (no web view, so menus and dialogs are never hidden behind it).
- A closing section lists what is not in this version yet (reading and writing a vehicle, S-record and Intel HEX, the log map, putting a saved segment back, the Tire / Gear / VSS wizard, drag and drop), so the manual claims nothing the screens do not do.
- The old `Help/Tuner.html` (written for the earlier screens) is no longer shown; it stays in the repository until the new manual has been read through.

## 2026-12-22 (later)

**The Tuner's screens moved into one UI library (version 0.4.0)** - app shell, all tabs

- New project `src/PcmSuite.Tuner.UI` holds the screens built and tested in the GM version: the main window, tables with heat colouring, 3D surface, Compare workbench, patch, checksum, definition tools, projects, the Live tab pages and the theme. The standalone PcmTuner (`src/PcmSuite.Tuner.Desktop`) is now a thin host around it, and the PcmSuite will use the same library, so both show identical screens.
- Where the screens keep their own files (settings, notes, tags, recent list, live logs) is set by the host through `TunerPaths`; the standalone uses the PcmTuner data folder (`PCMTUNER_DATA` / `PCMTUNER_DOCS` still apply).
- The old screens in `src/PcmSuite.Tuning.Views` are no longer used by the app; they stay for now and have since been removed; the manual, credits, CVN data, profiles and signature libraries moved into the UI library. A BIN passed on the command line opens once the window is up.
- Tested without a vehicle: build, the Tuner's tests (651 pass), and the standalone started with isolated data folders opened a BIN, its tables and the Logger menu.

## 2026-12-22

**The Live tab brought up to PCM Hammer's logger (version 0.3.2)** - tab, Live

- The logger code in the Live tab was refreshed from PCM Hammer `develop`, which Antus has been merging since it was copied. New on the Live tab: play, step and key controls for a loaded log with a time axis in log time, **Save Log** (a recording is kept only when you choose where), the last profile reopened when you connect and a **Recent** list on Parameters, **New Profile**, the **Auxiliary Bus** tab and its tick box, a **Help** tab with the logger manual, keyboard access keys, and the auto-save options.
- Kept from before: one list of ticked values drives the request, the gauges, the strip charts and the recording, and one **Open...** and **Save...** handle a setup (.plz). PCM Hammer's separate dashboard files, its "required by the dashboard" locking of rows and its theme switch are not used, because they contradict that. See `src/PcmSuite.Tuning.Logger/PROVENANCE.md`.
- Tested without a vehicle: the Tuner's tests pass; the Live tab opens with its pages and the Help tab, and a recorded log plays back with the new controls and time axis. Not tested: connecting to a PCM with the refreshed code (bench test with the adapter), Save Log, the Auxiliary Bus tab, or the remembered profile on connect.

## 2026-12-19

**The Live tab: PCM Hammer's logger inside the Tuner (version 0.3.1)** - tab, Live

- The Logger's pages are now in the Tuner, on one **Live** tab: **Configuration**, **Parameters**, **Live Values**, **Debug**, **Dashboard** (gauges), **Monitors** (strip charts, with playback of a recorded log), **Zoom** and **Trouble Codes** (read and, after a confirmation, clear). **Connect**, **Start Logging** and **Record** sit above them. Recordings go to the open project's logs folder (or to *Live logs* in the projects folder when no project is open), so the VE wizard and log map open them.
- It is PCM Hammer's own logger code (PCMLoggerAvalonia), taken into this repository as the project `PcmSuite.Tuning.Logger` (see its PROVENANCE.md), with the Android parts and the logger's own theme switch removed. It never writes a PCM's calibration or program; the one thing it can change in a PCM is erasing stored trouble codes, after you confirm.
- Windows only for now (the adapter layer is Windows-only); elsewhere the tab says so.
- Found on a real OBDX Pro: its J2534 driver is a 32-bit DLL and the Tuner is 64-bit, so Connect now says so instead of "Could not initialize J2534". The adapter's serial (COM) entry works. A 32-bit build for J2534-only adapters is not made yet.
- One list of values drives everything. The values ticked on **Parameters** (or loaded from a profile) decide what is requested from the PCM, what **Live Values** shows, which **Dashboard** gauges and **Monitors** traces exist, and what a recording contains. Playback of a recorded log draws a trace and a gauge for every column in it, and the gauges follow the slider. This departs from PCM Hammer's logger, where the dashboard and the profile were chosen separately.
- One **Open...** and one **Save...** at the top of the Live tab handle a *setup*: a `.plz` file holding the ticked values (with units and Zoom), the gauge layout and the chart tabs. It replaces Open/Save Profile on Parameters and Load/Save Dashboard on Dashboard. A `.LogProfile` (values only) and a TunerPro `.adx` still open, and Save can write a `.LogProfile`. A setup opened before connecting is applied on connect. A gauge you drag stays where you put it when values are ticked or unticked.
- Tested on 2026-12-19 with a real OBDX Pro on a PCM with nothing wired to it (operating system 12212156), serial entry: it connected, listed 199 values, drew the gauges and the strip chart live, showed the bus traffic on Debug, recorded 58 rows to a CSV, and Read Codes answered "No trouble codes". Values were checked only for being sensible on that bench PCM (14.8 V battery, sensors at their open-circuit readings); not compared with a gauge on a running engine. Setup files: saved from the app on that adapter, the app closed and reopened, the file opened offline and applied on connect; the layout and the chart tab came back as saved. Not tested: Clear Codes, dragging a gauge in the running app (covered by a unit test only; the test driver could not drag), opening a .LogProfile or .adx, the J2534 path with a 64-bit driver.

**Find an XDF online (version 0.2.12)** - menu, Definitions

- The saved list is now for websites: Open page in browser, download there, then Pick the downloaded file (starts in Downloads). Direct .xdf links can still be downloaded in one step. This replaces "Open XDF from a web address" below.

**Your XDF folder, XDF downloads and XDF comparison (version 0.2.11)** - menu, Definitions

- **Choose XDF folder...** sets the folder where you keep your XDFs. Open XDF starts there (it used to start in the project folder), auto-detect looks there, and downloads and "Save as my definition" go there. **Show XDF folder** opens it in your file manager.
- **Find an XDF online...** keeps your own list of websites for XDFs. Open one in your browser, download there, then Pick the downloaded file (starts in Downloads) to open it. A link straight to an .xdf file can be downloaded in one step into the XDF folder (a replaced file is kept as .bak). Nothing is contacted until you press a button.
- **Compare two XDF files...** reports what each XDF holds, what only one has, and where they disagree in scaling and table shape, with the header of each file and, with a BIN open, the value each differing equation gives. Copy or save the full report.

## 2026-12-17

**Linux download (version 0.2.10)** - the Releases page

- Each release now carries `PcmTuner-<tag>-linux-x64.tar.gz` beside the Windows zip, built and tested on Linux by GitHub.

## 2026-12-16

**Fixes from a screen-by-screen checkout (version 0.2.9)**

- Searching the table list, or clearing the search, keeps the open table and tabs.
- Scale and Add with one cell selected change that cell only; with nothing selected they change the whole table.
- Importing a definitions CSV no longer adds a second copy of tables whose names start with spaces.
- Underscores in file names show in Recent BINs, the "Compare with" menu item and the edit history.
- Set equal, Across and Down are hidden for single values; trouble-code and flag tables no longer show a "0.00" heading.
- Compare shows the stored values when two cells read the same after rounding.
- Layout: 3D view labels, scrollbar room on the long pages, the definition editor's Description box, the tag badge in the list, and example text that looked like a filled-in value.
- The status line shows its full text in a tooltip; wording and plurals tidied; references to tabs the standalone program does not have removed.
- Release builds no longer show "+changes" after the PCM Hammer commit in About.

**VE wizard accuracy (version 0.2.8)** - menu, Tools, VE wizard

- Fuel trim mode averages both banks. Before, only one bank was used.
- Leaves out open-loop and power-enrichment samples (from the Loop Status and Power Enrichment columns) in fuel trim mode, and says so when the log has neither.
- Warns when the log shows the MAF sensor reading air.
- The shipped VE Tuning log profile now logs loop status and power enrichment. An existing copy in your Profiles folder is not overwritten.

## 2027-01-04

**The release no longer contains PCM Hammer's PCM-side images (version 0.2.7)**

- PCM Hammer's `PcmLibrary` project embeds the 12 files in its `SlaveLibrary` folder into the DLL, so releases up to v0.2.6 carried them although the Tuner never uses them.
- The release workflow now deletes them from its checkout before building, and fails if any PCM-side file is in the output. A build you make yourself from a full PCM Hammer checkout still includes them: do not pass such a build on.

## 2027-01-03

**Log tuning: better column guesses, clearer menu names, a how-to**

- The VE wizard and Log map match column names by whole words and never pick a target or commanded column. Before, a Logger CSV with no wideband had the *Target A/F* column taken as the measurement and *Injector PWM* as the coolant ("ect" inside "Injector").
- Tools menu: "VE wizard (correct from a log)" and "Log map (view only)".
- Manual: new "Tuning from a log" section; the Live trace section says the button stays off in the standalone program.

## 2027-01-02

**Third-party notices, light-theme warning colours, version 0.2.5**

- `THIRD-PARTY-NOTICES.txt` (repo root and inside the release zip): copyright lines and licence texts for the MIT and BSD components the program ships with, the Inter font's licence, and the .NET runtime pointer. The release workflow copies it into the zip.
- The orange "Not stock" / "MODIFIED" text and the red error text use theme-aware brushes (`WarnText`, `ErrText`): darker on the light theme, where the old pale orange was hard to read; unchanged on the dark theme.
- About page version 0.2.5.

## 2027-01-01

**Toolbar groups**

- The buttons above a table are separated by thin dividers into groups: view (Pin, Tag, Copy, 3D, Live), edit tools (Set equal ... Smooth), Scale and Add, and History and Definition. Tools that don't apply to an on/off table hide with their divider.

## 2026-12-31

**Empty editor screen**

- "Choose a table" now has a grid icon above it and a tip about pinning tables, instead of bare text in a blank pane.

## 2026-12-30

**Colour legend and self-opening search results**

- A colour scale under the axis caption shows the table's lowest and highest value with the ramp between them (`HeatLegend`). Hidden for on/off tables and when every value is the same.
- Searching or filtering the parameter list opens the matching folders, so the tables show without clicking through three levels (the tree items now bind `IsExpanded`; `FilterNode` already marked the folders open).

## 2026-12-29

**Table view polish**

- Axis caption under the table name: "Down: RPM   Across: Grams/cyl   Values: Deg SA", from the definition's axis and value units (`ValueEditorViewModel.AxisCaption`). Hidden when the definition names none.
- Heat colours are a little softer, and each cell's text is black or white by whichever has the higher contrast against its colour (was a fixed brightness cut-off that left white on yellow-greens).
- The parameter list can be widened or narrowed by dragging the divider beside it (`TreeSplitter`); the width is kept for the session. Long names no longer need to be cut off.

## 2026-12-28

**No PcmSuite names left in what the user sees or finds on disk**

- Folders: `Documents\PcmTuner Projects`, `Documents\PcmTuner Saves`, `Documents\PcmTuner\Profiles` and `%APPDATA%\PcmTuner` (settings, notes, crash logs, catalogue cache). `LegacyFolders.Migrate()` runs at start-up: it moves each old "PcmSuite ..." folder to its new name when the new one does not exist yet (nothing is merged or overwritten) and rewrites the old paths kept in `settings.json` and `projects-folder.txt`, so recent BINs and the last project still open. A folder that cannot be moved is left alone. Tested in `LegacyFoldersTests`.
- Environment variables for test programs are `PCMTUNER_DATA`, `PCMTUNER_DOCS`, `PCMTUNER_THEME` and `PCMTUNER_NO_LEARN` (were `PCMSUITE_...`).
- Segment fragment sidecars are written as "PcmTuner segment fragment"; files written as "PcmSuite segment fragment" are still read.
- The manual, credits page, README, testers' guide and a few on-screen texts no longer name PcmSuite. Code project and namespace names (`PcmSuite.*`) are unchanged.
- Old crash logs (for example "PcmSuiteTuner crash log") move with the folder and are still listed on the Logs tab.

## 2026-12-27

**The standalone program is called PcmTuner**

- The release zip is `PcmTuner-<version>-win-x64.zip` and the program in it is `PcmTuner.exe`. The standalone Tuner is not part of PcmSuite, so its program, the Logs and About pages, the README and the manual use the PcmTuner name.
- The library inside is `PcmTunerApp.dll` (`AssemblyName` in `PcmSuite.Tuner.Desktop.csproj`). The release workflow renames the launcher from `PcmTunerApp.exe` to `PcmTuner.exe` after publishing; the launcher finds its library by an embedded path, so the rename is safe.
- Why not name the library `PcmTuner.dll`: Webroot SecureAnywhere removed that exact file name (and called it a threat) wherever it appeared, on the build machine and after unzipping. The same code under another name was left alone. The GitHub-built v0.2.1 zip has that file; use v0.2.2 or later.
- The version on the About page comes from `PcmTunerVersion` in `build/BuildInfo.targets` and had stayed at 0.2.0 through v0.2.2. It now reads 0.2.3; raise it in the commit before each tag.
- Testers' guide: the SmartScreen "Run anyway" step and what to do if security software removes a file.

## 2026-12-26

**Softer light theme: grey borders with a blue hover, darker text**

- Light theme: borders are mid-grey (`#8A8A8A`, buttons `#ADADAD`) and buttons, drop-downs and text boxes get a blue border on hover or press, like PCM Hammer 2. Tab and menu labels are black; secondary, tertiary and placeholder text are darker.
- Dimmed text (opacity 0.5 to 0.85 in the views) is raised to 0.8 to 0.92 so it stays readable.
- Dark theme: lighter borders (`#C8C8C8`) and white text. Set in `src/PcmSuite.Tuner.Desktop/App.axaml`.
- Checked in light mode on the main window, a heat-map table and the File menu.

## 2026-12-25

**Icons on the main buttons, coloured status messages, a tidier narrow header**

- Open BIN, Save As and Pin have small icons like the menus (they dim with a disabled button).
- The status bar shows errors in red (failed, could not, not saved, do not flash, not valid) and warnings in amber (warning, review before use); plain messages keep the normal colour. `StatusSeverity`, tested in `StatusSeverityTests`.
- In a window narrower than 900 pixels the header shows the BIN's name on its own instead of squeezing the definition's name beside it.
- Checked in light and dark, and at the smallest window size.

## 2026-12-24

**Tidier table toolbar and an empty state**

- The buttons above a table are grouped (table actions, cell tools, scale and add, history and definition) and wrap between groups, so a group is never split across two lines.
- With no table chosen, the editor says what to do instead of showing a blank panel.

## 2026-12-23

**More table tools** (from a look at LibreTune's table editor)

- Buttons for **Set equal**, **Across**, **Down** (each selected row or column blended between its ends) and **Add** (an amount added to the selection, or the whole table when one cell is selected). Each is one undo step. Tests: `TableToolsTests`.

## 2026-12-22

**More interface polish**

- The save check's red page no longer repeats the reason twice; the new-project page no longer says the Flash tab is next (the stand-alone Tuner has none); the VE wizard no longer warns about a log's missing times before any log is loaded.
- Checked on screen: the red STOP page (made by patching the operating system area from an S-record), Projects, New project and the VE wizard.

## 2026-12-21

**Light and dark look checked**

- The tables, menus, definition check, hex view, segment swap, segment files, compare workbench and patch screens were looked at in both themes; no further layout fixes were needed.
- The selected cell's border is black in the light theme (white on a light page was invisible).
- `PCMTUNER_THEME=light` or `dark` (environment variable) overrides the Windows theme when the Tuner starts, for checking both looks.

## 2026-12-20

**Interface polish**

- Menu icons are coloured by menu (File blue, Definitions green, Tools amber, Records violet, Checks teal); Check definition has its own shield icon.
- Table colours use a softer six-colour ramp (blue, teal, green, yellow, orange, red) in place of the fully saturated hue sweep; a table whose values are all equal is a calm grey. On/off tables keep their grey and green scheme.
- Cell values are centred vertically. The parameter tree no longer scrolls sideways: long names are trimmed with an ellipsis (the full name is the tooltip), so the expand arrows are never cut off.

## 2026-12-19

**Saves cannot go into the catalogue** - `SaveLocation.cs`

- Every save picker's result is checked: a path inside a clone of the Tuning Files archive (its `build_catalog.py`, or `metadata.yaml` beside a `files` folder) or the Tuner's own catalogue cache is refused with a message, and nothing is written. `Save As` also checks, as a second guard.
- Outside a project, Save As starts in `PcmSuite Tuner Saves` (under Documents), not in the last folder used. Tests: `SaveLocationTests`.

## 2026-12-18

**Send to Flash is PcmSuite only** - `TuneViewModel.FlashAvailable`

- The stand-alone Tuner never talks to a PCM, so it no longer shows Send to Flash (menu and button). The full PcmSuite sets `FlashAvailable` on its host, and then the button appears for a valid file the save check did not stop.
- The checks and the do-not-flash warning are unchanged and still shown.

## 2026-12-17 (save review)

**Check before saving** - `Save As`, `SaveReview.cs`

- Compares the edited BIN with the BIN as opened before the file is written. STOP (file saved and marked do not flash, never offered to the Flash tab in PcmSuite, change log notes it): invalid checksums, operating system code changed (P01/P59, outside 0x4000-0x1FFFF), size changed, an edited table that the code of the BIN reads somewhere else.
- REVIEW (must tick that it was read): bytes outside every table, identity block edited, a table's maximum more than 3x or newly negative, edited tables the code check could not confirm or no signature library for this size, operating system segment differs from GM.
- Local only: no catalogue contact. Tests: `SaveReviewTests`.

## 2026-12-17 (wider library)

**Wider P59 signature library** - `src/PcmSuite.Tuner.UI/Data/Signatures/p59.json`

- Learned from ten OSs instead of three (1,267 signatures, up from 1,161). On the more distant OSs about 200 more tables per BIN are placed (12593058 66% to 77%, 12592618 66% to 77%).
- Where the shipped library and one built without that OS both place a table, they agree on about 99.5% of them. The disagreements favour the new library (the old one landed on 0xFFFF/0x0000 or in the code area).
- The new placements are derived, not verified: review the Check dialog's moved list before applying it. P01 is unchanged.

## 2026-12-16

**Save edits into an XDF file** - `Tune > Definitions > Save edits into an XDF file...`

- Writes the changes made to the definitions (bulk edit, definition check, the definition editor) into a copy of the XDF they were read from: name,
  description, address, axis addresses (including per-row addresses), sign, byte order, units, decimals, equations, size in bits, rows and columns
  (with the axis headings that go with them: a heading that already matches is left as it is, a changed one has only its value replaced, extra ones are
  added and surplus ones removed) and a flag's bit mask. So a definition moved to another OS, or corrected or resized by hand, can be kept as that OS's XDF.
- Only the text that changes is changed: every other byte of the file (patches, plugin settings, links, descriptions, layout) stays as it was.
  Checked on the 12587603 and 12212156 XDFs: with no edits the file comes out identical, and after a shift the files differ only in address values.
- The patched file is read back and compared with what was asked for before it replaces anything. A table that would not read back as made is
  left out and reported, not allowed to lose the rest. Choosing the original file's own name replaces it, and the old file is kept as `.bak`.
- Changes that cannot be written (rows or columns without as many new headings, a constant given rows, an equation that points at another table,
  tables added or removed) are listed after saving, not dropped silently; `Save as my definition` keeps those.

## 2026-12-15 (later)

**Check definition against this BIN** - `Tune > Definitions > Check definition against this BIN...`

- The code of a PCM loads each table's address, and the seeker's signature libraries say how to find that code, so the address the code holds is
  evidence of where a table really is. The check compares every table of the loaded definition with it: *confirmed*, *somewhere else* (same name
  and shape, different address), or *cannot be checked* (no signature speaks about it).
- When many tables are off by one distance it says so, which is what a variant OS looks like. On the 12587603 and 12212156 sample BINs a
  definition moved by +0x20 was found as 1,100+ tables each 0x20 away.
- *Move N tables* sets those addresses to the code's in this session's copy (one step, `Undo definition change` takes it back; the XDF that was
  opened is not changed). Tables the code puts at another size are listed as notes and never moved.
- A table's axes stored in the BIN move to the addresses the code gives for them, and a table whose data is right but whose axis is elsewhere is
  listed as "axes only"; an axis the code says nothing about stays.
- Checked end to end with the 12587603 XDF against six other 1 MiB P59 OSs (12587604, 12585950, 12579405, 12593058, 12606960, 12592618): the check
  found 320 to 843 tables elsewhere in each, `Save edits into an XDF file` wrote them out, and checking the saved XDF again left none elsewhere.
  Tables no signature speaks about (about 300 to 700 of 1,439) stay at their old addresses and are still unverified.

## 2026-12-15

**Export definitions to CSV** - `Tune > Definitions > Export definitions to CSV...`

- Saves every table and value of the loaded definition (name, address, size, rows, columns, signed, byte order, units, equation, decimals,
  bit mask, category, axis units, description) as CSV with a header row, for a spreadsheet.
- The file imports back with `Import definitions from CSV...` unchanged (a 1,286-entry XDF was checked). Column-major order and the
  output type are not in the CSV, so they are not carried through.

## 2026-12-14 (CSV import)

**Import definitions from a delimited text file** - `Tune > Definitions > Import definitions from CSV...`

- Like TunerPro's "Import XDF from delimited text": one table or value per line, comma, tab, semicolon or pipe separated, with quotes
  protecting a delimiter inside a cell. Either the first line names the columns, or you give the field in each column in order.
- Fields: Name and Address (needed), then Description, Bits (8, 16 or 32), Rows, Columns, Signed, LowByteFirst, Units, Equation, Decimals,
  BitMask (makes a flag), Category, XUnits, YUnits. TunerPro's own spellings (SizeInBits, RowCount, LSBFirst, ...) are accepted too.
  Addresses are decimal, or hex with `0x` or `$`.
- Added to this session's definition only; `Save as my definition` keeps them and `Undo definition change` removes them. A name the
  definition already has is left as it is. Open tables are closed when it is applied.
- A line that cannot be used (no address, size not 8/16/32, an equation that does not work, past the end of the BIN, a repeated name) is
  skipped and reported; a file with no Name or no Address column is refused.

## 2026-12-14 (bulk edit)

**Bulk edit the definition** - `Tune > Definitions > Bulk edit...` and `Undo definition change`

- Like TunerPro's "XDF Item Bulk Editor": three optional changes applied to every table and value in the definition at once.
  *Sign* makes them all signed or all unsigned; *Byte order* makes the values and the axes stored in the BIN low byte first or high byte first;
  *Move every address* shifts every address by a whole number (decimal or `0x` hex, negative allowed) - the way to move an XDF to a variant
  whose tables sit a fixed distance away.
- Only this session's copy changes. The XDF you opened is never touched; `Save as my definition` keeps the result, `Undo definition change` takes it back.
- A shift that would put any table, axis or row address outside the BIN is refused, naming the table, and nothing is changed.
- Open tables are closed when it is applied, because they point at the definitions being replaced.

## 2026-12-14 (parity fixes)

- **Metric and imperial copies of one item** (same title and address, different `vislevel`, as in the 12212156 XDF) are both kept. The copy
  that was always shown keeps its name; the other is named by its units, e.g. `H0108 - ETC Speed Govern Threshold (MPH)`.
- **Output type 2 shows a whole number**, cut off rather than rounded, as TunerPro does. An item with no output type shows its decimal places.

## 2026-12-14 (later)

**S-record and Intel HEX files** - `Tune > File > Import BIN from S-record or Intel HEX...` and `Patch BIN from S-record or Intel HEX...`

- Intel HEX files (.hex, .ihx) are accepted wherever an S-record is: data lines, extended segment and linear addresses, and the end-of-file
  line, with every line's checksum checked. The format is told by the file's first character (`:`), not its extension.

**S-record files**

- Reads Motorola S-record files (S19, S28, S37: S1, S2 and S3 data lines). Every line's checksum and length are checked, and a file with
  a bad line is refused as a whole, with the line number in the message, rather than read part-way.
- *Import* turns the file into a BIN (addresses the file does not mention are FF, as in erased flash; the image is 256 KiB, 512 KiB, 1 MiB,
  2 MiB or 4 MiB, whichever is the smallest that holds it), asks where to save it, and opens it.
- *Patch* writes the file's data into the open BIN in memory. It is one step, taken back by `Undo segment swap`; nothing is saved until
  Save As, which corrects the checksums. A file that reaches past the end of the BIN changes nothing.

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
