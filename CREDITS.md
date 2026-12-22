# Credits

The PCM Tuner builds on the work of others. The app's **Help > Credits...** page has a section for each module: PCM Hammer and PCM Logger (PCM Hammer's own
`Apps/UI/Shared/credits.html`, read from the PCM Hammer sources, not copied) and the PcmTuner (the page below, in
`src/PcmSuite.Tuner.UI/Credits/PcmTuner-credits.html`; keep the two in step).

- **PCMHammer** (https://github.com/PcmHammer/PcmHammer, GPLv3 except the PCM-side kernel): checksum
  validation (`FileValidator`) and the Logger file reader. Used unmodified as a git submodule in
  `extern/PcmHammer`.
- **Universal Patcher** (https://universalpatcher.net/, GPLv3, by Joukoy and contributors): the XDF
  reader in `src/PcmSuite.Tuning.Core/Parsers/XdfParser.cs` is written to cope with XDF files that
  Universal Patcher exports, and the `ref:'name'` table-reference idea in equations follows its
  convention. No Universal Patcher source code is included. The GM CVN list the Tuner compares segments
  with, `src/PcmSuite.Tuner.UI/Data/gm-cvn-reference.csv`, is a copy of Universal Patcher's
  `XML/Reference-CVN.xml` (GPLv3), converted to CSV; its README there says what was changed. The P01/P59
  segment layout and CVN method follow what Universal Patcher describes for those PCMs. Finding a table from the code that loads its address
  is the idea behind Universal Patcher's table search (TableSeek); the Tuner's seeker (`src/PcmSuite.Tuning.Core/Seeker`, `docs/SEEKER.md`) is written
  from scratch with its own signature format, and none of Universal Patcher's source or signature files is used.
- **TunerPro** (https://www.tunerpro.net/): the XDF definition format that the Tuner reads.
- **Avalonia**, **FluentAvalonia**, **CommunityToolkit.Mvvm**, **DynamicExpresso**: UI and support libraries.
