# Testing the PCM Tuner (prototype)

Thank you for trying this. It is a prototype built by one person, so please expect rough edges.

## What this is

The standalone Tuner opens a BIN with its XDF, lets you edit tables, compare BINs, and **Save As** a new file with the checksums corrected.
It has no kernels and no flashing, so it **cannot write a PCM's calibration or program**. The **Live** tab (PCM Hammer's logger, Windows only for now) *reads*
values and trouble codes from a PCM through your adapter and records them. The one thing it can change in a PCM is **Clear Codes**, which erases stored
trouble codes after you confirm. Everything else works on files and never touches a vehicle.

## The one safety rule

A file this program saves is a suggestion. If you flash one with PCM Hammer or any other tool, that is your decision and your risk.
Keep your original read, use a stable power supply, and only flash a file that Save As reported as valid. The checksum fixing has been
tested on real P01 files; P59 uses the same code but has had much less testing.

Save As now **checks the file first** and shows a review page. A *Stop* result (the checksums are not valid, the size changed, the operating
system code changed, or you edited a table the code reads elsewhere) means the file must not be flashed. A *Review* result lists what to look at
(bytes outside any table, a table's maximum more than tripled, a table the Tuner could not confirm). Read it before you use the file.
Table positions in a BIN without its own XDF are **derived from other BINs, not verified**: check them against a known-good source.

## Starting

1. **Windows:** unzip into a new empty folder and run `PcmTuner.exe`. (Linux is below.)
   - **Windows may stop it with a blue "Windows protected your PC" box.** The program is not code-signed, so Windows does this to any new
     download. Click **More info**, then **Run anyway**.
   - **Security software may react to it too** (Webroot has called one of its files a threat). The program is open source and the zip is built
     by GitHub from this repository's code, but it is new and unsigned. If your software removes a file (usually `PcmTunerApp.dll`) or blocks the
     program, tell us which software and what it said, and allow the folder you unzipped into. Please do not turn your protection off.
   - **Linux (64-bit x86):** extract with `tar -xzf PcmTuner-<version>-linux-x64.tar.gz`, then run `./PcmTuner/PcmTuner`. .NET is included.
     A desktop system normally has the rest; if the Help page shows as plain text or stays blank, install WebKitGTK
     (`libwebkit2gtk-4.1-0` on Debian and Ubuntu), or use **Open in your browser**. **In a virtual machine** (seen with VMware) the Help page can be a blank
     box although the rest of the program works; it shows on a real PC, and **Open in your browser** works either way. The Linux build has
     had little hands-on use, so please say which distribution you tried it on.
2. Use the **File** menu: **Projects...** to make a project for a vehicle, or **Add BIN...** (or the **Open BIN...** button) to open one.
3. Put your XDFs in `Documents\PcmTuner Projects\XDFs`. The Tuner picks the one whose file name carries the BIN's operating system number.
   **Use unprotected XDFs.** Some XDFs (including many downloaded for TunerPro) are protected: the author has scrambled the file, so only TunerPro can
   open it, and this program says it cannot. The BIN still opens without tables, but you need an unprotected copy of that XDF to edit it.
4. Optional: put other BINs (factory files, a friend's tune) in `Documents\PcmTuner Projects\Reference BINs`.

Your files are never uploaded or sent anywhere. The only use of the internet is the optional **From the catalogue...** list in the segment swap
page, which is **off until you agree** and only downloads public files (nothing about your BIN or you is sent). A link in Help or Credits
opens your web browser only if you click it.

## What to try (and what we most want to hear about)

- Open a BIN that has an XDF, and one that does not (it should still open for the hex view).
- Edit a table, undo it, save with **Save As**, read the review page, and check that the result is reported valid. Try the table tools
  (**Set equal**, **Across**, **Down**, **Add**, **Interpolate**, **Smooth**).
- Look at the light and dark looks (they follow the Windows setting) and a small window: does anything look cramped, faint or cut off?
- **Compare with BIN...**, the **compare workbench**, and copying a table from one BIN into another (with undo).
- With a Logger CSV log from a real drive: the **log map** and the **VE wizard**. These have never been tried on a real vehicle log, so
  this is the most useful test. Do the suggested corrections look sensible for your engine? (A log from a real drive, with the engine running,
  is the most valuable thing you can send us: say which BIN it was recorded against.)
- **Edit definition...** (right-click a table in the list, or the Definition... button above an open table) and **New table...**: change an address,
  size or scaling and watch the preview. Then **Save as my definition**, reopen the BIN, and check that the top bar names your definition.
- **Find tables from a similar BIN...** on a BIN that has no XDF, with a similar BIN that does. The page suggests references from your other BINs;
  pick one, read the list, add the tables and open a few: do the numbers look believable? This has only been measured on one pair of operating
  systems, so results on other families (P59, other P01 OS versions, trucks and cars) are very welcome, good or bad.
- **Definitions > Choose XDF folder...** (pick the folder where your XDFs live), then **Open XDF...**: it should start in that folder.
  **Find an XDF online...** keeps a list of websites to browse; **Compare two XDF files...** lists what two XDFs share and where they disagree.
- **Live tab (Windows, needs an adapter and a PCM).** Open the **Live** tab. With the ignition on, **Connect** (it finds a serial adapter by itself, or use
  **Configuration > Select OBD2 Device...**): the status line should name the PCM's operating system. **Parameters** lists what the PCM can report; **Start Logging**
  fills **Live Values**, the **Dashboard** gauges and the **Monitors** chart, and **Debug** shows the bus traffic. **Record** then **Stop Recording** saves a
  `PcmLog_<date>.csv` in the open project's `logs` folder (**Monitors > Load Log...** plays it back, and the VE wizard and log map open it). **Trouble Codes > Read Codes**
  lists the codes (**Clear Codes...** erases them after a confirmation: do not press it unless you mean to). Please say which adapter and PCM you used, and whether the
  values looked right against another gauge. A J2534 driver that is 32-bit cannot be used by this 64-bit program and Connect says so; use the adapter's serial (COM)
  entry instead, and tell us if yours has only a J2534 driver.
- Anything that looks wrong, confusing, slow or ugly.

## Reporting a problem

Open the **Logs** tab and press **Copy build details for a bug report**, then paste it into your message and say what you were doing.
If the program closed by itself, the same tab lists a crash log: pick the newest, press **Copy log**, and paste it too. A crash log can include
file paths (so your user name), but never the contents of your BIN files.

## Where things are kept

- Projects, XDFs and Reference BINs: `Documents\PcmTuner Projects` (the XDF folder can be moved: Definitions, Choose XDF folder)
- BINs saved outside a project: `Documents\PcmTuner Saves` (Save As will not write into a Tuning Files catalogue clone)
- Settings and crash logs: `%APPDATA%\PcmTuner` (on Linux, `~/.config/PcmTuner`)

To remove the program, delete its folder. Your projects stay where they are.
