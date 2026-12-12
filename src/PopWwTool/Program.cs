using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
try
{
    if (args.Length == 3 && args[0] == "dump") Tool.Dump(args[1], args[2]);
    else if (args.Length == 4 && args[0] == "export-project") Tool.Dump(args[1], args[3], args[2] == "-" ? null : args[2]);
    else if (args.Length == 3 && args[0] == "textures") TextureResearch.Scan(args[1], args[2]);
    else if (args.Length == 4 && args[0] == "font-images") TextureResearch.ExportType11(args[1], args[2], args[3]);
    else if (args.Length == 5 && args[0] == "image-key") TextureResearch.ExportKey(args[1], args[2], args[3], args[4]);
    else if (args.Length == 6 && args[0] == "image-key-id") TextureResearch.ExportKey(args[1], args[2], args[3], args[5], args[4]);
    else if (args.Length == 3 && args[0] == "dump-font") TextureResearch.DumpFontAtlas(args[1], args[2]);
    else if (args.Length == 3 && args[0] == "dump-menus") Tool.DumpMenus(args[1], args[2]);
    else if (args.Length == 5 && args[0] == "import-menus") Tool.ImportMenusOnly(args[1], args[2], args[3], args[4]);
    else if (args.Length == 3 && args[0] == "font-metrics") FontMetrics.Dump(args[1], args[2]);
    else if (args.Length == 4 && args[0] == "refresh-english") EnglishText.Refresh(args[1], args[2], args[3]);
    else if (args.Length == 4 && (args[0] == "import-font-bundle" || args[0] == "import-unicode-font")) Tool.ImportFontBundle(args[1], args[2], args[3]);
    else if (args.Length == 3 && (args[0] == "verify-font-bundle" || args[0] == "verify-unicode-font")) Tool.VerifyFontBundle(args[1], args[2]);
    else if (args.Length == 4 && args[0] == "dump-decoded") Tool.DumpDecoded(args[1], args[2], args[3]);
    else if (args.Length == 4 && args[0] == "contact-images") TextureResearch.ContactImages(args[1], args[2], args[3]);
    else if (args.Length == 4 && args[0] == "contact-small") TextureResearch.ContactImages(args[1], args[2], args[3], true);
    else if (args.Length == 4 && args[0] == "contact-compressed") TextureResearch.ContactCompressed(args[1], args[2], args[3]);
    else if (args.Length == 2 && args[0] == "gap") TextureResearch.ScanGap(args[1]);
    else if (args.Length == 4 && args[0] == "diff-pages") TextureResearch.DiffPages(args[1], args[2], args[3]);
    else if (args.Length == 5 && args[0] == "diff-decoded") TextureResearch.DiffDecoded(args[1], args[2], args[3], args[4]);
    else if (args.Length == 3 && args[0] == "local") LocalText.Dump(args[1], args[2]);
    else if (args.Length == 2 && args[0] == "summarize") Tool.DumpEnglishSummary(args[1]);
    else if ((args.Length == 4 || args.Length == 5) && args[0] == "import") Tool.Import(args[1], args[2], args[3], args.Length == 5 ? args[4] : "windows-1252");
    else if (args.Length == 7 && args[0] == "import-project") Tool.ImportProject(args[1], args[2] == "-" ? null : args[2], args[3], args[4] == "-" ? null : args[4], args[5] == "-" ? null : args[5], args[6]);
    else { Console.WriteLine("PopWwTool dump <game-dir> <out-dir>\nPopWwTool import <game-dir> <edited-dump-dir> <out-dir> [windows-1252|utf-8|game-byte]\nPopWwTool import-menus <game-dir> <edited-dump-dir> <out-dir> <windows-1252|game-byte>\nPopWwTool import-font-bundle <game-dir> <font-bundle-dir> <out-dir>"); return 2; }
    return 0;
}
catch (Exception ex) { Console.Error.WriteLine($"ERROR: {ex.Message}"); return 1; }

record Entry(int Index, uint Id, long Offset, int Length, string Name, uint MetaLength)
{
    public long Payload => Offset + 4;
}

