# Prince of Persia: Warrior Within Localization Tool

A Windows C#/.NET 8 toolkit for exporting, editing, and importing text and bitmap fonts in the PC version of **Prince of Persia: Warrior Within**. The GUI offers **Tiếng Việt / English** in its language selector.

![Vietnamese menu in Prince of Persia: Warrior Within](docs/images/warrior-within-vietnamese-menu.png)

## What it handles

| Game file | Content |
| --- | --- |
| `prince.bf` | BIG v38 archive: subtitles, other text, font atlas, and FONTDESC glyph metrics |
| `POPData.BF` | Localized game strings in `pop4pclocal.dat` |
| `Menu/*.MGM` | Menu labels and static menu text |
| `POP2.exe` | A four-byte font lookup fix needed by this game build when MGM text uses high-byte glyph codes |

The export produces `english_text.tsv`, `local_text.tsv`, `menu_labels.tsv`, `menu_text.tsv`, a font atlas, and glyph coordinate data. The TTF builder produces a 1024 × 256 atlas, FONTDESC data, `encoding.tsv`, and previews. Edit the `translation` column in the TSV files using UTF-8.

## Requirements

- Windows and the PC version of Warrior Within used by this project.
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) to build from source. Published, framework-dependent binaries need the .NET 8 Desktop Runtime.
- Your own installed game files. This repository contains source code, a small embedded icon tile used by the font builder, and a screenshot. It does not include game archives, a patched game executable, a TTF font, or a finished translation.

The EXE font fix targets a specific build. The importer checks the four instruction sites before patching and stops if they differ. Close the game before direct import. The tool never starts the game.

## GUI workflow

1. Build or publish the projects as shown below. Keep `PopWwGui.exe`, the `tools` folder, and any font bundle together.
2. Launch `PopWwGui.exe`. Choose **Tiếng Việt** or **English** from the selector at the top right.
3. Select the game folder. For **Source prince.bf**, use an original, untranslated backup if the installed archive has already been translated.
4. Use **Export data** to create a fresh set of TSV files in an empty folder.
5. Edit the TSV `translation` column. Preserve placeholders, control codes, escaped newlines, and subtitle prefixes such as `(215,25)`.
6. Optionally use **Build font from TTF**. Select the generated bundle on the import tab. Its `encoding.tsv` must match the font used for import.
7. Use **Import directly into game**. The GUI stages the output, verifies it, backs up each file under `<game>/POP-WW-backups/`, and installs the staged game files. If the executable needs the four-byte menu font fix, it is staged and backed up with the other files.

The bundled font is optional. Without a bundle, supply an appropriate `encoding.tsv` and ensure the game archive already contains the matching glyph atlas. The game itself must be tested by the user after import.

## Build from source

Run these commands in PowerShell at the repository root:

```powershell
dotnet build .\src\PopWwTool -c Release
dotnet build .\src\FontBuilder -c Release
dotnet build .\src\PeFontResearch -c Release
dotnet build .\src\PopWwGui -c Release
```

To make a portable folder for a machine with the .NET 8 Desktop Runtime:

```powershell
$out = ".\dist\PopWwGui"
dotnet publish .\src\PopWwGui -c Release -r win-x64 -p:PublishSingleFile=true --self-contained false -o $out
dotnet publish .\src\PopWwTool -c Release -r win-x64 -p:PublishSingleFile=true --self-contained false -o "$out\tools\PopWwTool"
dotnet publish .\src\FontBuilder -c Release -r win-x64 -p:PublishSingleFile=true --self-contained false -o "$out\tools\FontBuilder"
```

## Command-line workflow

```powershell
$game = "C:\Program Files (x86)\Steam\steamapps\common\Prince of Persia The Warrior Within"
$source = "C:\path\to\original\prince.bf"

dotnet run --project .\src\PopWwTool -c Release -- export-project "$game" "$source" ".\export"
dotnet run --project .\src\FontBuilder -c Release -- "C:\path\to\font.ttf" ".\font-bundle" game-byte
dotnet run --project .\src\PopWwTool -c Release -- import-project "$game" "$source" ".\export" - ".\font-bundle" ".\staged"
```

Each output folder must be empty before running its command. `import-project` writes staged files; it does **not** install them into the game. To import only text, replace `".\font-bundle"` with `-` and pass a matching existing `encoding.tsv` in place of the first `-`, or place it at `export/fonts/encoding.tsv` yourself. A fresh export does not create this mapping.

The staged files mirror the game layout: `POP2.exe` when needed, `prince.bf`, `POPData.BF`, and `Menu/*.MGM`. The GUI provides the direct install and backup workflow.

## Format notes

- `prince.bf` is a BIG v38 archive with 2,048-byte resource alignment. Most resources use a POP-LZO block envelope.
- The atlas is a 1024 × 256 BGRA texture. Six archive resources contain copies of its pixels and FONTDESC metrics; all six are updated and verified during font import.
- `POPData.BF` contains `pop4pclocal.dat`, an INI-style string table.
- MGM files contain `<STRING>` and `<LABEL>` nodes. The importer checks their structure and validates the resulting XML.
- The game font uses byte codes, so `encoding.tsv` maps Unicode translation characters to glyph codes. Controller markers and reserved characters must remain valid.

The archive research started with the [poptools format templates](https://github.com/Swyter/poptools). See the source projects for implementation details and `src/PopWwTool/LICENSE.OpenJade.txt` for the retained OpenJade license reference.
