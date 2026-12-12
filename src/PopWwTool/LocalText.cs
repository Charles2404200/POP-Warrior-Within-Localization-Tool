using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;

// POPData.BF contains the real menu localization table in pop4pclocal.dat.
// Preserve every comment, key spelling, space and original line ending.
internal static class LocalText
{
    private sealed record Item(string Section, string Key, int Occurrence, string Original, int ValueStart, int ValueLength);
    private static readonly Encoding Latin = Encoding.GetEncoding(1252);
    private static uint U32(ReadOnlySpan<byte> b, int p) => BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(p, 4));
    private static string Esc(string s) => s.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\r", "\\r").Replace("\n", "\\n");
    private static string Unesc(string s) => Regex.Replace(s, @"\\(\\|t|r|n)", m => m.Groups[1].Value switch { "t" => "\t", "r" => "\r", "n" => "\n", _ => "\\" });
    private static string Tsv(params object[] values) => string.Join('\t', values.Select(v => Esc(Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "")));
    private static List<Item> Parse(string content)
    {
        var result = new List<Item>(); var occurrence = new Dictionary<string, int>(StringComparer.Ordinal);
        string section = "";
        foreach (Match line in Regex.Matches(content, @"[^\r\n]*(?:\r\n|\r|\n|$)"))
        {
            if (line.Length == 0) continue;
            string body = line.Value.TrimEnd('\r', '\n'); string trimmed = body.Trim();
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']')) { section = trimmed[1..^1]; continue; }
            if (section.Length == 0 || trimmed.Length == 0 || trimmed.StartsWith(';')) continue;
            int equal = body.IndexOf('='); if (equal < 0) continue;
            string key = body[..equal].Trim(); if (key.Length == 0) continue;
            int start = equal + 1; while (start < body.Length && body[start] is ' ' or '\t') start++;
            string original = body[start..]; string token = section + "\0" + key;
            occurrence.TryGetValue(token, out int ordinal); occurrence[token] = ordinal + 1;
            result.Add(new Item(section, key, ordinal, original, line.Index + start, original.Length));
        }
        return result;
    }
    public static void Dump(string sourcePath, string outputPath)
    {
        string content = Latin.GetString(File.ReadAllBytes(sourcePath)); var items = Parse(content);
        using var w = new StreamWriter(outputPath, false, new UTF8Encoding(false));
        w.WriteLine("section\tkey\toccurrence\toriginal\ttranslation");
        foreach (var item in items) w.WriteLine(Tsv(item.Section, item.Key, item.Occurrence, item.Original, ""));
        Console.WriteLine($"POPData localization: {items.Count} key/value lines");
    }
    public static int Import(string game, string edited, string output, Encoding encoding)
    {
        string table = Path.Combine(edited, "local_text.tsv");
        if (!File.Exists(table)) return 0; // Older dumps may predate this table.
        var changes = new Dictionary<(string section, string key, int ordinal), (string old, string value)>();
        var expectedKeys = new List<(string section, string key, int ordinal)>();
        foreach (string line in File.ReadLines(table, Encoding.UTF8).Skip(1).Where(s => s.Length != 0))
        {
            string[] cells = line.Split('\t').Select(Unesc).ToArray();
            if (cells.Length != 5) throw new InvalidDataException("local_text.tsv must have five columns.");
            var key = (cells[0], cells[1], int.Parse(cells[2], System.Globalization.CultureInfo.InvariantCulture));
            expectedKeys.Add(key);
            if (cells[4].Length == 0 || cells[4] == cells[3]) continue;
            if (cells[4].IndexOfAny(['\r', '\n', '\0']) >= 0) throw new InvalidDataException("POPData value cannot contain CR, LF or NUL; use literal || for menu line breaks.");
            if (!changes.TryAdd(key, (cells[3], cells[4]))) throw new InvalidDataException("Duplicate POPData translation row.");
        }
        if (changes.Count == 0) return 0;
        byte[] archive = File.ReadAllBytes(Path.Combine(game, "POPData.BF"));
        int header = checked((int)U32(archive, 0)); int dataBase = 4 + header;
        int entry = 4, dataStart = -1, oldLength = -1;
        while (entry < dataBase)
        {
            if (entry + 20 > dataBase) throw new InvalidDataException("Truncated POPData entry.");
            uint relative = U32(archive, entry + 4), length = U32(archive, entry + 8), nameLength = U32(archive, entry + 16);
            if (nameLength == 0 || nameLength > 1024 || entry + 20 + nameLength > dataBase) throw new InvalidDataException("Invalid POPData filename.");
            string name = Encoding.ASCII.GetString(archive, entry + 20, (int)nameLength).TrimEnd('\0');
            if (name.Equals("pop4pclocal.dat", StringComparison.OrdinalIgnoreCase)) { dataStart = checked(dataBase + (int)relative); oldLength = checked((int)length); break; }
            entry += 20 + (int)nameLength;
        }
        if (dataStart < 0 || dataStart + oldLength != archive.Length) throw new InvalidDataException("Expected pop4pclocal.dat to be the last POPData entry.");
        string content = Latin.GetString(archive, dataStart, oldLength); var items = Parse(content);
        if (!expectedKeys.SequenceEqual(items.Select(i => (i.Section, i.Key, i.Occurrence))))
            throw new InvalidDataException("POPData key order differs from local_text.tsv.");
        // Character indexes match byte indexes under the one-byte Latin
        // source decode. Copy untouched bytes verbatim so INI section syntax
        // remains ASCII when translated values use a custom byte mapping.
        using var text = new MemoryStream(); int cursor = 0; var found = new HashSet<(string, string, int)>();
        foreach (var item in items)
        {
            var key = (item.Section, item.Key, item.Occurrence);
            if (!changes.TryGetValue(key, out var change)) continue;
            byte[] translated = encoding.GetBytes(change.value);
            text.Write(archive.AsSpan(dataStart + cursor, item.ValueStart - cursor));
            text.Write(translated); cursor = item.ValueStart + item.ValueLength;
            found.Add(key);
        }
        if (found.Count != changes.Count) throw new InvalidDataException("Some POPData translation keys were not found.");
        text.Write(archive.AsSpan(dataStart + cursor, oldLength - cursor)); byte[] newContent = text.ToArray();
        byte[] result = new byte[dataStart + newContent.Length]; archive.AsSpan(0, dataStart).CopyTo(result);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(entry + 8, 4), (uint)newContent.Length);
        newContent.CopyTo(result, dataStart);
        if (result.AsSpan().SequenceEqual(archive)) return 0;
        File.WriteAllBytes(Path.Combine(output, "POPData.BF"), result);
        return changes.Count;
    }
}