static class Tool
{
    static readonly Encoding Latin = Encoding.GetEncoding(1252);
    static readonly Regex Strings = new(@"<STRING>(.*?)</STRING>", RegexOptions.Singleline);
    static readonly Regex Labels = new(@"<LABEL>(.*?)</LABEL>", RegexOptions.Singleline);
    static uint U32(ReadOnlySpan<byte> b, int p) => BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(p, 4));
    internal static byte[] Read(FileStream f, long p, int n) { if (p < 0 || n < 0 || p + n > f.Length) throw new InvalidDataException("Out-of-bounds archive read."); byte[] b = new byte[n]; f.Position = p; f.ReadExactly(b); return b; }
    static string Esc(string s) => s.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\r", "\\r").Replace("\n", "\\n");
    static string Unesc(string s) => Regex.Replace(s, @"\\(\\|t|r|n)", m => m.Groups[1].Value switch { "t" => "\t", "r" => "\r", "n" => "\n", _ => "\\" });
    internal static string Tsv(params object?[] fields) => string.Join('\t', fields.Select(x => Esc(Convert.ToString(x, System.Globalization.CultureInfo.InvariantCulture) ?? "")));
    internal static string[] Row(string line, int columns)
    {
        var r = line.Split('\t');
        if (r.Length > columns && r.Skip(columns).All(field => field.Length == 0)) r = r[..columns];
        if (r.Length != columns) throw new InvalidDataException($"Expected {columns} TSV fields.");
        return r.Select(Unesc).ToArray();
    }
    static Encoding ImportEncoding(string name, string edited) => name.ToLowerInvariant() switch
    {
        "windows-1252" or "cp1252" => Encoding.GetEncoding(1252, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback),
        "utf-8" or "utf8" => new UTF8Encoding(false, true),
        "game-byte" => new GameByteEncoding(Path.Combine(edited, "fonts", "encoding.tsv")),
        _ => throw new ArgumentException("Use windows-1252, utf-8 or game-byte.")
    };
    internal static (FileStream file, List<Entry> entries) OpenBig(string path)
    {
        var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            byte[] h = Read(f, 0, 68);
            if (!h.AsSpan(0, 4).SequenceEqual("BIG\0"u8) || U32(h, 4) != 38) throw new InvalidDataException("Expected BIG v38.");
            uint count = U32(h, 8), cap = U32(h, 32);
            if (count == 0 || count > 1_000_000 || cap < count || U32(h, 44) != count || U32(h, 52) != 68) throw new InvalidDataException("Unexpected BIG header layout.");
            long nameOffset = 68L + 8L * cap;
            byte[] num = Read(f, 68, checked((int)count * 8)), names = Read(f, nameOffset, checked((int)count * 84));
            var result = new List<Entry>((int)count); var seen = new HashSet<uint>();
            for (int i = 0; i < count; i++)
            {
                long off = U32(num, i * 8); uint id = U32(num, i * 8 + 4);
                if (!seen.Add(id) || off < nameOffset + count * 84L) throw new InvalidDataException($"Invalid BIG index {i}.");
                var slot = names.AsSpan(i * 84 + 20, 64); int nul = slot.IndexOf((byte)0);
                if (nul < 0) throw new InvalidDataException($"Invalid name {i}.");
                string name = Encoding.ASCII.GetString(slot[..nul]);
                int size = checked((int)U32(Read(f, off, 4), 0));
                if (off + 4L + size > f.Length) throw new InvalidDataException($"Block {i} overruns archive.");
                result.Add(new Entry(i, id, off, size, name, U32(names, i * 84)));
            }
            return (f, result);
        }
        catch { f.Dispose(); throw; }
    }
    public static void DumpDecoded(string archive, string idHex, string output)
    {
        uint id = Convert.ToUInt32(idHex, 16);
        var (file, entries) = OpenBig(archive);
        using (file)
        {
            Entry e = entries.Single(x => x.Id == id);
            if (!TryDecodePop(Read(file, e.Payload, e.Length), out byte[] decoded, out _, out string status))
                throw new InvalidDataException($"Cannot decode resource {idHex}: {status}");
            File.WriteAllBytes(output, decoded);
            Console.WriteLine($"Decoded {id:X8}: {decoded.Length} bytes");
        }
    }
    public static void Dump(string game, string output, string? sourceArchive = null)
    {
        game = Path.GetFullPath(game); output = Path.GetFullPath(output);
        string archive = sourceArchive is null ? Path.Combine(game, "prince.bf") : Path.GetFullPath(sourceArchive);
        if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any()) throw new IOException("Output directory must be empty.");
        Directory.CreateDirectory(output);
        DumpPopData(Path.Combine(game, "POPData.BF"), Path.Combine(output, "popdata"));
        LocalText.Dump(Path.Combine(output, "popdata", "pop4pclocal.dat"), Path.Combine(output, "local_text.tsv"));
        DumpMenus(Path.Combine(game, "Menu"), output);
        DumpBig(archive, output);
        TextureResearch.DumpFontAtlas(archive, Path.Combine(output, "fonts"));
        FontMetrics.Dump(archive, Path.Combine(output, "fonts", "fonts_metrics.csv"));
        DumpEnglishSummary(output);
        string english = Path.Combine(output, "english_text.tsv"), complete = Path.Combine(output, "english_text.complete.tsv");
        EnglishText.Refresh(archive, english, complete);
        File.Move(complete, english, overwrite: true);
    }
    static void DumpPopData(string path, string output)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        int header = checked((int)U32(Read(f, 0, 4), 0)); long p = 4, end = 4L + header;
        if (header < 20 || end > f.Length) throw new InvalidDataException("Invalid POPData header.");
        Directory.CreateDirectory(output);
        using var w = new StreamWriter(Path.Combine(output, "index.tsv"), false, new UTF8Encoding(false));
        w.WriteLine("index\tname\tabsolute_offset\tlength\tunknown"); int i = 0;
        while (p < end)
        {
            byte[] h = Read(f, p, 20); uint relative = U32(h, 4), len = U32(h, 8), unknown = U32(h, 12), nameLen = U32(h, 16);
            if (nameLen == 0 || nameLen > 1024 || p + 20 + nameLen > end) throw new InvalidDataException("Invalid POPData filename.");
            string name = Encoding.ASCII.GetString(Read(f, p + 20, (int)nameLen)).TrimEnd('\0');
            if (name.Contains('/') || name.Contains('\\') || name.Contains("..") || Path.GetFileName(name) != name) throw new InvalidDataException("Unsafe POPData filename.");
            long absolute = end + relative; File.WriteAllBytes(Path.Combine(output, name), Read(f, absolute, checked((int)len)));
            w.WriteLine(Tsv(i++, name, absolute, len, unknown)); p += 20 + nameLen;
        }
        Console.WriteLine($"POPData: {i} files");
    }
    public static void DumpMenus(string menu, string output)
    {
        using var w = new StreamWriter(Path.Combine(output, "menu_text.tsv"), false, new UTF8Encoding(false));
        using var lw = new StreamWriter(Path.Combine(output, "menu_labels.tsv"), false, new UTF8Encoding(false));
        using var fw = new StreamWriter(Path.Combine(output, "menu_font_refs.tsv"), false, new UTF8Encoding(false));
        w.WriteLine("file\toccurrence\toriginal\ttranslation"); lw.WriteLine("file\toccurrence\toriginal\ttranslation"); fw.WriteLine("file\tfont_name"); int total = 0, labels = 0;
        foreach (string path in Directory.EnumerateFiles(menu, "*.MGM").OrderBy(x => x))
        {
            string file = Path.GetFileName(path), content = Latin.GetString(File.ReadAllBytes(path)); int n = 0;
            foreach (Match m in Strings.Matches(content)) { w.WriteLine(Tsv(file, n++, m.Groups[1].Value, "")); total++; }
            n = 0;
            foreach (Match m in Labels.Matches(content)) { lw.WriteLine(Tsv(file, n++, m.Groups[1].Value, "")); labels++; }
            foreach (Match m in Regex.Matches(content, @"<FONTS>\s*<Pixmap>\s*<NAME>(.*?)</NAME>", RegexOptions.Singleline)) fw.WriteLine(Tsv(file, m.Groups[1].Value));
        }
        Console.WriteLine($"Menu: {total} STRING nodes, {labels} LABEL nodes");
    }
    static void DumpBig(string path, string output)
    {
        var (f, entries) = OpenBig(path); using (f)
        using (var idx = new StreamWriter(Path.Combine(output, "prince_index.tsv"), false, new UTF8Encoding(false)))
        using (var txt = new StreamWriter(Path.Combine(output, "prince_strings.tsv"), false, new UTF8Encoding(false)))
        using (var font = new StreamWriter(Path.Combine(output, "font_hits.tsv"), false, new UTF8Encoding(false)))
        using (var decoded = new StreamWriter(Path.Combine(output, "prince_decoded_strings.tsv"), false, new UTF8Encoding(false)))
        using (var decodedIndex = new StreamWriter(Path.Combine(output, "prince_decoded_index.tsv"), false, new UTF8Encoding(false)))
        {
            idx.WriteLine("index\tid\tname\tblock_offset\tpayload_offset\tstored_length\tmetadata_length");
            txt.WriteLine("index\tid\trelative_offset\tabsolute_offset\tbyte_length\toriginal\ttranslation");
            font.WriteLine("index\tid\trelative_offset\tabsolute_offset\tsignature");
            decoded.WriteLine("index\tid\tdecoded_offset\tbyte_length\toriginal\ttranslation");
            decodedIndex.WriteLine("index\tid\tstored_length\tdecoded_length\tblocks\tstatus");
            int textCount = 0, fontCount = 0, decodedCount = 0, decodedTexts = 0;
            foreach (var e in entries)
            {
                idx.WriteLine(Tsv(e.Index, e.Id.ToString("X8"), e.Name, e.Offset, e.Payload, e.Length, e.MetaLength));
                if (e.Length > 32 * 1024 * 1024) continue;
                byte[] b = Read(f, e.Payload, e.Length);
                for (int p = 0; p < b.Length;)
                {
                    if (b[p] < 32 || b[p] > 126) { p++; continue; }
                    int start = p; while (p < b.Length && b[p] >= 32 && b[p] <= 126) p++;
                    int len = p - start, letters = 0; for (int j = start; j < p; j++) if (b[j] is >= 65 and <= 90 or >= 97 and <= 122) letters++;
                    if (p < b.Length && b[p] == 0 && len is >= 5 and <= 500 && letters >= 3 && letters * 2 >= len)
                    { txt.WriteLine(Tsv(e.Index, e.Id.ToString("X8"), start, e.Payload + start, len, Encoding.ASCII.GetString(b, start, len), "")); textCount++; }
                }
                foreach (string sig in new[] { "Magma Font", "OTTO", "true", "DDS ", "Trajan Pro", ".mft", ".ttf", ".fnt" })
                {
                    byte[] needle = Encoding.ASCII.GetBytes(sig); int search = 0;
                    while (search <= b.Length - needle.Length)
                    {
                        int found = b.AsSpan(search).IndexOf(needle); if (found < 0) break;
                        int at = search + found; font.WriteLine(Tsv(e.Index, e.Id.ToString("X8"), at, e.Payload + at, sig)); fontCount++; search = at + needle.Length;
                    }
                }
                if (TryDecodePop(b, out byte[] expanded, out int blocks, out string status))
                {
                    decodedCount++;
                    decodedIndex.WriteLine(Tsv(e.Index, e.Id.ToString("X8"), e.Length, expanded.Length, blocks, status));
                    for (int p = 0; p < expanded.Length;)
                    {
                        if (expanded[p] < 32 || expanded[p] > 126) { p++; continue; }
                        int start = p; while (p < expanded.Length && expanded[p] >= 32 && expanded[p] <= 126) p++;
                        int len = p - start, letters = 0; for (int j = start; j < p; j++) if (expanded[j] is >= 65 and <= 90 or >= 97 and <= 122) letters++;
                        if (p < expanded.Length && expanded[p] == 0 && len is >= 5 and <= 500 && letters >= 3 && letters * 2 >= len)
                        { decoded.WriteLine(Tsv(e.Index, e.Id.ToString("X8"), start, len, Encoding.ASCII.GetString(expanded, start, len), "")); decodedTexts++; }
                    }
                    foreach (string sig in new[] { "Magma Font", "Trajan Pro", ".mft", ".ttf", ".fnt", "DDS " })
                    {
                        byte[] needle = Encoding.ASCII.GetBytes(sig); int search = 0;
                        while (search <= expanded.Length - needle.Length)
                        {
                            int found = expanded.AsSpan(search).IndexOf(needle); if (found < 0) break;
                            int at = search + found; font.WriteLine(Tsv(e.Index, e.Id.ToString("X8"), at, "decoded", sig)); fontCount++; search = at + needle.Length;
                        }
                    }
                }
            }
            Console.WriteLine($"BIG v38: {entries.Count} blocks; {textCount} raw string candidates; {decodedCount} decoded resources; {decodedTexts} decoded string candidates; {fontCount} font/texture signature hits");
        }
    }
    internal static bool TryDecodePop(byte[] source, out byte[] output, out int blocks, out string status)
    {
        output = []; blocks = 0; status = "unrecognized";
        int marker = new[] { 12, 13, 14 }.FirstOrDefault(p => source.Length >= p + 4 && (source.AsSpan(p, 4).SequenceEqual(new byte[] { 0x99, 0xC0, 0xFF, 0xEE }) || source.AsSpan(p, 4).SequenceEqual(new byte[] { 0x99, 0xC0, 0xFF, 0xFE })));
        if (marker == 0) return false;
        using var result = new MemoryStream(); int cursor = 0;
        try
        {
            while (cursor + 8 <= source.Length)
            {
                uint decodedSize = U32(source, cursor), storedSize = U32(source, cursor + 4);
                if (decodedSize == 0 && storedSize == 0 && blocks > 0) { cursor += 8; break; }
                if (decodedSize is < 1 or > 131072 || storedSize < 1 || storedSize > source.Length - cursor - 8 || result.Length + decodedSize > 64 * 1024 * 1024) throw new InvalidDataException("Invalid POP block chain.");
                var data = source.AsSpan(cursor + 8, (int)storedSize).ToArray();
                byte[] part = decodedSize == storedSize ? data : OpenJade.Lzo1x.Decode(data, (int)decodedSize);
                result.Write(part); cursor += 8 + (int)storedSize; blocks++;
                if (decodedSize < 131072 || cursor == source.Length) break;
            }
            output = result.ToArray();
            if (output.Length < 8 || !output.AsSpan(4, 4).SequenceEqual(source.AsSpan(marker, 4))) throw new InvalidDataException("POP marker mismatch.");
            status = "decoded"; return true;
        }
        catch (Exception ex) { output = []; status = ex.Message; return false; }
    }
    public static void DumpEnglishSummary(string output)
    {
        // FD1 and FD7 are the two English locale banks in the inspected Steam archive.
        // Preserve exact original spelling and escape sequences; no language inference
        // is made for other banks.
        var map = new Dictionary<string, (int count, string exampleId, string exampleOffset)>(StringComparer.Ordinal);
        foreach (string line in File.ReadLines(Path.Combine(output, "prince_decoded_strings.tsv"), Encoding.UTF8).Skip(1))
        {
            string[] row = Row(line, 6); string id = row[1], value = row[4];
            if (!id.StartsWith("FD1", StringComparison.Ordinal) && !id.StartsWith("FD7", StringComparison.Ordinal)) continue;
            if (value.Length < 4 || value.Length > 500 || value.EndsWith(".gao", StringComparison.OrdinalIgnoreCase) || value.EndsWith(".wow", StringComparison.OrdinalIgnoreCase) || value.EndsWith(".bik", StringComparison.OrdinalIgnoreCase)) continue;
            if (!Regex.IsMatch(value, @"[A-Za-z]{2,}(?:\s+|\\n)[A-Za-z]{2,}") && !Regex.IsMatch(value, @"^[A-Za-z]{4,}$")) continue;
            if (map.TryGetValue(value, out var old)) map[value] = (old.count + 1, old.exampleId, old.exampleOffset);
            else map[value] = (1, id, row[2]);
        }
        using var w = new StreamWriter(Path.Combine(output, "english_text.tsv"), false, new UTF8Encoding(false));
        w.WriteLine("original\toccurrences\texample_id\texample_decoded_offset\ttranslation");
        foreach (var kv in map.OrderBy(x => x.Key, StringComparer.Ordinal)) w.WriteLine(Tsv(kv.Key, kv.Value.count, kv.Value.exampleId, kv.Value.exampleOffset, ""));
        Console.WriteLine($"English FD1/FD7: {map.Count} distinct text candidates");
    }
    public static void Import(string game, string edited, string output, string encodingName)
    {
        game = Path.GetFullPath(game); edited = Path.GetFullPath(edited); output = Path.GetFullPath(output);
        if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any()) throw new IOException("Output directory must be empty.");
        Encoding enc = ImportEncoding(encodingName, edited); Directory.CreateDirectory(output);
        StageMenuBytePatch(game, output);
        int menus = ImportMenus(game, edited, output, enc), local = LocalText.Import(game, edited, output, enc);
        var (big, fontCopies) = ImportBig(game, edited, output, enc);
        Console.WriteLine($"Imported {menus} MGM strings, {local} POPData strings, {big} BIG strings and {fontCopies} font atlas copies into {output}");
    }
    public static void ImportProject(string game, string? sourceArchive, string edited, string? mappingPath, string? fontBundle, string output)
    {
        game = Path.GetFullPath(game); edited = Path.GetFullPath(edited); output = Path.GetFullPath(output);
        string archive = sourceArchive is null ? Path.Combine(game, "prince.bf") : Path.GetFullPath(sourceArchive);
        if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
            throw new IOException("Output directory must be empty.");
        string? atlasOverride = null;
        if (fontBundle is not null)
        {
            fontBundle = Path.GetFullPath(fontBundle);
            if (File.Exists(fontBundle) && Path.GetExtension(fontBundle).Equals(".png", StringComparison.OrdinalIgnoreCase))
            {
                atlasOverride = fontBundle;
                fontBundle = null;
            }
        }
        string mapping = mappingPath is not null ? Path.GetFullPath(mappingPath) : fontBundle is not null
            ? Path.Combine(fontBundle, "encoding.tsv") : Path.Combine(edited, "fonts", "encoding.tsv");
        if (fontBundle is not null && !File.ReadAllBytes(mapping).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(fontBundle, "encoding.tsv"))))
            throw new InvalidDataException("Selected encoding.tsv differs from the font bundle mapping.");
        var enc = new GameByteEncoding(mapping);
        Directory.CreateDirectory(output);
        StageMenuBytePatch(game, output);
        int menus = ImportMenus(game, edited, output, enc), local = LocalText.Import(game, edited, output, enc);
        var (text, fonts) = ImportBig(game, edited, output, enc, archive, fontBundle, atlasOverride, useEditedAtlas: false);
        if (fontBundle is not null) VerifyFontBundle(Path.Combine(output, "prince.bf"), fontBundle);
        Console.WriteLine($"Imported project: {menus} MGM strings, {local} POPData strings, {text} BIG strings, {fonts} font copies into {output}");
    }
    public static void ImportMenusOnly(string game, string edited, string output, string encodingName)
    {
        game = Path.GetFullPath(game); edited = Path.GetFullPath(edited); output = Path.GetFullPath(output);
        if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
            throw new IOException("Output directory must be empty.");
        Encoding enc = ImportEncoding(encodingName, edited);
        Directory.CreateDirectory(output);
        StageMenuBytePatch(game, output);
        int count = ImportMenus(game, edited, output, enc);
        if (count == 0) throw new InvalidDataException("No MGM translations were supplied.");
        Console.WriteLine($"Imported {count} MGM text nodes into {output}");
    }
    static int ImportMenus(string game, string edited, string output, Encoding enc)
    {
        var tables = new List<(Regex regex, List<string[]> rows, List<string[]> allRows)>();
        foreach (var (filename, regex) in new[] { ("menu_text.tsv", Strings), ("menu_labels.tsv", Labels) })
        {
            string path = Path.Combine(edited, filename);
            if (!File.Exists(path)) continue;
            var allRows = File.ReadLines(path, Encoding.UTF8).Skip(1).Where(s => s.Length != 0)
                .Select(s => Row(s, 4)).ToList();
            tables.Add((regex, allRows.Where(r => r[3].Length != 0).ToList(), allRows));
        }
        int count = 0;
        foreach (string name in tables.SelectMany(t => t.rows.Select(r => r[0])).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (Path.GetFileName(name) != name || !name.EndsWith(".MGM", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Unsafe MGM filename.");
            byte[] bytes = File.ReadAllBytes(Path.Combine(game, "Menu", name)); string content = Latin.GetString(bytes);
            var patches = new List<(int p, int n, byte[] value)>();
            foreach (var (regex, rows, allRows) in tables)
            {
                Match[] matches = regex.Matches(content).Cast<Match>().ToArray();
                string[][] expectedRows = allRows.Where(r => r[0].Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (expectedRows.Length != matches.Length || expectedRows.Where((r, i) =>
                    !int.TryParse(r[1], out int occurrence) || occurrence != i).Any())
                    throw new InvalidDataException($"MGM structure differs from TSV: {name}.");
                foreach (var row in rows.Where(r => r[0].Equals(name, StringComparison.OrdinalIgnoreCase)))
                {
                    int i = int.Parse(row[1]);
                    if (i < 0 || i >= matches.Length) throw new InvalidDataException($"MGM source mismatch: {name} #{i}.");
                    if (row[3].Any(c => c is '<' or '>' or '&' or '\0') ||
                        !row[3].Where(c => c is '\r' or '\n').SequenceEqual(row[2].Where(c => c is '\r' or '\n')))
                        throw new InvalidDataException($"Unsafe MGM text in {name} #{i}.");
                    Group g = matches[i].Groups[1]; byte[] value = EncodeMgmText(enc, row[3]);
                    // A previously installed menu translation is already correct.
                    if (bytes.AsSpan(g.Index, g.Length).SequenceEqual(value)) continue;
                    // Users may change a translation that was already installed.
                    // The complete ordered TSV above verifies the menu layout;
                    // the occurrence index identifies the node to replace.
                    patches.Add((g.Index, g.Length, value));
                }
            }
            if (patches.Count == 0) continue;
            if (enc is GameByteEncoding && patches.Any(x => x.value.Any(b => b >= 128)) &&
                !MenuBytePatchPresent(game) && !MenuBytePatchPresent(output))
                throw new InvalidDataException("High-byte MGM text requires POP2.exe patched by PeFontResearch --patch-menu-byte-glyphs.");
            using var dest = new MemoryStream(); int cursor = 0;
            foreach (var patch in patches.OrderBy(x => x.p)) { if (patch.p < cursor) throw new InvalidDataException("Overlapping MGM edits."); dest.Write(bytes.AsSpan(cursor, patch.p - cursor)); dest.Write(patch.value); cursor = patch.p + patch.n; }
            dest.Write(bytes.AsSpan(cursor));
            byte[] rebuilt = dest.ToArray();
            try
            {
                var xml = new XmlDocument();
                xml.LoadXml(Latin.GetString(rebuilt));
            }
            catch (XmlException ex) { throw new InvalidDataException($"MGM XML is invalid after import: {name}: {ex.Message}", ex); }
            Directory.CreateDirectory(Path.Combine(output, "Menu"));
            File.WriteAllBytes(Path.Combine(output, "Menu", name), rebuilt); count += patches.Count;
        }
        return count;
    }
    static byte[] EncodeMgmText(Encoding enc, string value)
    {
        byte[] encoded = enc.GetBytes(value);
        if (enc is not GameByteEncoding || !encoded.AsSpan().ContainsAny((byte)'<', (byte)'>')) return encoded;
        using var result = new MemoryStream(encoded.Length + 16);
        foreach (byte code in encoded)
        {
            if (code == (byte)'<') result.Write("&lt;"u8);
            else if (code == (byte)'>') result.Write("&gt;"u8);
            else result.WriteByte(code);
        }
        return result.ToArray();
    }
    private static void StageMenuBytePatch(string game, string output)
    {
        string path = Path.Combine(game, "POP2.exe");
        byte[] image = File.ReadAllBytes(path);
        bool changed = false;
        foreach (var (offset, register) in new (int offset, byte register)[]
        {
            (0x42A247, 0xC0), (0x42A2C6, 0xC0), (0x42A450, 0x38), (0x42A9D2, 0x38)
        })
        {
            if (offset + 3 > image.Length || image[offset] != 0x0F ||
                image[offset + 1] is not (0xB6 or 0xB7) || image[offset + 2] != register)
                throw new InvalidDataException($"Unexpected POP2.exe bytes at file offset 0x{offset:X}; executable version may differ.");
            if (image[offset + 1] == 0xB7)
            {
                image[offset + 1] = 0xB6;
                changed = true;
            }
        }
        if (!changed) return;
        File.WriteAllBytes(Path.Combine(output, "POP2.exe"), image);
        Console.WriteLine("Staged four-site menu font patch for POP2.exe; GUI will back up and install it with the translation.");
    }
    private static bool MenuBytePatchPresent(string game)
    {
        string path = Path.Combine(game, "POP2.exe");
        if (!File.Exists(path)) return false;
        using var file = File.OpenRead(path);
        foreach (var (offset, expected) in new (long offset, byte[] expected)[]
        {
            (0x42A247, [0x0F, 0xB6, 0xC0]),
            (0x42A2C6, [0x0F, 0xB6, 0xC0]),
            (0x42A450, [0x0F, 0xB6, 0x38]),
            (0x42A9D2, [0x0F, 0xB6, 0x38])
        })
        {
            if (offset + expected.Length > file.Length) return false;
            file.Position = offset;
            byte[] actual = new byte[expected.Length];
            file.ReadExactly(actual);
            if (!actual.AsSpan().SequenceEqual(expected)) return false;
        }
        return true;
    }
    static (int strings, int fontCopies) ImportBig(string game, string edited, string output, Encoding enc,
        string? sourceArchive = null, string? fontBundle = null, string? atlasOverride = null, bool useEditedAtlas = true)
    {
        var fontIds = new HashSet<uint> { 0xFF0B5CBA, 0xFF0E01F5, 0xFF0E027E, 0xFF000CB9, 0xFF0624A8, 0xFF0C03FD };
        string atlasPath = Path.Combine(edited, "fonts", "atlas.png");
        string? atlasSource = atlasOverride ?? (useEditedAtlas && File.Exists(atlasPath) ? atlasPath : null);
        byte[]? atlas = fontBundle is null && atlasSource is not null ? PngCodec.ReadBgra(atlasSource, 1024, 256) : null;
        byte[]? bundleAtlas = fontBundle is null ? null : File.ReadAllBytes(Path.Combine(fontBundle, "atlas.bgra"));
        byte[]? bundleDescriptor = fontBundle is null ? null : File.ReadAllBytes(Path.Combine(fontBundle, "fontdesc.bin"));
        if (bundleAtlas is not null && (bundleAtlas.Length != 1024 * 256 * 4 || bundleDescriptor is null ||
            bundleDescriptor.Length < 36 || !bundleDescriptor.AsSpan(0, 8).SequenceEqual("FONTDESC"u8)))
            throw new InvalidDataException("The selected font bundle must contain a 1024x256 atlas and FONTDESC.");
        var translations = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var translationLocations = new Dictionary<string, (uint id, int offset)>(StringComparer.Ordinal);
        foreach (string line in File.ReadLines(Path.Combine(edited, "english_text.tsv"), Encoding.UTF8).Skip(1).Where(s => s.Length != 0))
        {
            string[] row = Row(line, 5);
            if (row[4].Length == 0 || row[4] == row[0]) continue;
            if (!translations.TryAdd(row[0], enc.GetBytes(row[4]))) throw new InvalidDataException("Duplicate translated English string.");
            if (uint.TryParse(row[2], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out uint resourceId) &&
                int.TryParse(row[3], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int offset))
                translationLocations.Add(row[0], (resourceId, offset));
        }
        if (translations.Count == 0 && atlas is null && bundleAtlas is null) return (0, 0);
        string source = sourceArchive ?? Path.Combine(game, "prince.bf"), dest = Path.Combine(output, "prince.bf");
        var (f, entries) = OpenBig(source); using (f)
        {
            var changed = new Dictionary<uint, byte[]>(); var sizes = new Dictionary<uint, uint>();
            var found = new HashSet<string>(StringComparer.Ordinal); int patches = 0, fontCopies = 0, fontSeen = 0;
            foreach (Entry e in entries)
            {
                string id = e.Id.ToString("X8");
                bool english = translations.Count > 0 && (id.StartsWith("FD1", StringComparison.Ordinal) || id.StartsWith("FD7", StringComparison.Ordinal));
                bool font = (atlas is not null || bundleAtlas is not null) && fontIds.Contains(e.Id);
                if (!english && !font) continue;
                byte[] stored = Read(f, e.Payload, e.Length);
                if (!TryDecodePop(stored, out byte[] decoded, out _, out string status)) throw new InvalidDataException($"Cannot decode resource {id}: {status}");
                int resourcePatches = 0;
                if (english)
                {
                    var result = EnglishText.PatchResource(decoded, translations, found);
                    decoded = result.data;
                    patches += result.patches;
                    resourcePatches += result.patches;
                }
                if (font)
                {
                    if (bundleAtlas is not null)
                    {
                        decoded = ReplaceUnicodeFontEntries(decoded, bundleAtlas, bundleDescriptor!, 256, e.Id);
                        fontSeen++; fontCopies++; resourcePatches++;
                    }
                    else
                    {
                        int result = ReplaceFontAtlas(decoded, atlas!);
                        if (result == 0) throw new InvalidDataException($"Font atlas key 2F008574 not found in expected resource {id}.");
                        fontSeen++;
                        if (result == 2) { fontCopies++; resourcePatches++; }
                    }
                }
                if (resourcePatches == 0) continue;
                byte[] payload = BuildCompressedPop(decoded, out uint actualSize);
                if (payload.Length > e.Length)
                    throw new InvalidDataException($"Compressed resource {id} exceeds its original BIG slot.");
                Array.Resize(ref payload, e.Length);
                changed.Add(e.Id, payload); sizes.Add(e.Id, actualSize);
            }
            var missingTranslations = translations.Keys.Where(k => !found.Contains(k)).ToList();
            int redundantAliases = 0;
            foreach (string alias in missingTranslations.ToArray())
            {
                // Older broad text dumps can include a substring inside a
                // longer NUL-terminated string, such as "No man can." inside
                // "(1220,20)…No man can.". The longer row owns those bytes.
                foreach (string longerSource in found)
                {
                    if (longerSource.Length <= alias.Length ||
                        !longerSource.Contains(alias, StringComparison.Ordinal)) continue;
                    missingTranslations.Remove(alias);
                    redundantAliases++;
                    Console.WriteLine($"Ignored non-standalone text row inside '{longerSource}': '{alias}'");
                    break;
                }
            }
            var decodedExamples = new Dictionary<uint, byte[]>();
            foreach (string fragment in missingTranslations.ToArray())
            {
                if (!translationLocations.TryGetValue(fragment, out var location) || location.offset <= 0) continue;
                Entry? example = entries.FirstOrDefault(e => e.Id == location.id);
                if (example is null) continue;
                if (!decodedExamples.TryGetValue(location.id, out byte[]? decodedExample))
                {
                    if (!TryDecodePop(Read(f, example.Payload, example.Length), out decodedExample, out _, out _)) continue;
                    decodedExamples.Add(location.id, decodedExample);
                }
                byte[] originalFragment = Latin.GetBytes(fragment);
                int at = location.offset;
                while (at < location.offset + 4 && at < decodedExample.Length && decodedExample[at] == (byte)' ' &&
                    (at + originalFragment.Length > decodedExample.Length ||
                     !decodedExample.AsSpan(at, originalFragment.Length).SequenceEqual(originalFragment))) at++;
                if (at + originalFragment.Length > decodedExample.Length ||
                    !decodedExample.AsSpan(at, originalFragment.Length).SequenceEqual(originalFragment) ||
                    decodedExample[at - 1] is not (>= 32 and <= 126 or >= 0xA0)) continue;
                missingTranslations.Remove(fragment);
                redundantAliases++;
                Console.WriteLine($"Ignored interior text fragment at {location.id:X8}+{at}: '{fragment}'");
            }
            if (missingTranslations.Count != 0)
                throw new InvalidDataException($"{missingTranslations.Count} translated strings were not found in the English resources: {string.Join(" | ", missingTranslations.Take(10))}");
            if (redundantAliases != 0) Console.WriteLine($"Ignored {redundantAliases} redundant substring row(s) already covered by longer translations.");
            if ((atlas is not null || bundleAtlas is not null) && fontSeen != fontIds.Count) throw new InvalidDataException($"Found {fontSeen}/{fontIds.Count} font atlas copies.");
            if (changed.Count == 0) return (0, 0);
            WriteRebuiltBig(f, entries, dest, changed, sizes);
            using var report = new StreamWriter(Path.Combine(output, "import_report.tsv"), false, new UTF8Encoding(false));
            report.WriteLine("translated_strings\tpatched_occurrences\tfont_copies\trebuilt_resources\toutput_bytes");
            report.WriteLine(Tsv(translations.Count, patches, fontCopies, sizes.Count, new FileInfo(dest).Length));
            return (patches, fontCopies);
        }
    }
    public static void ImportFontBundle(string game, string bundle, string output)
    {
        game = Path.GetFullPath(game); bundle = Path.GetFullPath(bundle); output = Path.GetFullPath(output);
        if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any()) throw new IOException("Output directory must be empty.");
        byte[] atlas = File.ReadAllBytes(Path.Combine(bundle, "atlas.bgra"));
        byte[] descriptor = File.ReadAllBytes(Path.Combine(bundle, "fontdesc.bin"));
        const int width = 1024;
        int height = atlas.Length / (width * 4);
        if (height is not (256 or 512)) throw new InvalidDataException("Expected a 1024x256 or 1024x512 font atlas.");
        if (atlas.Length != width * height * 4 || descriptor.Length < 36 || !descriptor.AsSpan(0, 8).SequenceEqual("FONTDESC"u8))
            throw new InvalidDataException("Invalid font bundle.");
        Directory.CreateDirectory(output);
        var fontIds = new HashSet<uint> { 0xFF0B5CBA, 0xFF0E01F5, 0xFF0E027E, 0xFF000CB9, 0xFF0624A8, 0xFF0C03FD };
        var (source, entries) = OpenBig(Path.Combine(game, "prince.bf"));
        using (source)
        {
            var changed = new Dictionary<uint, byte[]>(); var sizes = new Dictionary<uint, uint>();
            foreach (Entry e in entries.Where(x => fontIds.Contains(x.Id)))
            {
                if (!TryDecodePop(Read(source, e.Payload, e.Length), out byte[] decoded, out _, out string status))
                    throw new InvalidDataException($"Cannot decode font resource {e.Id:X8}: {status}");
                byte[] updated = ReplaceUnicodeFontEntries(decoded, atlas, descriptor, height, e.Id);
                byte[] compressed = BuildCompressedPop(updated, out uint physicalLength);
                if (compressed.Length > e.Length)
                    throw new InvalidDataException($"Compressed font resource {e.Id:X8} exceeds its original BIG slot.");
                Array.Resize(ref compressed, e.Length); // Preserve every archive offset.
                changed.Add(e.Id, compressed); sizes.Add(e.Id, physicalLength);
            }
            if (changed.Count != fontIds.Count) throw new InvalidDataException("Not all six font resources were found.");
            string target = Path.Combine(output, "prince.bf");
            WriteRebuiltBig(source, entries, target, changed, sizes);
            VerifyFontBundle(target, bundle);
            using var report = new StreamWriter(Path.Combine(output, "font_import_report.txt"), false, new UTF8Encoding(false));
            report.WriteLine("TTF font bundle imported into six resources.");
            report.WriteLine($"Atlas: {width}x{height} BGRA; {atlas.Length} bytes; SHA256 {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(atlas))}");
            report.WriteLine($"FONTDESC: {descriptor.Length} bytes; SHA256 {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(descriptor))}");
            report.WriteLine($"BIG: {new FileInfo(target).Length} bytes; source archive unchanged.");
            Console.WriteLine($"Imported font bundle into six resources: {target}");
        }
    }
    public static void VerifyFontBundle(string archive, string bundle)
    {
        archive = Path.GetFullPath(archive); bundle = Path.GetFullPath(bundle);
        byte[] expectedAtlas = File.ReadAllBytes(Path.Combine(bundle, "atlas.bgra"));
        byte[] expectedDescriptor = File.ReadAllBytes(Path.Combine(bundle, "fontdesc.bin"));
        int height = expectedAtlas.Length / (1024 * 4);
        if (height is not (256 or 512) || expectedAtlas.Length != 1024 * height * 4)
            throw new InvalidDataException("Invalid font atlas size.");
        var ids = new HashSet<uint> { 0xFF0B5CBA, 0xFF0E01F5, 0xFF0E027E, 0xFF000CB9, 0xFF0624A8, 0xFF0C03FD };
        var (file, entries) = OpenBig(archive);
        using (file)
        {
            int checkedCopies = 0;
            foreach (Entry e in entries.Where(x => ids.Contains(x.Id)))
            {
                if (!TryDecodePop(Read(file, e.Payload, e.Length), out byte[] decoded, out _, out string status))
                    throw new InvalidDataException($"Cannot decode {e.Id:X8}: {status}");
                int metadata = 0, image = 0, descriptor = 0;
                for (int p = 0; p + 12 <= decoded.Length;)
                {
                    uint size = U32(decoded, p), key = U32(decoded, p + 8);
                    if (size > decoded.Length - p - 12) throw new InvalidDataException($"Invalid FileEntry in {e.Id:X8}.");
                    int at = p + 12;
                    if (key == 0x2F008574)
                    {
                        if (size < 56 || U32(decoded, at + 12) != (((uint)height << 16) | 1024) || U32(decoded, at + 44) != 1024 || U32(decoded, at + 48) != height)
                            throw new InvalidDataException($"Font image header mismatch in {e.Id:X8}.");
                        if (size == 56) metadata++;
                        else if (size == 56 + expectedAtlas.Length && decoded.AsSpan(at + 56, expectedAtlas.Length).SequenceEqual(expectedAtlas)) image++;
                        else throw new InvalidDataException($"Font pixels mismatch in {e.Id:X8}.");
                    }
                    if (key == 0x16005A71)
                    {
                        if (!decoded.AsSpan(at, checked((int)size)).SequenceEqual(expectedDescriptor))
                            throw new InvalidDataException($"FONTDESC mismatch in {e.Id:X8}.");
                        descriptor++;
                    }
                    p = at + checked((int)size);
                }
                if (metadata != 1 || image != 1 || descriptor != 1)
                    throw new InvalidDataException($"Incomplete Unicode font in {e.Id:X8}.");
                checkedCopies++;
            }
            if (checkedCopies != ids.Count) throw new InvalidDataException("Missing font resource in archive.");
            Console.WriteLine($"Verified {checkedCopies} font copies against bundle: {archive}");
        }
    }
    private static byte[] ReplaceUnicodeFontEntries(byte[] decoded, byte[] atlas, byte[] descriptor, int height, uint resourceId)
    {
        using var output = new MemoryStream(decoded.Length + atlas.Length);
        int metadata = 0, image = 0, font = 0;
        Span<byte> prefix = stackalloc byte[4];
        for (int p = 0; p < decoded.Length;)
        {
            if (p + 12 > decoded.Length) throw new InvalidDataException($"Truncated FileEntry in {resourceId:X8}.");
            uint size = U32(decoded, p), key = U32(decoded, p + 8);
            if (size > decoded.Length - p - 12) throw new InvalidDataException($"Invalid FileEntry in {resourceId:X8}.");
            int start = p + 12; byte[] payload = decoded.AsSpan(start, checked((int)size)).ToArray();
            if (key == 0x2F008574)
            {
                if (payload.Length < 56 || U32(payload, 12) != ((256u << 16) | 1024) || U32(payload, 44) != 1024 || U32(payload, 48) != 256)
                    throw new InvalidDataException($"Unexpected original atlas header in {resourceId:X8}.");
                BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(12, 4), ((uint)height << 16) | 1024);
                BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(48, 4), (uint)height);
                if (payload.Length == 56) metadata++;
                else if (payload.Length == 56 + 1024 * 256 * 4)
                {
                    byte[] enlarged = new byte[56 + atlas.Length]; payload.AsSpan(0, 56).CopyTo(enlarged);
                    atlas.CopyTo(enlarged, 56); payload = enlarged; image++;
                }
                else throw new InvalidDataException($"Unexpected atlas pixel length in {resourceId:X8}.");
            }
            else if (key == 0x16005A71)
            {
                if (!payload.AsSpan().StartsWith("FONTDESC"u8)) throw new InvalidDataException($"Invalid FONTDESC in {resourceId:X8}.");
                payload = descriptor; font++;
            }
            BinaryPrimitives.WriteUInt32LittleEndian(prefix, (uint)payload.Length);
            output.Write(prefix); output.Write(decoded.AsSpan(p + 4, 8)); output.Write(payload);
            p = start + checked((int)size);
        }
        if (metadata != 1 || image != 1 || font != 1)
            throw new InvalidDataException($"Expected one atlas metadata, image and descriptor in {resourceId:X8}; got {metadata}/{image}/{font}.");
        return output.ToArray();
    }
    private static void WriteRebuiltBig(FileStream source, List<Entry> entries, string dest,
        Dictionary<uint, byte[]> changed, Dictionary<uint, uint> sizes)
    {
        // size.grs stores the unpadded physical resource length including the
        // four-byte BIG prefix. Its records are ID/size pairs, sorted by ID.
        Entry grs = entries.Single(e => e.Id == 0xFC000002);
        byte[] sizeTable = Read(source, grs.Payload, grs.Length);
        var seen = new HashSet<uint>();
        for (int p = 0; p + 8 <= sizeTable.Length; p += 8)
        {
            uint id = U32(sizeTable, p);
            if (sizes.TryGetValue(id, out uint actual))
            { BinaryPrimitives.WriteUInt32LittleEndian(sizeTable.AsSpan(p + 4, 4), actual); seen.Add(id); }
        }
        if (seen.Count != sizes.Count) throw new InvalidDataException("size.grs lacks a modified ID.");
        changed.Add(grs.Id, sizeTable);
        for (int i = 0; i < entries.Count - 1; i++)
            if (entries[i].Offset + 4L + entries[i].Length != entries[i + 1].Offset) throw new InvalidDataException("Noncontiguous BIG data layout.");
        using (var target = new FileStream(dest, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
        {
            CopyRange(source, target, 0, entries[0].Offset);
            long namesStart = 68L + 8L * U32(Read(source, 32, 4), 0);
            Span<byte> word = stackalloc byte[4], field = stackalloc byte[4];
            foreach (Entry e in entries)
            {
                long newOffset = target.Position;
                if (newOffset > uint.MaxValue) throw new InvalidDataException("Rebuilt BIG exceeds 32-bit offsets.");
                if (changed.TryGetValue(e.Id, out byte[]? value))
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(word, (uint)value.Length);
                    target.Write(word); target.Write(value);
                }
                else CopyRange(source, target, e.Offset, e.Length + 4L);
                long next = target.Position;
                BinaryPrimitives.WriteUInt32LittleEndian(field, (uint)newOffset); target.Position = 68L + e.Index * 8L; target.Write(field);
                if (changed.ContainsKey(e.Id))
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(field, (uint)changed[e.Id].Length);
                    target.Position = namesStart + e.Index * 84L; target.Write(field);
                }
                target.Position = next;
            }
            target.Flush(true);
        }
        var (check, rebuilt) = OpenBig(dest); using (check)
        {
            if (rebuilt.Count != entries.Count) throw new InvalidDataException("Rebuilt BIG index count differs.");
            foreach (Entry e in rebuilt.Where(x => sizes.ContainsKey(x.Id)))
                if (!TryDecodePop(Read(check, e.Payload, e.Length), out _, out _, out _)) throw new InvalidDataException($"Rebuilt POP block {e.Id:X8} cannot be decoded.");
        }
    }
    static int ReplaceFontAtlas(byte[] decoded, byte[] atlas)
    {
        for (int pos = 0; pos + 12 <= decoded.Length;)
        {
            uint size = U32(decoded, pos), key = U32(decoded, pos + 8);
            if (size > decoded.Length - pos - 12) break;
            int at = pos + 12, end = at + (int)size;
            if (key == 0x2F008574 && size >= 56 + atlas.Length && U32(decoded, at + 4) == 0xFFFFFFFF && U32(decoded, at + 24) == 0xCAD01234 && U32(decoded, at + 32) == 0xC0DEC0DE && U32(decoded, at + 40) == 0 && U32(decoded, at + 44) == 1024 && U32(decoded, at + 48) == 256)
            {
                var pixels = decoded.AsSpan(at + 56, atlas.Length);
                if (pixels.SequenceEqual(atlas)) return 1;
                atlas.CopyTo(pixels); return 2;
            }
            pos = end;
        }
        return 0;
    }
    static byte[] BuildCompressedPop(byte[] decoded, out uint actualSize)
    {
        using var stream = new MemoryStream(); int cursor = 0; Span<byte> pair = stackalloc byte[8];
        while (cursor < decoded.Length)
        {
            int n = Math.Min(131072, decoded.Length - cursor);
            byte[] raw = decoded.AsSpan(cursor, n).ToArray();
            byte[] compressed = SharpLzo.Lzo.Compress(SharpLzo.CompressionMode.Lzo1x_999, raw);
            byte[] stored = compressed.Length < raw.Length ? compressed : raw;
            BinaryPrimitives.WriteUInt32LittleEndian(pair[..4], (uint)n);
            BinaryPrimitives.WriteUInt32LittleEndian(pair[4..], (uint)stored.Length);
            stream.Write(pair); stream.Write(stored); cursor += n;
        }
        if (decoded.Length % 131072 == 0) stream.Write(new byte[8]);
        actualSize = checked((uint)(stream.Length + 4));
        int total = checked((int)(((stream.Length + 4 + 2047) / 2048) * 2048));
        byte[] payload = new byte[total - 4]; stream.Position = 0; stream.ReadExactly(payload.AsSpan(0, (int)stream.Length));
        return payload;
    }
    static void CopyRange(FileStream source, FileStream target, long start, long length)
    {
        source.Position = start; byte[] buffer = new byte[1024 * 1024];
        while (length > 0)
        {
            int n = source.Read(buffer, 0, (int)Math.Min(buffer.Length, length));
            if (n == 0) throw new EndOfStreamException(); target.Write(buffer, 0, n); length -= n;
        }
    }
}
