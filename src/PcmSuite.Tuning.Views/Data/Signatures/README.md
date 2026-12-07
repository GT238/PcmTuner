# Signature libraries

`p01.json` (P01, 512 KiB) and `p59.json` (P59, 1 MiB): the code each known table is found by. How they work and how they are made: `docs/SEEKER.md`.

Made with `seektool learn`:

- **p01.json**: names, scaling, units and headings from the 12212156 XDF "OS - v.8" (the table list of that XDF); the code was checked against
  the BINs of OS 12212156, 12208322 and 12221588.
- **p59.json**: names, scaling, units and headings from the 12587603 "Latest Release" XDF; the code was checked against the BINs of OS 12587603, 12585950 and 12592433.

The signatures are byte patterns and addresses worked out by this program. The table names, descriptions and scaling are those of the XDFs named above:
**their authors' work, to be credited and checked for permission before this file is published or redistributed.**
Only signatures seen in at least two OSs are kept.
