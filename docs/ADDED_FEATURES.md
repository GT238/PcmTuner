# Added features

A running list of features added to the Tuner after the initial build, newest first, so they are easy to find again.
Each entry names where the feature lives and what it does.

## 2026-12-16

**Save edits into an XDF file** - `Tune > Definitions > Save edits into an XDF file...`

- Writes the changes made to the definitions (bulk edit, definition check, the definition editor) into a copy of the XDF they were read from: name,
  description, address, axis addresses (including per-row addresses), sign, byte order, units, decimals and equations. So a definition moved to
  another OS, or corrected by hand, can be kept as that OS's XDF.
