# How the pieces fit

Three modules, three libraries, one place for the screens, and one shared layer under all of them.

| Module | What it does | State |
|---|---|---|
| **Hammer** (flasher) | reads and writes the PCM | waits on the PCM Hammer rewrite |
| **Logger** | live values, recording, trouble codes, playback | built into the Tuner as a copy (`PcmSuite.Tuning.Logger`) until the rewrite lands |
| **Tuner** | edits BINs and XDFs, seeker, checksums, VE wizard | this repo |

## The layers

```
host        PcmTuner     PcmLogger     PcmHammer     PcmSuite      thin apps: start Avalonia, pick modules
              |            |             |             |
module UI   Tuner UI --> Logger UI     Hammer UI    (any of them)  each module's screens, menus and help
              |            |             |
base UI     PcmSuite.Base.UI                                        the shell every program shares
              |
engine      Tuner engine   Logger engine   Hammer engine            one library per module, kept separate
```

The Tuner UI sits on the Logger UI, so the Tuner gets the Logger's pieces (the Live tab, and Device Connection and Settings once they move) from the Logger and never has its own copy. The Logger and Hammer UIs sit on the Base UI. Nothing in the Base UI knows about tables, logging or flashing.

**Base UI** (`src/PcmSuite.Base.UI`) is what Hammer, Logger, Tuner and the Suite all need: the look (theme and styles), the icon, the program's name (`AppIdentity`), and the plain dialogs. **Styles** are brush sets: Ignition (the default, the Dark and Light dictionaries in `Styles/AppTheme.axaml`) and Classic (`Styles/Themes/ClassicDark.axaml` and `ClassicLight.axaml`). A style changes colours and surfaces only, never the layout, and a key it leaves out keeps the Ignition value. A new style is a pair of files plus an entry in `ThemeSettings.Styles`; controls that draw their own colours ask `ThemeSettings.IsDark`. It must stay free of Tuner and Logger code, and it must stay phone-safe, so desktop-only window chrome does not go in the part the phone app shares.

**Settings and the Configuration menu** are shared. The Base provides the frame and the common sections (the device connection, the theme and style). Each module adds its own sections: the Logger adds the log folder, which pages show, auto-start and auto-save; Hammer will add its flasher options. A program shows the sections of the modules it hosts.

## Rules

1. **The three libraries stay separate.** Each module has its own engine library. None of them is merged into another.
2. **Screens are built once.** Each module's screens live in a UI library, and every program that needs them hosts that library. A screen is never copied into a program. The Tuner's is `src/PcmSuite.Tuner.UI`; the standalone `PcmTunerApp` and the PcmSuite app are thin hosts over it. The Hammer screens will be built the same way, and so will the Logger's when the Logger is its own library again. What every program shares lives once in the Base UI.
3. **Dependencies run one way:** engine library, then Base UI, then module UI, then host. A UI library may use another module's engine or UI (the Tuner's Live tab hosts the Logger). The Logger never references the Tuner, and the Hammer never references either. The Base UI references none of them.
4. **Merging happens in the host.** On the desktop the PcmSuite window shows all three modules (Hammer, Logger and Tuner screens together). The standalone programs show one each.

## The phone

The Logger has a touch layout for phones (tabs along the bottom). The phone app references the Logger library only. Nobody runs the Tuner on a phone, so nothing in the Tuner may be needed by the Logger. Rule 3 is what keeps that true: if the Logger ever needed a Tuner type, the phone app would break.

## How a change reaches the Suite

The Suite repo holds this repo as a submodule (`extern/PcmTuner`), pinned to one commit. It builds the Tuner UI library from that commit, with no copy of the screens. A merged change reaches the Suite only when the pin is moved (a one-line PR in the Suite repo), and the Suite's next build then has the new screens. No Suite code changes for a UI change. (The one exception so far is the move into the Base UI, which renamed the theme file and `AppIdentity`'s namespace; the Suite's `App.axaml` and `App.axaml.cs` changed in the same bump.)

## Moving the shared pieces into the Base UI

Done in steps that each build on their own, with no change in behaviour:

