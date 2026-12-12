using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

// Jade FileEntry and texture header layout cross-checked with FulGerNet/pop-bf-lab.
internal static class TextureResearch
{
    static uint U32(ReadOnlySpan<byte> b, int p) => BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(p, 4));
    static short I16(ReadOnlySpan<byte> b, int p) => BinaryPrimitives.ReadInt16LittleEndian(b.Slice(p, 2));
    public static void ScanGap(string archive)
    {
        var (file, entries) = Tool.OpenBig(archive);
        using (file)
        {
            byte[] h = Tool.Read(file, 0, 68);
            long start = 68L + 8L * U32(h, 32) + 84L * entries.Count, end = entries[0].Offset;
            byte[] buffer = new byte[1024 * 1024]; long nonzero = 0, first = -1, last = -1;
            file.Position = start;
            while (file.Position < end)
            {
                long baseAt = file.Position; int n = file.Read(buffer, 0, (int)Math.Min(buffer.Length, end - baseAt)); if (n == 0) break;
                for (int i = 0; i < n; i++) if (buffer[i] != 0) { nonzero++; if (first < 0) first = baseAt + i; last = baseAt + i; }
            }
            Console.WriteLine($"Gap [{start}, {end}): {end-start} bytes; nonzero={nonzero}; first={first}; last={last}");
        }
    }
    public static void DumpFontAtlas(string game, string output)
    {
        string archive = Directory.Exists(game) ? Path.Combine(Path.GetFullPath(game), "prince.bf") : Path.GetFullPath(game);
        output = Path.GetFullPath(output);
        if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any()) throw new IOException("Font output directory must be empty.");
        Directory.CreateDirectory(output);
        uint[] ids = [0xFF0B5CBA,0xFF0E01F5,0xFF0E027E,0xFF000CB9,0xFF0624A8,0xFF0C03FD];
        var (file, entries) = Tool.OpenBig(archive); byte[]? reference = null;
        using (file)
        using (var writer = new StreamWriter(Path.Combine(output,"copies.tsv"),false,new UTF8Encoding(false)))
        {
            writer.WriteLine("archive_index\tarchive_id\ttexture_key\tdecoded_pixel_offset\twidth\theight\tsha256_bgra");
            foreach (uint id in ids)
            {
                Entry e = entries.Single(x => x.Id == id);
                if (!Tool.TryDecodePop(Tool.Read(file,e.Payload,e.Length),out byte[] decoded,out _,out string status)) throw new InvalidDataException($"Cannot decode font copy {id:X8}: {status}");
                int at = FindFontPixels(decoded); if (at < 0) throw new InvalidDataException($"Font atlas missing in {id:X8}.");
                byte[] bgra = decoded.AsSpan(at, 1024*256*4).ToArray();
                if (reference is not null && !reference.AsSpan().SequenceEqual(bgra)) throw new InvalidDataException("Font copies differ; inspect them separately.");
                reference ??= bgra;
                writer.WriteLine(string.Join('\t',e.Index,id.ToString("X8"),"2F008574",at,1024,256,Convert.ToHexString(SHA256.HashData(bgra))));
            }
        }
        if (reference is null) throw new InvalidDataException("No font atlas was found.");
        File.WriteAllBytes(Path.Combine(output,"atlas.bgra"),reference);
        byte[] rgba=new byte[reference.Length],alpha=new byte[1024*256],black=new byte[reference.Length];
        for(int p=0;p<1024*256;p++)
        {
            int o=4*p; byte a=reference[o+3]; alpha[p]=a;
            rgba[o]=reference[o+2];rgba[o+1]=reference[o+1];rgba[o+2]=reference[o];rgba[o+3]=a;
            black[o]=(byte)(rgba[o]*a/255);black[o+1]=(byte)(rgba[o+1]*a/255);black[o+2]=(byte)(rgba[o+2]*a/255);black[o+3]=255;
        }
        WritePng(Path.Combine(output,"atlas.png"),1024,256,rgba,4);
        WritePng(Path.Combine(output,"atlas_alpha.png"),1024,256,alpha);
        WritePng(Path.Combine(output,"atlas_preview_black.png"),1024,256,black,4);
        Console.WriteLine($"Font atlas: 1024x256 BGRA, six identical BIG copies; SHA256 {Convert.ToHexString(SHA256.HashData(reference))}");
    }
    static int FindFontPixels(byte[] decoded)
    {
        for(int pos=0;pos+12<=decoded.Length;)
        {
            uint size=U32(decoded,pos),key=U32(decoded,pos+8);if(size>decoded.Length-pos-12)break;
            int at=pos+12,end=at+(int)size;
            if(key==0x2F008574&&size>=56+1024*256*4&&U32(decoded,at+4)==0xFFFFFFFF&&U32(decoded,at+24)==0xCAD01234&&U32(decoded,at+32)==0xC0DEC0DE&&U32(decoded,at+40)==0&&U32(decoded,at+44)==1024&&U32(decoded,at+48)==256)return at+56;
            pos=end;
        }
        return -1;
    }
    public static void DiffPages(string left, string right, string output)
    {
        using var a = File.OpenRead(left); using var b = File.OpenRead(right);
        if (a.Length != b.Length) throw new InvalidDataException("Archive lengths differ.");
        using var writer = new StreamWriter(output, false, new UTF8Encoding(false));
        writer.WriteLine("page\toffset\tchanged_bytes");
        byte[] x = new byte[2048], y = new byte[2048]; long page = 0, changedPages = 0, changedBytes = 0;
        while (a.Position < a.Length)
        {
            int n = (int)Math.Min(2048, a.Length - a.Position); a.ReadExactly(x.AsSpan(0,n)); b.ReadExactly(y.AsSpan(0,n));
            if (!x.AsSpan(0,n).SequenceEqual(y.AsSpan(0,n)))
            {
                int diff = 0; for (int i=0;i<n;i++) if(x[i]!=y[i]) diff++;
                writer.WriteLine($"{page}\t{page*2048}\t{diff}"); changedPages++; changedBytes += diff;
            }
            page++;
        }
        Console.WriteLine($"{Path.GetFileName(left)} vs {Path.GetFileName(right)}: {changedPages} pages, {changedBytes} bytes differ");
    }
    public static void DiffDecoded(string left, string right, string idHex, string output)
    {
        uint id = Convert.ToUInt32(idHex, 16);
        byte[] Load(string path)
        {
            var (file, entries) = Tool.OpenBig(path); using (file)
            {
                Entry e = entries.Single(e => e.Id == id);
                if (!Tool.TryDecodePop(Tool.Read(file, e.Payload, e.Length), out byte[] data, out _, out string status)) throw new InvalidDataException($"{path}: {status}");
                return data;
            }
        }
        byte[] a = Load(left), b = Load(right);
        if (a.Length != b.Length) throw new InvalidDataException($"Decoded lengths differ: {a.Length} vs {b.Length}.");
        using var writer = new StreamWriter(output, false, new UTF8Encoding(false));
        writer.WriteLine("page\tdecoded_offset\tchanged_bytes"); int pages=0, bytes=0;
        for(int p=0;p<a.Length;p+=2048)
        {
            int n=Math.Min(2048,a.Length-p),delta=0; for(int i=0;i<n;i++)if(a[p+i]!=b[p+i])delta++;
            if(delta>0){writer.WriteLine($"{p/2048}\t{p}\t{delta}");pages++;bytes+=delta;}
        }
        Console.WriteLine($"Decoded {idHex}: length={a.Length}; {pages} pages, {bytes} bytes differ");
    }
    public static void Scan(string game, string output)
    {
        game = Path.GetFullPath(game); output = Path.GetFullPath(output);
        if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any()) throw new IOException("Output directory must be empty.");
        Directory.CreateDirectory(output);
        var (file, entries) = Tool.OpenBig(Path.Combine(game, "prince.bf"));
        using (file)
        using (var writer = new StreamWriter(Path.Combine(output, "textures.tsv"), false, new UTF8Encoding(false)))
        {
            writer.WriteLine("archive_index\tarchive_id\tresource_offset\ttexture_key\ttype\tversion\twidth\theight\tpayload_offset\tpayload_length");
            int count = 0, validResources = 0;
            foreach (Entry e in entries)
            {
                if (e.Length > 32 * 1024 * 1024) continue;
                byte[] stored = Tool.Read(file, e.Payload, e.Length);
                if (!Tool.TryDecodePop(stored, out byte[] data, out _, out _)) continue;
                int pos = 0, found = 0;
                while (pos + 12 <= data.Length)
                {
                    uint size = U32(data, pos), key = U32(data, pos + 8);
                    if (size > data.Length - pos - 12) break;
                    int at = pos + 12, end = at + (int)size;
                    if (size >= 56 && U32(data, at + 4) == 0xFFFFFFFF && U32(data, at + 24) == 0xCAD01234 && U32(data, at + 32) == 0xC0DEC0DE)
                    {
                        int width = I16(data, at + 12), height = I16(data, at + 14), type = (int)U32(data, at + 40), version = (int)U32(data, at + 36);
                        uint actualW = U32(data, at + 44), actualH = U32(data, at + 48);
                        if (actualW is >= 1 and <= 8192 && actualH is >= 1 and <= 8192) { width = (int)actualW; height = (int)actualH; }
                        int payload = at + 56 + (type == 1 || type == 5 && version >= 3 ? 4 : type == 11 && version >= 4 ? 8 : 0);
                        if (type == 0 && version == 0x20000) payload -= 2;
                        if (width is >= 1 and <= 8192 && height is >= 1 and <= 8192 && payload < end)
                        {
                            writer.WriteLine(string.Join('\t', e.Index, e.Id.ToString("X8"), pos, key.ToString("X8"), type, version, width, height, payload, end - payload));
                            count++; found++;
                        }
                    }
                    pos = end;
                }
                if (found > 0) validResources++;
            }
            Console.WriteLine($"Textures: {count} records across {validResources} BIG resources");
        }
    }
    public static void ExportType11(string game, string table, string output)
    {
        game = Path.GetFullPath(game); output = Path.GetFullPath(output);
        if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any()) throw new IOException("Output directory must be empty.");
        Directory.CreateDirectory(output);
        var (file, entries) = Tool.OpenBig(Path.Combine(game, "prince.bf"));
        using (file)
        {
            int count = 0;
            foreach (string line in File.ReadLines(table, Encoding.UTF8).Skip(1))
            {
                var row = line.Split('\t'); if (row.Length != 10 || row[4] != "11") continue;
                int index = int.Parse(row[0]), width = int.Parse(row[6]), height = int.Parse(row[7]), offset = int.Parse(row[8]), length = int.Parse(row[9]);
                if (index < 0 || index >= entries.Count || entries[index].Id.ToString("X8") != row[1]) throw new InvalidDataException("Texture table/source mismatch.");
                byte[] stored = Tool.Read(file, entries[index].Payload, entries[index].Length);
                if (!Tool.TryDecodePop(stored, out byte[] decoded, out _, out _)) throw new InvalidDataException("Texture resource cannot be decoded.");
                if (length != width * height / 2 || offset < 0 || offset + length > decoded.Length) throw new InvalidDataException("Unexpected type-11 atlas bounds.");
                byte[] packed = decoded.AsSpan(offset, length).ToArray();
                string stem = $"{row[3]}_{row[1]}";
                File.WriteAllBytes(Path.Combine(output, stem + ".raw4"), packed);
                byte[] pixels = new byte[width * height];
                for (int p = 0; p < pixels.Length; p++) pixels[p] = (byte)(((p % 2 == 0 ? packed[p / 2] & 15 : packed[p / 2] >> 4) * 17));
                WritePng(Path.Combine(output, stem + ".png"), width, height, pixels);
                count++;
            }
            Console.WriteLine($"Exported {count} type-11 grayscale images");
        }
    }
    public static void ExportKey(string game, string table, string key, string output, string? archiveId = null)
    {
        string? line = File.ReadLines(table, Encoding.UTF8).Skip(1).FirstOrDefault(s => { var r=s.Split('\t'); return r.Length==10 && r[3].Equals(key, StringComparison.OrdinalIgnoreCase) && (archiveId is null || r[1].Equals(archiveId, StringComparison.OrdinalIgnoreCase)); });
        if (line is null) throw new InvalidDataException($"Texture key {key} not found.");
        string[] row = line.Split('\t'); int index = int.Parse(row[0]), type = int.Parse(row[4]), width = int.Parse(row[6]), height = int.Parse(row[7]), offset = int.Parse(row[8]), length = int.Parse(row[9]);
        string source = Directory.Exists(game) ? Path.Combine(Path.GetFullPath(game), "prince.bf") : Path.GetFullPath(game);
        var (file, entries) = Tool.OpenBig(source);
        using (file)
        {
            Entry e = entries[index]; byte[] stored = Tool.Read(file, e.Payload, e.Length);
            if (!Tool.TryDecodePop(stored, out byte[] data, out _, out _)) throw new InvalidDataException("Texture resource cannot be decoded.");
            if (offset < 0 || offset + length > data.Length) throw new InvalidDataException("Texture payload out of bounds.");
            byte[] pixels = new byte[width * height * 4];
            if (type == 0)
            {
                if (length < pixels.Length) throw new InvalidDataException("Type-0 texture is smaller than its BGRA surface.");
                for (int p = 0; p < width * height; p++)
                {
                    pixels[4 * p] = data[offset + 4 * p + 2]; pixels[4 * p + 1] = data[offset + 4 * p + 1];
                    pixels[4 * p + 2] = data[offset + 4 * p]; pixels[4 * p + 3] = data[offset + 4 * p + 3];
                }
            }
            else if (type == 1)
            {
                uint paletteKey = U32(data, offset - 4); int palette = -1;
                for (int pos = 0; pos + 12 <= data.Length;)
                {
                    int size = checked((int)U32(data, pos)); if (size < 0 || size > data.Length - pos - 12) break;
                    if (U32(data, pos + 8) == paletteKey) { palette = pos + 12 + 4; break; }
                    pos += 12 + size;
                }
                if (palette < 0 || palette + 1024 > data.Length || length < width * height) throw new InvalidDataException("Type-1 palette or index data is missing.");
                for (int p = 0; p < width * height; p++)
                {
                    int c = palette + data[offset + p] * 4;
                    pixels[4 * p] = data[c + 2]; pixels[4 * p + 1] = data[c + 1]; pixels[4 * p + 2] = data[c]; pixels[4 * p + 3] = data[c + 3];
                }
            }
            else throw new InvalidDataException($"Image-key export currently supports Jade types 0 and 1; got {type}.");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
            WritePng(output, width, height, pixels, 4);
            byte[] alphaImage = new byte[width * height], opaque = (byte[])pixels.Clone(), black = (byte[])pixels.Clone();
            for (int p = 0; p < width * height; p++)
            {
                byte a = pixels[4*p+3]; alphaImage[p] = a; opaque[4*p+3] = 255;
                for (int c = 0; c < 3; c++) black[4*p+c] = (byte)(pixels[4*p+c] * a / 255);
                black[4*p+3] = 255;
            }
            string baseName = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(output))!, Path.GetFileNameWithoutExtension(output));
            if (type == 0) File.WriteAllBytes(baseName + ".bgra", data.AsSpan(offset, width * height * 4).ToArray());
            WritePng(baseName + "_alpha.png", width, height, alphaImage);
            WritePng(baseName + "_opaque.png", width, height, opaque, 4);
            WritePng(baseName + "_over_black.png", width, height, black, 4);
            Console.WriteLine($"Exported {key} from {e.Id:X8}: {width}x{height}, type {type}");
        }
    }
    public static void ContactImages(string game, string table, string output, bool includeSmall = false)
    {
        game = Path.GetFullPath(game); output = Path.GetFullPath(output);
        if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any()) throw new IOException("Output directory must be empty.");
        Directory.CreateDirectory(output); Directory.CreateDirectory(Path.Combine(output, "images"));
        var rows = File.ReadLines(table, Encoding.UTF8).Skip(1).Select(s => s.Split('\t'))
            .Where(r => r.Length == 10 && (r[4] == "0" || r[4] == "1") && (includeSmall || int.Parse(r[6]) >= 128 && int.Parse(r[7]) >= 128))
            .GroupBy(r => r[3], StringComparer.OrdinalIgnoreCase).Select(g => g.First()).OrderBy(r => r[3]).ToList();
        var (file, entries) = Tool.OpenBig(Path.Combine(game, "prince.bf"));
        using (file)
        using (var manifest = new StreamWriter(Path.Combine(output, "gallery.tsv"), false, new UTF8Encoding(false)))
        {
            manifest.WriteLine("sheet\tcell\tkey\ttype\twidth\theight\tarchive_id\tstatus");
            const int columns = 8, rowsPerSheet = 8, cell = 144;
            byte[] sheet = NewSheet(columns * cell, rowsPerSheet * cell); int slot = 0, exported = 0;
            foreach (var row in rows)
            {
                int width = int.Parse(row[6]), height = int.Parse(row[7]), index = int.Parse(row[0]);
                try
                {
                    Entry e = entries[index]; byte[] stored = Tool.Read(file, e.Payload, e.Length);
                    if (!Tool.TryDecodePop(stored, out byte[] data, out _, out _)) throw new InvalidDataException("POP decode failed.");
                    byte[] pixels = DecodeRgba(data, int.Parse(row[4]), width, height, int.Parse(row[8]), int.Parse(row[9]));
                    string filename = row[3] + ".png";
                    WritePng(Path.Combine(output, "images", filename), width, height, pixels, 4);
                    DrawThumbnail(sheet, columns * cell, slot % (columns * rowsPerSheet), cell, pixels, width, height);
                    manifest.WriteLine(string.Join('\t', slot / 64, slot % 64, row[3], row[4], width, height, row[1], "exported"));
                    exported++;
                }
                catch (Exception ex) { manifest.WriteLine(string.Join('\t', slot / 64, slot % 64, row[3], row[4], width, height, row[1], ex.GetType().Name)); }
                slot++;
                if (slot % 64 == 0) { WritePng(Path.Combine(output, $"sheet_{slot / 64 - 1:D2}.png"), columns * cell, rowsPerSheet * cell, sheet, 4); sheet = NewSheet(columns * cell, rowsPerSheet * cell); }
            }
            if (slot % 64 != 0) WritePng(Path.Combine(output, $"sheet_{slot / 64:D2}.png"), columns * cell, rowsPerSheet * cell, sheet, 4);
            Console.WriteLine($"Exported {exported}/{rows.Count} unique large palette/raw textures to {output}");
        }
    }
    static byte[] DecodeRgba(byte[] data, int type, int width, int height, int offset, int length)
    {
        if (offset < 4 || offset + length > data.Length) throw new InvalidDataException("Texture bounds invalid.");
        byte[] pixels = new byte[width * height * 4];
        if (type == 0)
        {
            if (length < pixels.Length) throw new InvalidDataException("Raw surface truncated.");
            for (int p = 0; p < width * height; p++)
            { pixels[4*p] = data[offset+4*p+2]; pixels[4*p+1] = data[offset+4*p+1]; pixels[4*p+2] = data[offset+4*p]; pixels[4*p+3] = data[offset+4*p+3]; }
        }
        else if (type == 1)
        {
            uint paletteKey = U32(data, offset - 4); int palette = -1;
            for (int p = 0; p + 12 <= data.Length;)
            {
                int size = checked((int)U32(data, p)); if (size < 0 || size > data.Length - p - 12) break;
                if (U32(data, p + 8) == paletteKey) { palette = p + 16; break; }
                p += size + 12;
            }
            if (palette < 0 || palette + 1024 > data.Length || length < width * height) throw new InvalidDataException("Palette missing.");
            for (int p = 0; p < width * height; p++)
            {
                int c = palette + 4*data[offset+p]; pixels[4*p] = data[c+2]; pixels[4*p+1] = data[c+1]; pixels[4*p+2] = data[c]; pixels[4*p+3] = data[c+3];
            }
        }
        else if (type is 5 or 7) DecodeBlocks(data.AsSpan(offset, length), pixels, width, height, type == 7);
        else throw new InvalidDataException("Unsupported texture type.");
        return pixels;
    }
    static void DecodeBlocks(ReadOnlySpan<byte> input, byte[] output, int width, int height, bool bc3)
    {
        if (bc3 && input.Length == width * height * 4)
        {
            for (int p = 0; p < width * height; p++)
            { output[4*p] = input[4*p+2]; output[4*p+1] = input[4*p+1]; output[4*p+2] = input[4*p]; output[4*p+3] = input[4*p+3]; }
            return;
        }
        int blockBytes = bc3 ? 16 : 8, cols = (width + 3) / 4, rows = (height + 3) / 4;
        if (input.Length < cols * rows * blockBytes) throw new InvalidDataException("DXT base level truncated.");
        Span<byte> colors = stackalloc byte[16], alpha = stackalloc byte[8];
        for (int by = 0; by < rows; by++) for (int bx = 0; bx < cols; bx++)
        {
            ReadOnlySpan<byte> block = input.Slice((by * cols + bx) * blockBytes, blockBytes);
            int colorAt = bc3 ? 8 : 0;
            ushort c0 = BinaryPrimitives.ReadUInt16LittleEndian(block.Slice(colorAt, 2)), c1 = BinaryPrimitives.ReadUInt16LittleEndian(block.Slice(colorAt + 2, 2));
            Set565(colors, 0, c0); Set565(colors, 4, c1);
            for (int c = 0; c < 3; c++)
            {
                colors[8+c] = (byte)((2*colors[c]+colors[4+c]+1)/3);
                colors[12+c] = (byte)((colors[c]+2*colors[4+c]+1)/3);
            }
            colors[3] = colors[7] = colors[11] = colors[15] = 255;
            if (!bc3 && c0 <= c1)
            {
                for (int c = 0; c < 3; c++) colors[8+c] = (byte)((colors[c]+colors[4+c])/2);
                colors[12] = colors[13] = colors[14] = colors[15] = 0;
            }
            ulong alphaBits = 0;
            if (bc3)
            {
                alpha[0] = block[0]; alpha[1] = block[1];
                if (alpha[0] > alpha[1]) for (int k = 2; k < 8; k++) alpha[k] = (byte)(((8-k)*alpha[0]+(k-1)*alpha[1])/7);
                else
                {
                    for (int k = 2; k < 6; k++) alpha[k] = (byte)(((6-k)*alpha[0]+(k-1)*alpha[1])/5);
                    alpha[6] = 0; alpha[7] = 255;
                }
                for (int k = 0; k < 6; k++) alphaBits |= (ulong)block[2+k] << (8*k);
            }
            uint indices = BinaryPrimitives.ReadUInt32LittleEndian(block.Slice(colorAt+4,4));
            for (int y = 0; y < 4; y++) for (int x = 0; x < 4; x++)
            {
                int px = bx*4+x, py = by*4+y; if (px >= width || py >= height) continue;
                int q = y*4+x, ci = (int)((indices >> (2*q)) & 3), dst = 4*(py*width+px);
                for (int c = 0; c < 3; c++) output[dst+c] = colors[4*ci+c];
                output[dst+3] = bc3 ? alpha[(int)((alphaBits >> (3*q)) & 7)] : colors[4*ci+3];
            }
        }
    }
    static void Set565(Span<byte> colors, int at, ushort packed)
    {
        int r=(packed>>11)&31,g=(packed>>5)&63,b=packed&31;
        colors[at]=(byte)((r<<3)|(r>>2)); colors[at+1]=(byte)((g<<2)|(g>>4)); colors[at+2]=(byte)((b<<3)|(b>>2));
    }
    private sealed record Candidate(string[] Row, byte[] Pixels, double Score, double Alpha, double Gray, double Dark, double Bright);
    public static void ContactCompressed(string game, string table, string output)
    {
        game = Path.GetFullPath(game); output = Path.GetFullPath(output);
        if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any()) throw new IOException("Output directory must be empty.");
        Directory.CreateDirectory(output); Directory.CreateDirectory(Path.Combine(output, "images"));
        var rows = File.ReadLines(table, Encoding.UTF8).Skip(1).Select(s => s.Split('\t'))
            .Where(r => r.Length == 10 && (r[4] == "5" || r[4] == "7") && int.Parse(r[6]) >= 128 && int.Parse(r[7]) >= 128)
            .GroupBy(r => r[3], StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        var (file, entries) = Tool.OpenBig(Path.Combine(game, "prince.bf")); var top = new List<Candidate>();
        using (file)
        using (var scores = new StreamWriter(Path.Combine(output, "scores.tsv"), false, new UTF8Encoding(false)))
        {
            scores.WriteLine("key\ttype\twidth\theight\tarchive_id\talpha_coverage\tgray_fraction\tdark_fraction\tbright_fraction\tscore\tstatus");
            foreach (var row in rows)
            {
                try
                {
                    Entry e = entries[int.Parse(row[0])]; byte[] stored = Tool.Read(file, e.Payload, e.Length);
                    if (!Tool.TryDecodePop(stored, out byte[] data, out _, out _)) throw new InvalidDataException("POP decode failed.");
                    int w=int.Parse(row[6]),h=int.Parse(row[7]); byte[] pixels=DecodeRgba(data,int.Parse(row[4]),w,h,int.Parse(row[8]),int.Parse(row[9]));
                    int visible=0,gray=0,dark=0,bright=0;
                    for(int p=0;p<w*h;p++)
                    {
                        int r=pixels[4*p],g=pixels[4*p+1],b=pixels[4*p+2],a=pixels[4*p+3]; if(a<32)continue;
                        visible++; if(Math.Abs(r-g)<18&&Math.Abs(g-b)<18)gray++;
                        if(r+g+b<90)dark++; if(r+g+b>580)bright++;
                    }
                    double alpha=(double)visible/(w*h),gr=(double)gray/Math.Max(1,visible),dk=(double)dark/Math.Max(1,visible),br=(double)bright/Math.Max(1,visible);
                    double score=2*gr+(alpha<0.7?2*(1-alpha):0)+(dk>0.1&&br>0.02?1:0)+(w>=256&&h>=256?0.25:0);
                    scores.WriteLine(string.Join('\t', row[3],row[4],w,h,row[1],alpha.ToString("F4"),gr.ToString("F4"),dk.ToString("F4"),br.ToString("F4"),score.ToString("F4"),"decoded"));
                    top.Add(new Candidate(row,pixels,score,alpha,gr,dk,br));
                    if(top.Count>200) { top.Sort((a,b)=>b.Score.CompareTo(a.Score)); top.RemoveRange(160,top.Count-160); }
                }
                catch(Exception ex) { scores.WriteLine(string.Join('\t',row[3],row[4],row[6],row[7],row[1],"","","","","",ex.GetType().Name)); }
            }
        }
        top.Sort((a,b)=>b.Score.CompareTo(a.Score));
        using var gallery = new StreamWriter(Path.Combine(output,"gallery.tsv"),false,new UTF8Encoding(false));
        gallery.WriteLine("rank\tsheet\tcell\tkey\tarchive_id\tscore");
        const int columns=8,cell=144; byte[] sheet=NewSheet(columns*cell,8*cell);
        for(int i=0;i<top.Count;i++)
        {
            Candidate c=top[i]; int w=int.Parse(c.Row[6]),h=int.Parse(c.Row[7]);
            WritePng(Path.Combine(output,"images",c.Row[3]+".png"),w,h,c.Pixels,4);
            DrawThumbnail(sheet,columns*cell,i%64,cell,c.Pixels,w,h);
            gallery.WriteLine(string.Join('\t',i,i/64,i%64,c.Row[3],c.Row[1],c.Score.ToString("F4")));
            if(i%64==63) { WritePng(Path.Combine(output,$"sheet_{i/64:D2}.png"),columns*cell,8*cell,sheet,4); sheet=NewSheet(columns*cell,8*cell); }
        }
        if(top.Count%64!=0) WritePng(Path.Combine(output,$"sheet_{top.Count/64:D2}.png"),columns*cell,8*cell,sheet,4);
        Console.WriteLine($"Scored {rows.Count} unique large compressed textures; exported top {top.Count}");
    }
    static byte[] NewSheet(int width, int height)
    {
        byte[] sheet = new byte[width * height * 4];
        for (int p = 0; p < width * height; p++) { sheet[4*p] = 35; sheet[4*p+1] = 35; sheet[4*p+2] = 35; sheet[4*p+3] = 255; }
        return sheet;
    }
    static void DrawThumbnail(byte[] sheet, int sheetWidth, int slot, int cell, byte[] pixels, int width, int height)
    {
        int x0 = (slot % 8) * cell + 8, y0 = (slot / 8) * cell + 8;
        double scale = Math.Min(128.0 / width, 128.0 / height);
        int w = Math.Max(1, (int)(width * scale)), h = Math.Max(1, (int)(height * scale));
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
        {
            int src = 4 * ((int)(y / scale) * width + (int)(x / scale)); int dst = 4 * ((y0 + y) * sheetWidth + x0 + x);
            int a = pixels[src + 3]; for (int c = 0; c < 3; c++) sheet[dst + c] = (byte)((pixels[src + c] * a + sheet[dst + c] * (255 - a)) / 255);
        }
    }
    private static void WritePng(string path, int width, int height, byte[] pixels, int channels = 1)
    {
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        file.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        byte[] header = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(0, 4), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4, 4), (uint)height);
        header[8] = 8; header[9] = channels == 1 ? (byte)0 : (byte)6; // grayscale or RGBA, no interlace
        Chunk(file, "IHDR", header);
        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, true))
            for (int y = 0; y < height; y++) { z.WriteByte(0); z.Write(pixels.AsSpan(y * width * channels, width * channels)); }
        Chunk(file, "IDAT", compressed.ToArray()); Chunk(file, "IEND", []);
    }
    private static void Chunk(Stream stream, string type, byte[] data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(number, (uint)data.Length); stream.Write(number);
        byte[] tag = Encoding.ASCII.GetBytes(type); stream.Write(tag); stream.Write(data);
        uint crc = 0xFFFFFFFF;
        foreach (byte value in tag.Concat(data))
        {
            crc ^= value;
            for (int i = 0; i < 8; i++) crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xEDB88320u : 0u);
        }
        BinaryPrimitives.WriteUInt32BigEndian(number, ~crc); stream.Write(number);
    }
}
