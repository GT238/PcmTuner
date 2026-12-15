# Added features

A running list of features added to the Tuner after the initial build, newest first, so they are easy to find again.
Each entry names where the feature lives and what it does.

## 2026-12-16 (later)

**Check definition against this BIN** - `Tune > Definitions > Check definition against this BIN...`

- The code of a PCM loads each table's address, and the seeker's signature libraries say how to find that code, so the address the code holds is
  evidence of where a table really is. The check compares every table of the loaded definition with it: *confirmed*, *somewhere else* (same name
  and shape, different address), or *cannot be checked* (no signature speaks about it). Names the Tuner added to tell same-titled tables apart
  (" (0x8AEC)", " (MPH)") are ignored when matching.
- When many tables are off by one distance it says so, which is what a variant OS looks like.
- *Move N tables* sets those addresses to the code's in this session's copy (one step, `Undo definition change` takes it back; the XDF that was
  opened is not changed). A table's axes stored in the BIN move to the addresses the code gives for them, and a table whose data is right but whose
  axis is elsewhere is listed as "axes only"; an axis the code says nothing about stays. Tables the code puts at another size are listed as notes
  and never moved.
- Checked end to end with the 12587603 XDF against six other 1 MiB P59 OSs (12587604, 12585950, 12579405, 12593058, 12606960, 12592618): the check
  found 320 to 843 tables elsewhere in each, `Save edits into an XDF file` wrote them out, and checking the saved XDF again left none elsewhere.
  Tables no signature speaks about (about 300 to 700 of 1,439) stay at their old addresses and are still unverified.

## 2026-12-16

**Save edits into an XDF file** - `Tune > Definitions > Save edits into an XDF file...`

- Writes the changes made to the definitions (bulk edit, definition check, the definition editor) into a copy of the XDF they were read from: name,
  description, address, axis addresses (including per-row addresses), sign, byte order, units, decimals and equations. So a definition moved to
  another OS, or corrected by hand, can be kept as that OS's XDF.
