using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

internal static class FontMetrics
{
    private static readonly uint[] ResourceIds = [0xFF0B5CBA, 0xFF0E01F5, 0xFF0E027E, 0xFF000CB9, 0xFF0624A8, 0xFF0C03FD];
    private sealed record Glyph(uint Code, int UvOffset, float U0, float V0, float U1, float V1,
        int MetricOffset, float MetricA, float MetricB);

    private static uint U32(ReadOnlySpan<byte> b, int p) => BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(p, 4));
    private static float F32(ReadOnlySpan<byte> b, int p) => BinaryPrimitives.ReadSingleLittleEndian(b.Slice(p, 4));

    public static void Dump(string gameOrArchive, string csvPath)
    {
        string archive = Directory.Exists(gameOrArchive)
            ? Path.Combine(Path.GetFullPath(gameOrArchive), "prince.bf")
            : Path.GetFullPath(gameOrArchive);
        var (file, entries) = Tool.OpenBig(archive);
        byte[]? reference = null;
        int referenceOffset = -1;
        int atlasWidth = 0, atlasHeight = 0;
        using (file)
        {
            foreach (uint id in ResourceIds)
            {
                Entry e = entries.Single(x => x.Id == id);
                if (!Tool.TryDecodePop(Tool.Read(file, e.Payload, e.Length), out byte[] decoded, out _, out string status))
                    throw new InvalidDataException($"Cannot decode font resource {id:X8}: {status}");
                var (data, offset) = FindDescriptor(decoded, id);
                var (width, height) = FindAtlasDimensions(decoded, id);
                if (atlasWidth != 0 && (width != atlasWidth || height != atlasHeight))
                    throw new InvalidDataException("Font atlas dimensions differ across resources.");
                atlasWidth = width; atlasHeight = height;
                if (reference is not null && !reference.AsSpan().SequenceEqual(data))
                    throw new InvalidDataException($"FONTDESC in {id:X8} differs from another copy; export each variant separately.");
                if (reference is null) { reference = data; referenceOffset = offset; }
            }
        }
        if (reference is null) throw new InvalidDataException("FONTDESC was not found.");
        List<Glyph> glyphs = Parse(reference);
        string? parent = Path.GetDirectoryName(Path.GetFullPath(csvPath));
        if (parent is not null) Directory.CreateDirectory(parent);
        using var writer = new StreamWriter(csvPath, false, new UTF8Encoding(true));
        writer.WriteLine("source_resource_id,glyph_index,code_dec,code_hex,character_ascii,character_unicode,character_cp1252_candidate,x,y,width,height,u0,v0,u1,v1,metric_a_raw,metric_b_raw,decoded_uv_record_offset,decoded_metric_record_offset");
        for (int i = 0; i < glyphs.Count; i++)
        {
            Glyph g = glyphs[i];
            int x0 = Pixel(g.U0, atlasWidth), y0 = Pixel(g.V0, atlasHeight);
            int x1 = Pixel(g.U1, atlasWidth), y1 = Pixel(g.V1, atlasHeight);
            if (x1 <= x0 || y1 <= y0 || x0 < -atlasWidth || y0 < -atlasHeight || x1 > 2 * atlasWidth || y1 > 2 * atlasHeight)
                throw new InvalidDataException($"Invalid atlas rectangle for code {g.Code}.");
            string ch = g.Code is >= 32 and <= 126 ? ((char)g.Code).ToString() : "";
            string unicode = g.Code is >= 32 and <= 0x10FFFF && g.Code is not (>= 0x7F and <= 0x9F)
                ? char.ConvertFromUtf32((int)g.Code) : "";
            string cp1252 = g.Code <= 255 ? Encoding.GetEncoding(1252).GetString([(byte)g.Code]) : "";
            writer.WriteLine(string.Join(',',
                $"{ResourceIds[0]:X8}",
                i.ToString(CultureInfo.InvariantCulture),
                g.Code.ToString(CultureInfo.InvariantCulture),
                $"0x{g.Code:X2}",
                Csv(ch),
                Csv(unicode),
                Csv(cp1252),
                x0.ToString(CultureInfo.InvariantCulture),
                y0.ToString(CultureInfo.InvariantCulture),
                (x1 - x0).ToString(CultureInfo.InvariantCulture),
                (y1 - y0).ToString(CultureInfo.InvariantCulture),
                Float(g.U0), Float(g.V0), Float(g.U1), Float(g.V1), Float(g.MetricA), Float(g.MetricB),
                (referenceOffset + g.UvOffset).ToString(CultureInfo.InvariantCulture),
                (referenceOffset + g.MetricOffset).ToString(CultureInfo.InvariantCulture)));
        }
        Console.WriteLine($"FONTDESC: {glyphs.Count} glyphs, atlas {atlasWidth}x{atlasHeight}; six identical descriptors; SHA256 {Convert.ToHexString(SHA256.HashData(reference))}");
    }

    private static string Float(float value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static string Csv(string value) => '"' + value.Replace("\"", "\"\"") + '"';
    private static int Pixel(float uv, int dimension)
    {
        double value = uv * dimension;
        int rounded = checked((int)Math.Round(value));
        if (Math.Abs(value - rounded) > 0.0001) throw new InvalidDataException($"UV {uv} is not on a pixel boundary.");
        return rounded;
    }
    private static (byte[] payload, int payloadOffset) FindDescriptor(byte[] decoded, uint resourceId)
    {
        byte[]? found = null; int offset = -1;
        for (int pos = 0; pos + 12 <= decoded.Length;)
        {
            uint size = U32(decoded, pos), key = U32(decoded, pos + 8);
            if (size > decoded.Length - pos - 12) throw new InvalidDataException($"Invalid FileEntry in {resourceId:X8} at {pos}.");
            if (key == 0x16005A71)
            {
                if (found is not null) throw new InvalidDataException($"Multiple FONTDESC entries in {resourceId:X8}.");
                found = decoded.AsSpan(pos + 12, checked((int)size)).ToArray();
                offset = pos + 12;
            }
            pos += 12 + checked((int)size);
        }
        if (found is null) throw new InvalidDataException($"FONTDESC key 16005A71 missing in {resourceId:X8}.");
        return (found, offset);
    }
    private static (int width, int height) FindAtlasDimensions(byte[] decoded, uint resourceId)
    {
        for (int pos = 0; pos + 12 <= decoded.Length;)
        {
            uint size = U32(decoded, pos), key = U32(decoded, pos + 8);
            if (size > decoded.Length - pos - 12) throw new InvalidDataException($"Invalid FileEntry in {resourceId:X8}.");
            int at = pos + 12;
            if (key == 0x2F008574 && size > 56)
            {
                int width = checked((int)U32(decoded, at + 44)), height = checked((int)U32(decoded, at + 48));
                if (width <= 0 || height <= 0 || size != 56L + width * (long)height * 4)
                    throw new InvalidDataException($"Invalid font atlas size in {resourceId:X8}.");
                return (width, height);
            }
            pos += 12 + checked((int)size);
        }
        throw new InvalidDataException($"Font atlas missing in {resourceId:X8}.");
    }
    private static List<Glyph> Parse(byte[] data)
    {
        if (data.Length < 36 || !data.AsSpan(0, 8).SequenceEqual("FONTDESC"u8) || U32(data, 8) != 1)
            throw new InvalidDataException("Unexpected FONTDESC header.");
        var uvRecords = new List<(uint code, int offset, float u0, float v0, float u1, float v1)>();
        int p = 12;
        while (p + 4 <= data.Length && U32(data, p) != uint.MaxValue)
        {
            if (p + 20 > data.Length) throw new InvalidDataException("Truncated FONTDESC UV record.");
            uint code = U32(data, p);
            if (code < 32 || code > 0x10FFFF || code is >= 0xD800 and <= 0xDFFF || uvRecords.Any(x => x.code == code))
                throw new InvalidDataException("Invalid or duplicate FONTDESC code.");
            float u0 = F32(data, p + 4), v0 = F32(data, p + 8), u1 = F32(data, p + 12), v1 = F32(data, p + 16);
            if (!float.IsFinite(u0) || !float.IsFinite(v0) || !float.IsFinite(u1) || !float.IsFinite(v1))
                throw new InvalidDataException("Nonfinite FONTDESC UV.");
            uvRecords.Add((code, p, u0, v0, u1, v1)); p += 20;
        }
        if (p + 4 > data.Length || U32(data, p) != uint.MaxValue) throw new InvalidDataException("Missing FONTDESC UV sentinel.");
        p += 4;
        var glyphs = new List<Glyph>(uvRecords.Count);
        foreach (var uv in uvRecords)
        {
            if (p + 12 > data.Length || U32(data, p) != uv.code) throw new InvalidDataException($"FONTDESC metric code mismatch at {p}.");
            float a = F32(data, p + 4), b = F32(data, p + 8);
            if (!float.IsFinite(a) || !float.IsFinite(b)) throw new InvalidDataException("Nonfinite FONTDESC metric.");
            glyphs.Add(new Glyph(uv.code, uv.offset, uv.u0, uv.v0, uv.u1, uv.v1, p, a, b)); p += 12;
        }
        if (p + 4 != data.Length || U32(data, p) != uint.MaxValue) throw new InvalidDataException("Unexpected FONTDESC trailing data.");
        return glyphs;
    }
}
