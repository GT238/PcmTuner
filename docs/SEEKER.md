# Create a definition from a BIN (the seeker)

Open a BIN that has no XDF, press **Create definition from this BIN**, and the Tuner finds the BIN's tables and shows them, ready to edit.
**Save as my definition** then keeps them as an XDF (TunerPro opens it too). No similar BIN is needed.

## How it works

The code in a PCM loads each table's address as a 32-bit number (on P01/P59, for example `movea.l #addr,A2`). That code is nearly the same from one
OS to the next, while the address moves. A **signature** is a piece of that code with the address left open:

    24 7C @@ @@ @@ @@ ?? 31 40      @@ x4 = the table's address, ?? = any byte

The seeker (`PcmSuite.Tuning.Core/Seeker`) looks for each signature in the BIN, reads the address out of the code that matches,
and builds the table (its size, scaling, units and headings come from the signature). A signature that matches in two places is never guessed:
it is left out unless it says which one (`UseHit`). A table that would run past the end of the BIN is left out.

A **library** (`Data/Signatures/*.json`) is the signatures of one family of PCMs, with the BIN sizes it applies to. The Tuner reads the libraries that ship
with it and any in `<projects folder>\Signatures`, uses the one that applies to the BIN's size, and refuses (adds nothing) when fewer than 20% of its signatures
find their table, since then the BIN is not of that family.

## Where the signatures come from

Nobody writes them by hand. `seektool learn` makes them from BINs whose tables are known:

1. For each table of an XDF, find where the BIN's code holds the table's address (places inside a table of addresses are data, not code, and are skipped).
2. Find the same piece of code in each other BIN of the family. This is done by the bytes around it, **not by table names**, and it is only accepted when
   most of the surrounding bytes agree, the table it points at has much the same numbers, and no other place fits nearly as well. These other BINs need no XDF.
3. Widen a window around the address until it matches exactly one place in every BIN. Bytes that differ between OSs (addresses, jump distances) become `??`.
4. A signature seen in more than one OS (`Support` 2 or more) is kept. One seen in one OS only is exact bytes that will not hold in another.

So the more OSs of a family are shown, the more tables an unseen OS gets, and anyone with a BIN and an XDF can add to it.

## The Tuner learns on its own

Each time a BIN is opened with an XDF that works (50 tables or more), the Tuner learns from it in the background (`SignatureTrainer`):

- the BIN's tables are the lead, and the other BINs of the same size in the **Reference BINs folder and the projects** are the partners: they need no XDF,
  they only show which bytes change from one OS to the next;
- what it learns goes to `<projects folder>\Signatures\learned-<size>.json`, never into the files that ship. The OS ID is recorded, so an OS is learned from once;
- only signatures that more than one OS agree on are kept, and a later round replaces a signature only when more OSs agree on it, so the library only gets better;
- **Create definition from this BIN** reads the shipped and the learned libraries together and uses the best-supported signature for each table.

So the more stock BINs of a family are in the Reference BINs folder, and the more BINs are opened with their XDFs, the more tables an unknown OS gets.
A BIN with no partner yet teaches nothing, and is tried again the next time it is opened. Turn it off with `LearnFromBins` in `settings.json`
(or `PCMSUITE_NO_LEARN=1`). If the learned library does something wrong, delete the file; nothing else depends on it.

Not learned yet: corrections you make by hand to a definition the seeker made. Those are the best teachers there are.

## Tool

    seektool learn --platform "P01 (GM 512 KiB)" --out p01.json --min-support 2 \
        --sample STOCK.bin KNOWN.xdf  --sample OTHER_OS.bin none  --sample ANOTHER_OS.bin none
    seektool scan BIN --library p01.json [--xdf OUT.xdf]
    seektool score BIN XDF --library p01.json          how many tables land where the XDF says
    seektool inventory FOLDER...                        every 512 KiB / 1 MiB / 2 MiB BIN and its OS ID

The first `--sample` with an XDF supplies the names, units, scaling and headings. A second XDF can be given for another OS (its names are matched loosely),
but is not needed. `--sample BIN none` is a BIN used only to see what changes between OSs.

## How well it works (measured)

- Note on answer keys: `12208322-generated.xdf` is not independent. 1,337 of its 1,341 titles are the names in Universal Patcher's P01/P59 table-seek file, so it is that file's output or source. A result scored against it shows agreement with UP, not independent truth. The v.8 and 'Latest Release' XDFs are the real keys.
- A library learned from one OS, then used on a different OS whose own XDF is the answer key: about half of the placed tables are exactly the table the
  XDF lists (address and shape). Most of the rest are in places the XDF does not cover. About 1% (one direction) to 8% (the other) overlap a different
  table; many of those are the same data cut into tables differently by the two authors.
- The shipped P59 library on a 2005 OS (12592618) it never saw: 66% of its tables placed. On the 2005 GTO (12587604): 92%.
- Numbers for the shipped libraries are in the test `SeekerTests`; the real-file tests are skipped without the repo's `Bin` folder.

P01 and P59 share much of their code, so each library applies by BIN size only (512 KiB or 1 MiB).

## Not done yet

- Families other than P01 and P59 (P04, P05, P08, P10, P11, E38, E67, E92, ...): needs a BIN and an XDF of each, and a few BINs of other OSs. Same tool.
- Tables the code reaches through a base pointer and an offset, not a direct address (about 1 in 50 of those tried on P01) have no signature.
- The table's shape and scaling come from the OS the signature was learned from. A different OS that changed a table's size will show the old size.
