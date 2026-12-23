# How the pieces fit

Three modules, three libraries, one place for the screens.

| Module | What it does | State |
|---|---|---|
| **Hammer** (flasher) | reads and writes the PCM | waits on the PCM Hammer rewrite |
| **Logger** | live values, recording, trouble codes, playback | built into the Tuner as a copy (`PcmSuite.Tuning.Logger`) until the rewrite lands |
| **Tuner** | edits BINs and XDFs, seeker, checksums, VE wizard | this repo |

## Rules

1. **The three libraries stay separate.** Each module has its own engine library. None of them is merged into another.
2. **Screens are built once.** Each module's screens live in a UI library, and every program that needs them hosts that library. A screen is never copied into a program. The Tuner's is `src/PcmSuite.Tuner.UI`; the standalone `PcmTunerApp` and the PcmSuite app are thin hosts over it. The Hammer screens will be built the same way, and so will the Logger's when the Logger is its own library again.
3. **Dependencies run one way:** engine library, then UI library, then host. A UI library may use another module's engine or UI (the Tuner's Live tab hosts the Logger). The Logger never references the Tuner, and the Hammer never references either.
4. **Merging happens in the host.** On the desktop the PcmSuite window shows all three modules (Hammer, Logger and Tuner screens together). The standalone programs show one each.

## The phone

The Logger has a touch layout for phones (tabs along the bottom). The phone app references the Logger library only. Nobody runs the Tuner on a phone, so nothing in the Tuner may be needed by the Logger. Rule 3 is what keeps that true: if the Logger ever needed a Tuner type, the phone app would break.

## How a change reaches the Suite

The Suite repo holds this repo as a submodule (`extern/PcmTuner`), pinned to one commit. It builds the Tuner UI library from that commit, with no copy of the screens. A merged change reaches the Suite only when the pin is moved (a one-line PR in the Suite repo), and the Suite's next build then has the new screens. No Suite code changes for a UI change.

## Still to do

- Build the Hammer screens as a UI library, once the PCM Hammer rewrite lands. The Suite adds them with `HelpCatalog.Add` and `CreditsCatalog.Add`.
- Fold the copied Logger back into a shared Logger library, so the Tuner and the phone app use the same one.
