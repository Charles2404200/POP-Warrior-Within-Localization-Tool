using System.Globalization;
using System.Text;

// A reversible single-byte text encoding for the game's 0x20..0xFF font table.
// Translators work in Unicode TSV; only the imported game assets use these bytes.
internal sealed class GameByteEncoding : Encoding
{
    private readonly Dictionary<char, byte> toByte = new();
    private readonly Dictionary<byte, char> toChar = new();

    public GameByteEncoding(string mappingPath)
    {
        foreach (string line in File.ReadLines(mappingPath, Encoding.UTF8).Skip(1).Where(s => s.Length != 0))
        {
            string[] fields = line.Split('\t');
            if (fields.Length != 3 || !byte.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out byte code)
                || code < 32 || code is 0xB3 or 0xB5 or 0xB6 or >= 0xB9 and <= 0xBE
                || fields[1].Length < 3 || !fields[1].StartsWith("U+", StringComparison.Ordinal)
                || !int.TryParse(fields[1].AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int scalar)
                || scalar > char.MaxValue || scalar is >= 0xD800 and <= 0xDFFF || fields[2] != ((char)scalar).ToString()
                || !toByte.TryAdd((char)scalar, code) || !toChar.TryAdd(code, (char)scalar))
                throw new InvalidDataException("Invalid game-byte encoding row.");
        }
        if (toByte.Count is not (214 or 215) || !toByte.TryGetValue('A', out byte ascii) || ascii != (byte)'A' ||
            (toByte.Count == 214 && (toChar.ContainsKey(0xD0) || !toByte.TryGetValue('Ị', out byte iDot) || iDot != (byte)'|')))
            throw new InvalidDataException("Expected the Vietnamese game-byte mapping; code 0xD0 is reserved for the Prince icon in the current font.");
        // These are controller-button tokens in tutorial strings, not font glyphs.
        // Their Windows-1252 characters appear verbatim in the original TSV.
        foreach (var (character, code) in new (char character, byte code)[]
        {
            ('³', 0xB3), ('µ', 0xB5), ('¶', 0xB6), ('¹', 0xB9), ('º', 0xBA),
            ('»', 0xBB), ('¼', 0xBC), ('½', 0xBD), ('¾', 0xBE)
        })
        {
            if (!toByte.TryAdd(character, code) || !toChar.TryAdd(code, character))
                throw new InvalidDataException("Controller token collides with the font mapping.");
        }
    }

    private byte[] Encode(ReadOnlySpan<char> chars)
    {
        var result = new List<byte>(chars.Length);
        for (int i = 0; i < chars.Length; i++)
        {
            char c = chars[i];
            if (c == '{')
            {
                // POP2 consumes numeric button placeholders such as {185}
                // before drawing text. Braces have Vietnamese glyphs in the
                // atlas, but these control tokens must retain their ASCII bytes.
                int end = i + 1;
                while (end < chars.Length && end - i <= 3 && chars[end] is >= '0' and <= '9') end++;
                if (end == i + 1 || end >= chars.Length || chars[end] != '}' ||
                    !byte.TryParse(chars[(i + 1)..end], NumberStyles.None, CultureInfo.InvariantCulture, out _))
                    throw new EncoderFallbackException("Only numeric game tokens such as {185} may use braces.");
                for (int at = i; at <= end; at++) result.Add((byte)chars[at]);
                i = end;
            }
            else if (c == '…') { result.Add((byte)'.'); result.Add((byte)'.'); result.Add((byte)'.'); }
            else if (c == '|' && i + 1 < chars.Length && chars[i + 1] == '|')
            {
                // POPData uses || as a line break before the font is drawn.
                result.Add((byte)'|'); result.Add((byte)'|'); i++;
            }
            else if (toByte.TryGetValue(c, out byte code)) result.Add(code);
            else if (c < 32 || c == 127) result.Add((byte)c);
            else throw new EncoderFallbackException($"Character U+{(int)c:X4} is absent from the game-byte font mapping.");
        }
        return result.ToArray();
    }
    public override byte[] GetBytes(string s) => Encode(s.AsSpan());
    public override int GetByteCount(char[] chars, int index, int count) => Encode(chars.AsSpan(index, count)).Length;
    public override int GetBytes(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex)
    {
        byte[] encoded = Encode(chars.AsSpan(charIndex, charCount));
        encoded.CopyTo(bytes, byteIndex); return encoded.Length;
    }
    public override int GetCharCount(byte[] bytes, int index, int count) => count;
    public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex)
    {
        for (int i = 0; i < byteCount; i++)
        {
            byte b = bytes[byteIndex + i];
            chars[charIndex + i] = toChar.TryGetValue(b, out char c) ? c : (char)b;
        }
        return byteCount;
    }
    public override int GetMaxByteCount(int charCount) => checked(charCount * 3);
    public override int GetMaxCharCount(int byteCount) => byteCount;
}
