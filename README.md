# Beru

A minimal typewriter for focused writing: a sheet of paper, a lamp, and nothing else.

- **Windows app:** `Typewriter.exe`, built from `windows/`. Needs no installation.
- **Any browser:** open `typewriter.html`. It works offline.

## Building

- `python build.py` rebuilds `typewriter.html` from `src/`.
- `python src/make_worn_font.py` rebuilds the misaligned typeface (needs `pip install fonttools brotli`).
- `dotnet build windows -c Release` builds the Windows app into `windows/bin/Release/net48/Typewriter.exe`.

The typeface is Courier Prime, under the SIL Open Font License (`src/fonts/OFL.txt`).
