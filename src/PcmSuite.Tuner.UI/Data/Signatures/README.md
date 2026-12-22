# Signature libraries

`p01.json` (P01, 512 KiB) and `p59.json` (P59, 1 MiB): the code each known table is found by. How they work and how they are made: `docs/SEEKER.md`.

Made with `seektool learn`:

- **p01.json**: names, scaling, units and headings from the 12212156 XDF "OS - v.8" (the table list of that XDF); the code was checked against
  the BINs of OS 12212156, 12208322 and 12221588.
- **p59.json**: names, scaling, units and headings from the 12587603 "Latest Release" XDF; the code was learned from the BINs of OS 12587603, 12592433, 12587604, 12585950, 12592618, 12619623, 12606960, 12606961, 12579405 and 12593058 (1,267 signatures; the earlier version used three OSs and held 1,161).
  **Placed addresses are derived, not verified.** Checked so far: against a library built without 12592618, the two agree on about 99.5% of the tables both place, and where they differ the newer one lands where 7603's values are. About 200 more tables per distant OS are placed than before, and nothing independent confirms those; the Check dialog's list of moved tables is for a person to review before applying it.

The signatures are byte patterns and addresses worked out by this program. The table names, descriptions and scaling are those of the XDFs named above:
**their authors' work, to be credited and checked for permission before this file is published or redistributed.**
Only signatures seen in at least two OSs are kept.
