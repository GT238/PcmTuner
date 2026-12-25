# The Tuner and the Logger

This program edits the calibration inside a BIN file, reads values from a PCM while the engine runs, and lets you use those readings to correct tables. It works on files. Nothing you do in the Tuner changes a PCM: the Tuner changes a file, and you take the saved file to whatever you flash with. The one thing the Logger can change in a PCM is to erase stored trouble codes, and only after you confirm.

- [Getting started](#getting-started)
- [The screen](#the-screen)
- [Projects](#projects)
- [Opening a BIN and its XDF](#opening-a-bin-and-its-xdf)
- [Editing a table](#editing-a-table)
- [Undo, redo and the change history](#undo-redo-and-the-change-history)
- [Favorites, tags and notes](#favorites-tags-and-notes)
- [Compare](#compare)
- [Saving and checksums](#saving-and-checksums)
- [Definitions](#definitions)
- [Segments](#segments)
- [Hex view](#hex-view)
- [Records and export](#records-and-export)
- [The Logger](#the-logger)
- [Tuning from a log: the VE wizard](#tuning-from-a-log-the-ve-wizard)
- [Settings](#settings)
- [When something goes wrong](#when-something-goes-wrong)
- [Not available yet](#not-available-yet)

## Getting started

1. Press **OPEN** (or Ctrl+O, or **File > Open Calibration...**) and pick a BIN. A BIN you pass on the command line, or open with "Open with" from Explorer, opens the same way.
2. The Tuner reads the part numbers inside the BIN and looks for the matching XDF by itself. The top bar shows the BIN, its OS number and its controller.
3. Pick a table in the **Calibration Navigator** on the left. It opens in the editor.
4. Edit it, then press **SAVE** (or File > Save As...). The Tuner corrects the checksums and checks the result before it writes the file.

## The screen

- **Top bar**: the open BIN, its OS number, its controller, the VIN stored in the BIN, the project, and the connection state of the Logger.
- **Menus**: File, Edit, View, Tuner, Logger, Tools, Output Log, Change History and Help.
- **Toolbar**: OPEN, SAVE, UNDO, REDO, COMPARE, DIFF REPORT and FAVORITE.
- **Calibration Navigator** (left): every table, value and flag in the XDF, in the groups the XDF uses. The search box filters by name, and the tag box filters by tag. The **Favorites** tab lists your favorites. The divider between the navigator and the editor can be dragged.
- **Editor** (right): the open table, with its tools above it. Several tables can be open at once, each in its own tab.
- **Output Log** and **Change History** are panels at the bottom. The Output Log tells you what the Tuner did and why. Read it when something does not do what you expected.

## Projects

A project is one folder per vehicle, inside your projects folder. It holds the BINs you read, the tunes you save, your logs, your notes and a record of every change.

- **File > Projects...** lists your projects, opens one or makes a new one. A new project asks how the tune starts: from a BIN you already have (it is copied in as the base), or later.
- **Add BIN to Project...** copies a BIN into the open project.
- **Open Current Project Folder** shows it in your file manager.
- **Reference BINs Folder** opens a shared folder for BINs you compare against, such as a factory file or a read from another car. Compare opens in that folder when it holds any BINs.

The projects folder and the XDF folder are chosen on the Settings page (see [Settings](#settings)).

## Opening a BIN and its XDF

The XDF says where each table is in the BIN and how to scale it. When you open a BIN the Tuner finds the XDF itself, in this order: an XDF with the BIN's OS number beside the BIN or in your XDF library, then a single XDF next to the BIN, then the signature libraries the Tuner ships. The Output Log says which one it used.

- **File > Open BIN with XDF...** opens a BIN and lets you pick the XDF yourself.
- **File > Load XDF for Open BIN...** picks a different XDF for the BIN that is already open. A readable XDF you choose is copied into your XDF library.
- A BIN with **no XDF** still opens, with no tables. You can look at its bytes in the hex view, check its checksums and copy segments. Choosing an XDF later keeps what you did.
- **Protected XDFs.** Some XDFs (often named "Operating System ..." or "OS...") are protected by their author and are not readable text. Only TunerPro can open them. The Tuner says so, keeps whatever XDF was open, and skips them when it searches. Use an unprotected XDF for the same operating system.
- **Tools > Download File from the Web (XDF or BIN)...** fetches a file from an address you give it. Nothing is contacted until you press its button.
- **Tools > Use Online Catalogue (on/off)** and **Identify BIN in Catalogue** use a catalogue you add yourself under **Configuration > Settings > Online catalogue**. The Tuner ships with no catalogue address and contacts nothing until you add one and allow it; only the address of a public file is requested, and nothing about your BIN or you is sent. You decide which catalogues to trust: files are checked against their stated checksum, but the Tuner cannot vouch for what a catalogue holds.

## Editing a table

Cells are coloured from blue (lowest) to red (highest) with the **VALUE HEAT** bar above the grid. The **View** box switches the table between **Grid**, **2D Chart**, **3D Surface** and **Compare**.

Click a cell to select it. Drag across cells to select a block. A click on a row or column heading selects the whole row or column. Type a number into the selected cell to change it. The BIN holds only certain values (whole numbers that are scaled), so a typed value is rounded to the nearest value the BIN can hold. That is the table's resolution, not a mistake.

The tools above the grid work on the selected cells. With nothing selected they act on the whole table:

| Tool | What it does |
|---|---|
| **SMOOTH** | Averages each selected cell with its neighbours inside the block. The corners stay fixed. |
| **INTERPOLATE** | Fills the selected block by blending between its four corners. The corners stay. |
| **REVERT** | Puts the table back as it was when you opened it. |
| **+** and **-** | Nudge the selection by the smallest step the BIN can hold. |
| **SCALE %** | Multiplies the selection by a percentage. |
| **ADD...** | Adds an amount, in the table's own units. Use a negative number to subtract. |
| **FIT** | Fits the grid's columns to the width of the window. |
| **COPY**, **PASTE** | Copy the table with its axes for a spreadsheet, or paste numbers copied from one. |
| **PASTE x%** | Pastes numbers multiplied by a percentage. |
| **UNITS** | The label for the table's values. It is a label only: it never converts the numbers. |

The same tools are in the **Tuner** menu: **Smooth Selection**, **Interpolate Selection**, **Selected Cells** (Add an Amount, Set Equal to the First Cell, Blend Across and Blend Down) and **Revert Table to Original**.

The units shown follow the XDF. The Tuner does not convert between Fahrenheit and Celsius on its own: the equation and label in the definition decide.

A single value (a scalar) or a flag opens as a one-cell table when you click it in the navigator. A flag shows a check box.

**Edit > Find Parameter...** (Ctrl+F) searches the navigator. **Edit > Go To Address...** jumps to an address. The navigator search also finds trouble codes in tables whose rows are standard codes: type P0420 or a word from its description.

## Undo, redo and the change history

**UNDO** and **REDO** (Ctrl+Z, Ctrl+Y) step through your edits, and each tool counts as one step. **Change History** (the panel at the bottom) lists them. Nothing reaches the file until you save, so closing without saving also throws the edits away. The Tuner asks before it does that.

## Favorites, tags and notes

- **FAVORITE** (or **Tuner > Favorites > Add Current to Favorites**) keeps a table in the Favorites tab. Favorites and tags belong to you, not to a project, and they are matched by the table's name. Different XDFs often name the same table differently, so mark it once under each name you meet.
- A **tag** (Done, Needs Work, WOT, Review, Skip) labels a table. The tag box above the navigator filters by tag.
- **NOTES** (above the table) opens your note for the table. Notes are kept by BIN file name, so a project folder can be copied to another computer and the notes go with it. **File > Export Notes...** writes them all to a text file.

## Compare

**COMPARE** (or **Tools > Compare Tune Files...**) asks for another BIN of the same size, such as the stock file or a tune someone sent you, and compares it with the open one. A warning in the Output Log says if the two BINs have different OS numbers, because table positions may not line up.

- The navigator marks every table that differs, and the compare page lists them with how many cells changed. Click a table to see each changed cell, as the value in the open BIN and the value in the other one. In an open table the **View** box has a **Compare** setting that shows the difference in the grid. You can keep editing with the differences showing, so this is the way to check "what have I changed from stock?".
- Tick tables (or press **SELECT ALL**) and press **COPY TICKED INTO OPEN BIN** to bring them in. It overwrites those tables in the open BIN, in memory: nothing is saved until you save, and every copy is written to the change log. **UNDO LAST COPY** puts back exactly what the newest copy replaced, newest first, and leaves your other edits alone. Copying a table brings its values only. If the other tune changed an axis that is a separate table, it is listed on its own: copy it too if the two belong together.
- **Back to tables** returns to the tables. Pressing COMPARE again picks another BIN.
- **DIFF REPORT** (or **Tools > Difference Report...**) writes the differences of the open table as a text report. Open a table first.
- Differing bytes outside every table (program code, checksums, the OS ID) are not listed. The hex view shows them.
- Without an XDF there are no tables to list. Use the hex view.

## Saving and checksums

**Save As...** writes your edited BIN to a new file. It never overwrites the BIN you opened. Inside a project it starts in the project's edits folder and suggests the next version name. Before writing it:

1. corrects the checksums for the controller family (P01, P59, P04, P05, P08, P10, P11, P12, E38, E54 and others; for an E92 or E39 the Tuner says no automatic correction exists yet),
2. checks the result with PCM Hammer's own validator, and
3. compares your edits with the BIN you opened. **Tuner > Review Before Saving...** shows you that result at any time, without saving anything.

A file is **stopped** (STOP, in red) when its checksums are not valid, when the operating system code of a P01 or P59 was changed, or when an edited table is not where the code of this BIN reads it. A stopped file is still saved so you can look at it, but it is marked do not flash. A file you are asked to **review** (REVIEW, in orange) has bytes changed outside every table, an edited identity block (VIN, serial, calibration ID), a table whose highest value is more than three times what it was, or tables that could not be checked against the code. You tick that you have read it before the save goes on.

Everything is worked out on this computer. None of it proves a file is right. It catches the common ways a file goes wrong, and you remain the one who has to check a file before it is written to a vehicle. If the Tuner says a file is not valid, do not flash it with any tool.

**Tuner > Check Checksums...** checks the BIN as it is now, including unsaved edits, without changing it. Under the file name the **GM check** compares each segment's CVN (Calibration Verification Number) with GM's record for its part number. **Matches GM** means every segment is exactly what GM released. **Not stock** names the segments that differ, which is expected for a tune and a warning for a file filed as stock. **No GM record** means GM's list does not hold those part numbers.

Outside a project, Save As starts in a PcmTuner saves folder of its own. It refuses to write into a clone of the Tuning Files catalogue, which holds known-good files only.

## Definitions

A definition is the list of tables and values the Tuner shows: where each is in the BIN, its size, scaling, units and headings. It normally comes from an XDF. Everything below changes this session's copy of the definition only. The XDF you opened is not touched until you choose **Save Edits into XDF File...**, and **Undo Definition Change** takes back the last whole-definition change.

All of these are in the **Tuner** menu:

- **Table Properties...** shows a table's address, size, scaling and units. **Edit Table Definition...** changes them, with a preview of the numbers the definition gives for the open BIN. A wrong address or size shows up straight away.
- **Definition > Check Against BIN...** compares every table's address with the address the BIN's own code holds for it. Each table comes back confirmed, somewhere else (same name and size, different address), or cannot be checked. When many tables are off by the same distance, that is what a variant operating system looks like. **Move** puts them where the code says. A table the code puts at another size is only listed, never moved.
- **Create from This BIN's Code** looks for the tables in the BIN's own code, using the signature libraries, when you have no XDF. It tells you how many it found.
- **Find Tables from a Similar BIN...** uses an XDF for a similar operating system to place tables in a BIN that has none. The result is the Tuner's best guess: open a few tables and check that the numbers look believable.
- **New Table...** adds a table the XDF does not have. **Bulk Edit...** changes the sign, byte order or address shift of the whole definition at once. A shift that would put a table outside the BIN is refused.
- **Save as My Definition** writes the tables on screen to your XDF library as a plain XDF named for the OS ID, so any BIN with that OS finds it. An earlier definition is never replaced.
- **Import from CSV...** and **Export to CSV...** exchange definitions with a spreadsheet.
- **Compare Two XDF Files...** reports what each holds, what only one has, and where they disagree. It tells you what the files say, not which is right: check a differing scaling against a BIN or a log.
- **Show XDF Folder** opens your XDF library.

To move a definition to another operating system: open the BIN with the XDF of the nearest OS, run Check Against BIN, read the summary, move the tables it found, check a few, then save with Save Edits into XDF File... under a new name. The tables the check could not speak about are the ones to look at by hand.

## Segments

The **Segments** submenu in **Tuner** works on whole calibration segments of a P01 or P59 BIN:

- **Copy Segments from Another BIN...** copies segments from another BIN into the open one. Some are marked risky because they can change the vehicle's identity or leave the BIN inconsistent. Before anything is copied the Tuner compares the OS of the two BINs. A different OS needs an explicit confirmation, because a calibration written for one OS can stop the PCM from starting in another.
- **Undo Segment Copy** puts the overwritten bytes back, newest first.
- **Save Segments to Files...** saves segments of the open BIN, including unsaved edits, as separate files with a sidecar that records where they came from. A saved segment is a fragment and cannot be flashed on its own.

## Hex view

**Tools > Hex View...** shows the open BIN byte by byte with its unsaved edits: address, 16 bytes a line and the text each stands for. **Go** jumps to an address in hex (8360, 0x8360 or $8360). **Find** looks for hex bytes (FF 8A 00) or for text in quotes ("12212156"). It also tells you which XDF table covers the byte you are on, which is the quickest way to check whether a table address is right.

## Records and export

- **File > Show Change Log...** opens the record of every edit, undo, redo, patch and segment copy: in a project it is changes.log, otherwise a .changes file beside the BIN.
- **File > Export Change History...** saves the history. **File > Export Data to Text File...** writes every value the loaded definition reads from the open BIN, in a layout that follows TunerPro's own export, so the two can be compared line by line.
- **File > Export Notes...** writes your notes for the BIN.

## The Logger

The **Logger** menu is PCM Hammer's logger, inside the same program. It reads values from the PCM while the engine runs, shows them as numbers, gauges and strip charts, reads trouble codes, and records everything to a log file the Tuner can use. It never writes the PCM's calibration or program. It works on Windows for now. On other systems it says so, and a log recorded with PcmLogger still opens.

The menu holds the pages (**Parameters**, **Live Values**, **Dashboard**, **Monitors**, **Trouble Codes**) and the actions:

- **Load Log for Playback...** opens a saved CSV log on the Monitors page and plays it back, with no PCM connected: a trace and a gauge for every column, and the buttons and slider under the chart move through it (stop logging first).
- **Start Logging / Stop Logging** and **Record / Stop Recording**. Connecting is the **Connect** button in the header (top right), also under **Configuration > Connect / Disconnect**.
- **Open Setup...** and **Save Setup...** keep the ticked values, their units, the gauge layout and the chart tabs in one file.
- **Read Trouble Codes** lists stored, pending and permanent codes. Clearing them is on the Trouble Codes page and asks you to confirm. Read and note the codes first: they are the evidence of what went wrong.

To record: choose your adapter under **Configuration > Device Connection** in the menu bar, then **Configuration > Connect** (the log folder and which Logger pages show are under **Configuration > Settings**), tick the values you want on the Parameters page, Start Logging, then Record. Changing the ticked values while recording saves and closes the recording, because its columns would no longer match, so press Record again for a new file. The full manual for every Logger page is on the **The Logger** tab of this Help window, and on the Help page inside the Logger screens.

A J2534 driver that is 32-bit (most install under Program Files (x86)) cannot be loaded by this 64-bit program, and Connect says so. Many adapters can also be used as a serial (COM) device, which works. If the PCM does not answer, check that the ignition is on and the cable is in the OBD port. Keep the battery healthy while you log, as with any tool on the OBD port.

When the Logger is logging, or a log is playing, and a table has RPM on one axis and manifold pressure (kPa) on the other, the cell the engine is in right now is outlined in the table, and the **LIVE** button on the table toolbar switches that on or off. Next to it a readout shows the engine speed and MAP, or why there is no cell. LIVE is greyed out on tables that are not RPM against MAP. While a log is loaded a **playback bar** under the tables plays it, steps it and moves through it, so you can watch the engine move round the VE table. It only reads: it never changes the PCM or the BIN.

## Tuning from a log: the VE wizard

The wizard suggests corrections to the open table (for example the main VE table) from a recorded drive. It never needs a connection to the car. Open the table, then **Tuner > VE Wizard (Corrections from a Log)...**.

1. Record a drive first. The engine must be running and fully warm. Log engine speed, MAP, coolant temperature, throttle position, injector pulse width, and either the short and long term fuel trims for both banks or a wideband air/fuel reading. With trims, also log loop status and power enrichment. Drive steadily over a range of speeds and loads for 15 to 20 minutes.
2. In the wizard, pick the log. Check the columns it chose for engine speed, load (MAP), the measurement and the trims. They are guessed from the column names, and a wrong one gives wrong corrections.
3. Say what the measurement is: an air/fuel ratio or lambda (divided by the target you enter), or a fuel trim percentage. Use a wideband column if you have one. A target or commanded ratio is not a measurement.
4. Look at the rules that **leave out samples that cannot be trusted**: a cold engine, a moving throttle, fuel cut, open loop or enrichment, a short steady-for time and a wideband delay. After you press Calculate the summary says how many samples each rule removed.
5. Set the minimum samples per cell and the largest change, tick **RPM runs along the table's columns** if it does, and press **Calculate**. Review the list, then **Apply to table**. It is one edit you can undo.

Each sample goes into the nearest cell using the table's own axes, and a cell's correction is the average of its samples. The axes must list real values (RPM and kPa), not just 1, 2, 3. These are suggestions. They only mean something where that table actually controls the fuelling. When the log shows the MAF sensor reading air, the trims describe MAF and injector error as much as the VE table, and the page says so.

Then save, flash with your flash tool, record a new drive and repeat until the trims are close to zero. The old log cannot show whether a change worked.

## Settings

The **Settings** page (**Configuration > Settings**, **View > Theme...** or **Tools > Options...**) is built from sections:

- **Device**: opens Device Connection and shows the chosen device.
- **Appearance**: the **Theme** (System follows your operating system's light or dark setting, or choose Dark or Light) and the **Style**. Ignition is the original orange and cyan look; Classic is the plain look of the PCM Hammer and PCM Logger apps, with grey surfaces and a lavender accent. Only the colours and surfaces change; the screens are laid out the same in every style.
- **Paths**, **View** and **Options**: the Logger's log folder, which pages show, auto-start and auto-save.
- **Folders**: the projects folder and the XDF folder. The standalone PcmTuner and the PcmSuite share these two.
- **Online catalogue**: off by default.

**View** holds the Calibration Navigator toggle, **Units** (the units of the open table), **Theme...** (opens the Settings page) and **Reset Layout**.

## When something goes wrong

- **"No XDF found"**: the Output Log lists the BIN's part numbers and where it looked. Put an XDF with that number in its name in one of those folders, or use File > Load XDF for Open BIN....
- **"Cannot be read ... protected"**: see Protected XDFs above and use an unprotected XDF.
- **Values look wrong**, or a warning mentions a table that is not in the XDF: the XDF does not match this BIN, or an equation refers to a table the XDF lacks. Do not edit that table. Run Tuner > Definition > Check Against BIN....
- **Save As says the file is not valid**: do not flash it. Run Check Checksums, read the details, and compare with the base to see what changed.
- **The Logger shows nothing**: it must be connected and logging. See The Logger above, and its own Help page.

## Not available yet

These are not in this version, so nothing here describes them: reading from or writing to a vehicle from this program (the READ ECU and WRITE CAL buttons and the matching File menu items are placeholders; use PCM Hammer), importing or patching from S-record and Intel HEX files, the log map, putting a saved segment back, the Tire / Gear / VSS wizard, and opening files by dragging them into the window.
