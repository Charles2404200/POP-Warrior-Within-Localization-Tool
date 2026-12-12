using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class Program
{
    private const int Width = 1024;
    private const int Height = 256;
    private const int RowHeight = 40;
    private const int Baseline = 32;
    private const int EmSize = 27;
    private const int PrinceIconCode = 0xD0;
    private const int PrinceIconWidth = 50;
    private const int PrinceIconHeight = 74;
    private const string Vietnamese = "ÀÁÂÃÈÉÊÌÍÒÓÔÕÙÚÝàáâãèéêìíòóôõùúýĂăĐđĨĩŨũƠơƯưẠạẢảẤấẦầẨẩẪẫẬậẮắẰằẲẳẴẵẶặẸẹẺẻẼẽẾếỀềỂểỄễỆệỈỉỊịỌọỎỏỐốỒồỔổỖỗỘộỚớỜờỞởỠỡỢợỤụỦủỨứỪừỬửỮữỰựỲỳỴỵỶỷỸỹ";
    private const string RepurposedAscii = "*[]^`~";
    // The engine adds square brackets around controller labels at runtime.
    // Keep those glyphs available and move their Vietnamese letters to braces.
    private const string BracketReplacementCodes = "{}";
    // POP2.exe:0x0041A800 expands these bytes into controller-button labels.
    // They cannot carry Vietnamese letters, even when FONTDESC defines glyphs.
    private static readonly int[] ReservedControlCodes = [0xB3, 0xB5, 0xB6, 0xB9, 0xBA, 0xBB, 0xBC, 0xBD, 0xBE];
    // Rare display characters plus DEL take their place.
    private static readonly int[] RelocatedCodes = [0x7F, '#', '$', '@', '+', '_', '=', '<', '>'];
    private sealed record Glyph(int Code, int UnicodeScalar, ushort GlyphIndex, int X, int Y, int Width, int Height,
        int Advance, float MetricA, float MetricB, byte[] Tile);

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length is < 2 or > 3) { Console.Error.WriteLine("FontBuilder <ttf> <new-output-dir> [unicode|game-byte]"); return 2; }
        try { Build(args[0], args[1], args.Length == 3 ? args[2] : "unicode"); return 0; }
        catch (Exception ex) { Console.Error.WriteLine("ERROR: " + ex.Message); return 1; }
    }

    private static void Build(string fontPath, string output, string mode)
    {
        fontPath = Path.GetFullPath(fontPath); output = Path.GetFullPath(output);
        if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
            throw new IOException("Output directory must be empty.");
        var typeface = new GlyphTypeface(new Uri(fontPath));
        var codes = new SortedDictionary<int, int>();
        if (mode == "unicode")
        {
            foreach (int codePoint in typeface.CharacterToGlyphMap.Keys.Where(c => c >= 32 && c <= 0x10FFFF && !(c >= 0xD800 && c <= 0xDFFF)))
                codes.Add(codePoint, codePoint);
        }
        else if (mode == "game-byte")
        {
            foreach (int ascii in Enumerable.Range(32, 95).Where(c => !RepurposedAscii.Contains((char)c) && !BracketReplacementCodes.Contains((char)c) && !RelocatedCodes.Contains(c) && c != '|')) codes.Add(ascii, ascii);
            codes.Add('[', '[');
            codes.Add(']', ']');
            int[] vietnamese = Vietnamese.EnumerateRunes().Select(r => r.Value).Distinct().OrderBy(c => c).ToArray();
            int[] slots = Enumerable.Range(128, 128).Concat(RepurposedAscii.Select(c => (int)c)).OrderBy(c => c).ToArray();
            if (vietnamese.Length != 134 || slots.Length != vietnamese.Length) throw new InvalidDataException("Vietnamese byte mapping has an unexpected size.");
            for (int i = 0; i < slots.Length; i++)
            {
                int reserved = Array.IndexOf(ReservedControlCodes, slots[i]);
                int code = reserved < 0 ? slots[i] : RelocatedCodes[reserved];
                if (code == '[') code = '{';
                else if (code == ']') code = '}';
                else if (code == PrinceIconCode)
                {
                    if (vietnamese[i] != 0x1ECA) throw new InvalidDataException("Expected Ị at the original Prince icon code.");
                    code = '|';
                }
                codes.Add(code, vietnamese[i]);
            }
            codes.Add(PrinceIconCode, -1);
        }
        else throw new ArgumentException("Use unicode or game-byte mode.");
        if (codes.Count < (mode == "game-byte" ? 215 : 220)) throw new InvalidDataException("Font mapping has too few glyphs.");
        var glyphs = new List<Glyph>();
        byte[] atlas = new byte[Width * Height * 4];
        for (int p = 0; p < atlas.Length; p += 4) atlas[p] = atlas[p + 1] = atlas[p + 2] = 255;
        int x = 1, y = 1, rows = 1;
        foreach (var (code, codePoint) in codes)
        {
            if (codePoint < 0) continue;
            if (!typeface.CharacterToGlyphMap.TryGetValue(codePoint, out ushort glyphIndex))
                throw new InvalidDataException($"TTF lacks U+{codePoint:X4}.");
            Geometry outline = typeface.GetGlyphOutline(glyphIndex, EmSize, EmSize);
            Rect bounds = outline.Bounds;
            bool blank = bounds.IsEmpty || bounds.Width == 0 || bounds.Height == 0;
            int left = blank ? 0 : (int)Math.Floor(bounds.Left) - 1;
            int right = blank ? 2 : (int)Math.Ceiling(bounds.Right) + 1;
            int tileWidth = Math.Max(2, right - left);
            if (!blank && (Baseline + bounds.Top < 0 || Baseline + bounds.Bottom > RowHeight))
                throw new InvalidDataException($"U+{codePoint:X4} exceeds glyph row height: {bounds}.");
            if (x + tileWidth + 1 > Width) { x = 1; y += RowHeight + 2; rows++; }
            if (y + RowHeight > Height) throw new InvalidDataException($"Atlas {Width}x{Height} cannot fit all glyphs.");
            byte[] tile = blank ? new byte[tileWidth * RowHeight * 4] : Render(outline, tileWidth, left);
            for (int py = 0; py < RowHeight; py++)
            for (int px = 0; px < tileWidth; px++)
            {
                // Jade's font texture is stored bottom-up inside each glyph
                // rectangle. The original atlas has the same orientation.
                int source = ((RowHeight - 1 - py) * tileWidth + px) * 4;
                int target = ((y + py) * Width + x + px) * 4;
                atlas[target + 3] = tile[source + 3];
            }
            int advance = (int)Math.Round(typeface.AdvanceWidths[glyphIndex] * EmSize);
            // The original table's two floats behave like horizontal side
            // spacing in atlas-width units. Keep this interpretation explicit
            // and reversible; rendering in the game remains to be tested.
            int leading = blank ? 0 : 1;
            int trailing = advance - tileWidth - leading;
            glyphs.Add(new Glyph(code, codePoint, glyphIndex, x, y, tileWidth, RowHeight, advance,
                leading / (float)Width, trailing / (float)Width, tile));
            x += tileWidth + 2;
        }
        if (mode == "game-byte")
        {
            using Stream source = typeof(Program).Assembly.GetManifestResourceStream("FontBuilder.PrinceIcon.bgra")
                ?? throw new InvalidDataException("Original Prince icon is missing from FontBuilder.");
            byte[] tile = new byte[PrinceIconWidth * PrinceIconHeight * 4];
            source.ReadExactly(tile);
            int iconX = glyphs.Where(g => g.Y == y).Max(g => g.X + g.Width) + 2;
            if (iconX + PrinceIconWidth > Width || y + PrinceIconHeight > Height)
                throw new InvalidDataException("Atlas has no room for the original Prince icon.");
            for (int py = 0; py < PrinceIconHeight; py++)
                Array.Copy(tile, py * PrinceIconWidth * 4, atlas, ((y + py) * Width + iconX) * 4, PrinceIconWidth * 4);
            glyphs.Add(new Glyph(PrinceIconCode, -1, 0, iconX, y, PrinceIconWidth, PrinceIconHeight,
                PrinceIconWidth, 0, 0, tile));
        }
        glyphs.Sort((a, b) => a.Code.CompareTo(b.Code));
        Directory.CreateDirectory(output);
        File.WriteAllBytes(Path.Combine(output, "atlas.bgra"), atlas);
        SavePng(Path.Combine(output, "atlas.png"), atlas, Width, Height);
        byte[] preview = new byte[atlas.Length];
        for (int p = 0; p < atlas.Length; p += 4)
        {
            byte a = atlas[p + 3]; preview[p] = preview[p + 1] = preview[p + 2] = a; preview[p + 3] = 255;
        }
        SavePng(Path.Combine(output, "atlas_preview_black.png"), preview, Width, Height);
        using (var stream = File.Create(Path.Combine(output, "fontdesc.bin")))
        using (var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: false))
        {
            writer.Write("FONTDESC"u8); writer.Write((uint)1);
            foreach (Glyph g in glyphs)
            {
                writer.Write((uint)g.Code);
                writer.Write(g.X / (float)Width); writer.Write(g.Y / (float)Height);
                writer.Write((g.X + g.Width) / (float)Width); writer.Write((g.Y + g.Height) / (float)Height);
            }
            writer.Write(uint.MaxValue);
            foreach (Glyph g in glyphs)
            {
                writer.Write((uint)g.Code); writer.Write(g.MetricA); writer.Write(g.MetricB);
            }
            writer.Write(uint.MaxValue);
        }
        using (var csv = new StreamWriter(Path.Combine(output, "fonts_metrics.csv"), false, new UTF8Encoding(true)))
        {
            csv.WriteLine("font_code_dec,font_code_hex,unicode_codepoint,character,glyph_index,x,y,width,height,advance,metric_a_raw,metric_b_raw,u0,v0,u1,v1");
            foreach (Glyph g in glyphs)
            {
                string ch = g.UnicodeScalar < 0 ? "[PRINCE ICON]" : char.ConvertFromUtf32(g.UnicodeScalar);
                string unicode = g.UnicodeScalar < 0 ? "" : $"U+{g.UnicodeScalar:X4}";
                csv.WriteLine(string.Join(',', g.Code, $"0x{g.Code:X2}", unicode, Csv(ch), g.GlyphIndex, g.X, g.Y, g.Width, g.Height,
                    g.Advance, F(g.MetricA), F(g.MetricB), F(g.X / (float)Width), F(g.Y / (float)Height),
                    F((g.X + g.Width) / (float)Width), F((g.Y + g.Height) / (float)Height)));
            }
        }
        if (mode == "game-byte")
        {
            using var mapping = new StreamWriter(Path.Combine(output, "encoding.tsv"), false, new UTF8Encoding(false));
            mapping.WriteLine("byte_dec\tunicode_hex\tcharacter");
            foreach (Glyph g in glyphs.Where(g => g.UnicodeScalar >= 0))
                mapping.WriteLine($"{g.Code}\tU+{g.UnicodeScalar:X4}\t{char.ConvertFromUtf32(g.UnicodeScalar)}");
        }
        File.WriteAllText(Path.Combine(output, "manifest.json"), JsonSerializer.Serialize(new
        {
            source_ttf = Path.GetFileName(fontPath), atlas_width = Width, atlas_height = Height,
            prince_icon_code = mode == "game-byte" ? PrinceIconCode : (int?)null,
            em_size = EmSize, row_height = RowHeight, baseline = Baseline, glyph_count = glyphs.Count,
            encoding = mode == "unicode" ? "Unicode codepoint in FONTDESC; text UTF-8 test" : "Unicode TSV mapped to one-byte game codes 32..255",
            metric_note = "metric_a/b use inferred side spacing; not runtime validated"
        }, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
        Console.WriteLine($"Built {glyphs.Count} glyphs ({mode}) in {rows} rows: {Width}x{Height}, em {EmSize}, output {output}");
    }

    private static byte[] Render(Geometry geometry, int width, int left)
    {
        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            dc.PushTransform(new TranslateTransform(-left, Baseline));
            dc.DrawGeometry(Brushes.White, null, geometry);
            dc.Pop();
        }
        var bitmap = new RenderTargetBitmap(width, RowHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        byte[] pixels = new byte[width * RowHeight * 4];
        bitmap.CopyPixels(pixels, width * 4, 0);
        return pixels;
    }
    private static void SavePng(string path, byte[] pixels, int width, int height)
    {
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
        using var output = File.Create(path); encoder.Save(output);
    }
    private static string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static string Csv(string value) => '"' + value.Replace("\"", "\"\"") + '"';
}