1. **Done:** the Base UI exists, with the icon and header image, the theme and styles (`Styles/AppTheme.axaml`, which a host includes from its `App.axaml`), `AppIdentity`, and the plain dialogs (info, prompt, confirm, unsaved changes).
2. **Done:** Help and Credits. `MarkdownView`, the Help and Credits windows, their catalogues and `SimpleHtml` live in the Base UI, and the catalogues start empty. Each module registers its own part (`TunerHelpAndCredits.Register()` for the Tuner, the Logger and PCM Hammer's credits), so no part is built in. The Logger now references the Base UI.
3. **Done:** the data folder (`AppFolders`) and the theme setting (`ThemeSettings`) live in the Base UI.
4. **Done:** Device Connection. The picker (`DeviceSelectDialog`) lives in the Base UI. It draws the choices and reports what happened; what it needs from the device layer comes from the module through `IDeviceProbe` (the device types, the purchase link, opening a port for Auto Detect and Test). The Logger implements it as `LoggerDeviceProbe`, so the Base knows nothing of PCM Hammer's device types, and the Hammer can supply its own probe later. The Logger still lists the ports and keeps the saved choice.
5. **Done:** Settings built from sections. `SettingsPage` shows `SettingsSection` boxes in order: the Base supplies Device (order 10) and Appearance (20), the Logger declares Paths, View, Options and the auxiliary device in its own XAML, and the Tuner registers Folders and Online catalogue through `SettingsCatalog`. The Tuner's `SettingsWindow` is gone; View > Theme... and Tools > Options... open the Settings page.
6. The header and menu bar as a shared shell with slots, so each module adds its menus. This is the largest step, because today they are part of the Tuner's main window. Split in small parts: **6a done:** the menu bar (`ShellMenu`) with slots for the File, Edit, View, Configuration, Tools and Help items, the module menus and the panel items; the Tuner fills them. **6b done:** Credits and About are top-level items owned by the Base (`ShellMenu.CreditsCommand`, `AboutCommand`). 6c: the Flasher slot, once the Hammer rewrite lands. **6d done:** the header (`ShellHeader`: logo, program name and kind from `AppIdentity`, dragging, minimize/maximize/close, and a middle and a right slot that a program fills). **6e done:** the Logger menu and the glue that hosts the Logger's screen (showing a page by name, the Device Connection dialog, Load Log for Playback) live in the Logger library as `LoggerHost`, so the Tuner and a standalone PcmLogger use the same one; `ShellMenu` keeps its module-menu slot in step when a host adds a menu after load. No logging code changed. **6f done:** the standalone **PcmLogger** (`src/PcmSuite.Logger.Desktop`, `PcmLoggerApp.exe`) is a thin host over `LoggerHost`: the Base header and menu bar around the Logger's own screen, with no Tuner menu, calibration chips or toolbar, its own settings folder, and Classic as its default style. `LoggerHelpAndCredits` registers the Logger's manual and PCM Hammer's credits for every host. The Tuner and Suite are unchanged. **6g started:** the Hammer UI library (`src/PcmSuite.Hammer.UI`, `HammerHost`) and a standalone **PcmHammer** (`src/PcmSuite.Hammer.Desktop`, `PcmHammerApp.exe`): our screens in the Base frame over PCM Hammer's flasher view-model, which stays unchanged and is referenced. Device selection (the Base picker, with `HammerDeviceProbe`) and the flasher's options (a Settings box) are the Base's; `FlasherBridge` hands the chosen device to PCM Hammer's view-model through three private members, a stop-gap until the code shares a repository. The operation dialogs are still PCM Hammer's and move to the Base one at a time. They build from their own solution, `PcmHammer.sln`, not `PcmTuner.sln`: PCM Hammer's flasher is Windows-only and has an Android target the CI machines cannot build. **6c done:** the Flasher slot in the Suite: `ModulePages` (a host registers a page and menu), and `DeviceArbiter` so the Logger and the Flasher take the one adapter in turns. The standalone Tuner is unchanged. **Connection library, part 1 done:** `src/PcmSuite.Connection` holds the device lists, driver check, `DeviceOpener` and the one picker probe (`PcmDeviceProbe`) that the Logger and the Flasher both use; the Logger and Hammer UI reference it instead of the Windows device libraries. **Part 2 done:** the Logger's default-port choice and auxiliary-bus open go through it, and `DeviceArbiter` lives in it.

## Still to do

- Build the Hammer screens as a UI library on the Base UI, once the PCM Hammer rewrite lands. The Suite adds them with `HelpCatalog.Add` and `CreditsCatalog.Add`.
- Fold the copied Logger back into a shared Logger library, so the Tuner and the phone app use the same one.
- Steps 2 to 6 above.
