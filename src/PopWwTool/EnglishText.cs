using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;

internal static class EnglishText
{
    private static readonly Regex SubtitleCoordinate = new(@"^/?\(\d+,\d+\)", RegexOptions.Compiled);
    private static readonly Encoding OriginalTextEncoding = Encoding.GetEncoding(1252);
    private sealed record TextRun(int Offset, int Length, string Value);
    private sealed class FilePart(byte[] header, byte[] payload)
    {
        public byte[] Header { get; } = header;
        public byte[] Payload { get; set; } = payload;
        public uint Key => U32(Header, 8);
    }

    private static uint U32(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset, 4));

    private static List<TextRun> NullTerminatedRuns(byte[] payload)
    {
        var result = new List<TextRun>();
        for (int p = 0; p < payload.Length;)
        {
            if (!IsPrintableTextByte(payload[p])) { p++; continue; }
            int start = p;
            while (p < payload.Length && IsPrintableTextByte(payload[p])) p++;
            if (p < payload.Length && payload[p] == 0)
                result.Add(new TextRun(start, p - start, OriginalTextEncoding.GetString(payload, start, p - start)));
        }
        return result;
    }

    private static bool IsPrintableTextByte(byte value) =>
        value is >= 32 and <= 126 or >= 0xA0 and <= 0xFF or >= 0x80 and <= 0x9F
        && value is not (0x81 or 0x8D or 0x8F or 0x90 or 0x9D);

    private static bool IsOffsetTable(byte[] offsets, byte[] text)
    {
        if (offsets.Length == 0 || offsets.Length % 4 != 0 || U32(offsets, 0) != 0) return false;
        int previous = -1;
        for (int at = 0; at < offsets.Length; at += 4)
        {
            uint offset = U32(offsets, at);
            if (offset <= previous || offset >= text.Length ||
                (offset > 0 && text[offset - 1] != 0)) return false;
            previous = checked((int)offset);
        }
        return true;
    }

    public static void Refresh(string archive, string existingTsv, string outputTsv)
    {
        if (Path.GetFullPath(existingTsv).Equals(Path.GetFullPath(outputTsv), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Write the refreshed TSV to a separate path.");
        var rows = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (string line in File.ReadLines(existingTsv, Encoding.UTF8).Skip(1).Where(s => s.Length > 0))
        {
            string[] row = Tool.Row(line, 5);
            if (!rows.TryAdd(row[0], row)) throw new InvalidDataException($"Duplicate English text: {row[0]}");
        }

        var subtitles = new Dictionary<string, (int count, string id, int offset)>(StringComparer.Ordinal);
        var (file, entries) = Tool.OpenBig(archive);
        using (file)
        foreach (Entry entry in entries.Where(e => IsEnglish(e.Id)))
        {
            if (!Tool.TryDecodePop(Tool.Read(file, entry.Payload, entry.Length), out byte[] decoded, out _, out string status))
                throw new InvalidDataException($"Cannot decode English resource {entry.Id:X8}: {status}");
            uint previousKey = 0;
            byte[]? previousPayload = null;
            for (int p = 0; p < decoded.Length;)
            {
                if (p + 12 > decoded.Length) throw new InvalidDataException($"Truncated entry in {entry.Id:X8}.");
                uint size = U32(decoded, p), key = U32(decoded, p + 8);
                if (size > decoded.Length - p - 12) throw new InvalidDataException($"Invalid entry size in {entry.Id:X8}.");
                int at = p + 12;
                byte[] payload = decoded.AsSpan(at, checked((int)size)).ToArray();
                if ((key >> 24) is 0x2F or 0x26)
                {
                    List<TextRun> runs = NullTerminatedRuns(payload);
                    bool subtitleEntry = runs.Any(r => SubtitleCoordinate.IsMatch(r.Value) && r.Value.Any(char.IsLetter));
                    bool tutorialEntry = (key >> 24) == 0x26 && previousPayload is not null &&
                        previousKey == key - 1 && IsOffsetTable(previousPayload, payload) &&
                        runs.Any(r => r.Value.Contains("Tutorial", StringComparison.OrdinalIgnoreCase));
                    if (subtitleEntry || tutorialEntry) foreach (TextRun run in runs)
                    {
                        if (run.Value == "(-1,-1)End" || !run.Value.Any(char.IsLetter)) continue;
                        if (subtitles.TryGetValue(run.Value, out var old))
                            subtitles[run.Value] = (old.count + 1, old.id, old.offset);
                        else subtitles.Add(run.Value, (1, entry.Id.ToString("X8"), at + run.Offset));
                    }
                }
                previousKey = key;
                previousPayload = payload;
                p = at + checked((int)size);
            }
        }
        int normalized = 0;
        foreach (string alias in rows.Keys.Where(k => k.StartsWith("/(" , StringComparison.Ordinal) && subtitles.ContainsKey(k[1..])).ToArray())
        {
            string[] old = rows[alias];
            string canonical = alias[1..];
            string translation = old[4].StartsWith("/", StringComparison.Ordinal) ? old[4][1..] : old[4];
            rows.Remove(alias);
            if (rows.TryGetValue(canonical, out string[]? current))
            {
                if (current[4].Length != 0 && translation.Length != 0 && current[4] != translation)
                    throw new InvalidDataException($"Conflicting translations for {canonical}.");
                if (current[4].Length == 0) current[4] = translation;
            }
            else
            {
                old[0] = canonical; old[4] = translation;
                rows.Add(canonical, old);
            }
            normalized++;
        }
        int added = 0;
        foreach (var (value, info) in subtitles)
        {
            if (rows.TryGetValue(value, out string[]? row))
            {
                row[1] = info.count.ToString(System.Globalization.CultureInfo.InvariantCulture);
                row[2] = info.id;
                row[3] = info.offset.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            else
            {
                rows.Add(value, [value, info.count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    info.id, info.offset.ToString(System.Globalization.CultureInfo.InvariantCulture), ""]);
                added++;
            }
        }
        using var writer = new StreamWriter(outputTsv, false, new UTF8Encoding(false));
        writer.WriteLine("original\toccurrences\texample_id\texample_decoded_offset\ttranslation");
        foreach (string[] row in rows.Values.OrderBy(r => r[0], StringComparer.Ordinal))
            writer.WriteLine(Tool.Tsv(row[0], row[1], row[2], row[3], row[4]));
        Console.WriteLine($"English text: {rows.Count} rows, {subtitles.Count} distinct subtitle/tutorial segments, {added} newly recovered, {normalized} malformed slash prefixes corrected; translations preserved.");
    }

    public static (byte[] data, int patches) PatchResource(byte[] decoded,
        Dictionary<string, byte[]> translations, HashSet<string> found)
    {
        var parts = new List<FilePart>();
        for (int p = 0; p < decoded.Length;)
        {
            if (p + 12 > decoded.Length) throw new InvalidDataException("Truncated English FileEntry.");
            uint size = U32(decoded, p);
            if (size > decoded.Length - p - 12) throw new InvalidDataException("Invalid English FileEntry size.");
            int at = p + 12;
            parts.Add(new FilePart(decoded.AsSpan(p, 12).ToArray(), decoded.AsSpan(at, checked((int)size)).ToArray()));
            p = at + checked((int)size);
        }

        int patches = 0;
        for (int index = 0; index < parts.Count; index++)
        {
            FilePart part = parts[index];
            byte[] payload = part.Payload;
            using var updated = new MemoryStream(payload.Length + 512);
            int cursor = 0;
            List<TextRun> runs = NullTerminatedRuns(payload);
            bool subtitleEntry = (part.Key >> 24) == 0x2F &&
                runs.Any(r => SubtitleCoordinate.IsMatch(r.Value) && r.Value.Any(char.IsLetter));
            bool pairedOffsetTable = index > 0 && IsOffsetTable(parts[index - 1].Payload, payload);
            bool tutorialEntry = (part.Key >> 24) == 0x26 && pairedOffsetTable &&
                runs.Any(r => r.Value.Contains("Tutorial", StringComparison.OrdinalIgnoreCase));
            bool variableTextEntry = pairedOffsetTable;
            var lengthChanges = new List<(int offset, int delta)>();
            foreach (TextRun run in runs)
            {
                if (!translations.TryGetValue(run.Value, out byte[]? value)) continue;
                if (value.Contains((byte)0)) throw new InvalidDataException($"NUL in translation for '{run.Value}'.");
                Match prefix = SubtitleCoordinate.Match(run.Value);
                if (subtitleEntry && prefix.Success)
                {
                    byte[] expected = Encoding.ASCII.GetBytes(prefix.Value);
                    if (!value.AsSpan().StartsWith(expected))
                    {
                        // A common TSV typo drops only the opening parenthesis.
                        if (expected[0] == (byte)'(' && value.AsSpan().StartsWith(expected.AsSpan(1)))
                            value = [expected[0], .. value];
                        else if (value.Length == 0 || value[0] is (byte)'(' or (byte)'/' ||
                            (value[0] is >= (byte)'0' and <= (byte)'9' &&
                             Encoding.ASCII.GetString(value).Contains(')')))
                            throw new InvalidDataException($"Invalid subtitle coordinate prefix in translation for '{run.Value}'.");
                        else value = [.. expected, .. value];
                    }
                }
                if (tutorialEntry)
                {
                    foreach (byte control in new byte[] { 0xB3, 0xB5, 0xB6, 0xB9, 0xBA, 0xBB, 0xBC, 0xBD, 0xBE })
                    {
                        int oldCount = payload.AsSpan(run.Offset, run.Length).Count(control);
                        int newCount = value.AsSpan().Count(control);
                        if (oldCount != newCount)
                            throw new InvalidDataException($"Preserve tutorial control byte 0x{control:X2} in '{run.Value}'.");
                    }
                }
                if (!variableTextEntry && value.Length > run.Length)
                    throw new InvalidDataException($"Translation for '{run.Value}' exceeds its {run.Length}-byte non-subtitle slot.");
                updated.Write(payload.AsSpan(cursor, run.Offset - cursor));
                updated.Write(value);
                if (!variableTextEntry && value.Length < run.Length)
                    updated.Write(new byte[run.Length - value.Length]);
                int delta = variableTextEntry ? value.Length - run.Length : 0;
                if (delta != 0) lengthChanges.Add((run.Offset, delta));
                cursor = run.Offset + run.Length;
                found.Add(run.Value); patches++;
            }
            updated.Write(payload.AsSpan(cursor));
            part.Payload = updated.ToArray();

            if (lengthChanges.Count == 0) continue;
            if (index == 0 || !IsOffsetTable(parts[index - 1].Payload, payload))
                throw new InvalidDataException($"Text offset table missing before key {part.Key:X8}.");
            byte[] offsets = parts[index - 1].Payload;
            if (offsets.Length == 0 || offsets.Length % 4 != 0 || U32(offsets, 0) != 0)
                throw new InvalidDataException($"Invalid subtitle offset table for key {part.Key:X8}.");
            int previous = -1;
            for (int at = 0; at < offsets.Length; at += 4)
            {
                int oldOffset = checked((int)U32(offsets, at));
                if (oldOffset <= previous || oldOffset >= payload.Length ||
                    (oldOffset > 0 && payload[oldOffset - 1] != 0))
                    throw new InvalidDataException($"Invalid subtitle string offset for key {part.Key:X8}.");
                int newOffset = oldOffset + lengthChanges.Where(c => c.offset < oldOffset).Sum(c => c.delta);
                if (newOffset < 0 || newOffset >= part.Payload.Length ||
                    (newOffset > 0 && part.Payload[newOffset - 1] != 0))
                    throw new InvalidDataException($"Rebuilt subtitle offset is invalid for key {part.Key:X8}.");
                BinaryPrimitives.WriteUInt32LittleEndian(offsets.AsSpan(at, 4), checked((uint)newOffset));
                previous = oldOffset;
            }
        }

        using var output = new MemoryStream(decoded.Length + 4096);
        Span<byte> header = stackalloc byte[12];
        foreach (FilePart part in parts)
        {
            part.Header.CopyTo(header);
            BinaryPrimitives.WriteUInt32LittleEndian(header, checked((uint)part.Payload.Length));
            output.Write(header); output.Write(part.Payload);
        }
        return (output.ToArray(), patches);
    }

    private static bool IsEnglish(uint id) => (id >> 24) is 0xFD && ((id >> 20) & 0xF) is 1 or 7;
}
