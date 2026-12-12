using System.Buffers.Binary;
using System.Reflection.PortableExecutable;
using Iced.Intel;

if (args.Length is < 2 or > 3) { Console.Error.WriteLine("PeFontResearch <exe> <ascii-string> | <exe> --va <hex-address> | <exe> --patch-menu-byte-glyphs <output-exe>"); return 2; }
string path = args[0], needle = args[1];
byte[] image = File.ReadAllBytes(path);
using var reader = new PEReader(new MemoryStream(image));
var pe = reader.PEHeaders.PEHeader!;
ulong imageBase = pe.ImageBase;
if (needle == "--patch-menu-byte-glyphs" && args.Length == 3)
{
    int Offset(uint va)
    {
        uint rva = checked((uint)(va - imageBase));
        var section = reader.PEHeaders.SectionHeaders.Single(s => rva >= s.VirtualAddress && rva < s.VirtualAddress + s.SizeOfRawData);
        return checked((int)(section.PointerToRawData + rva - section.VirtualAddress));
    }
    // movzx eax,word [eax] -> movzx eax,byte [eax]
    // movzx edi,word [eax] -> movzx edi,byte [eax]
    // MGM's signed-byte to wchar conversion produces 0xFF80..0xFFFF.
    // The font table is indexed by the original one-byte code 0x20..0xFF.
    foreach (var (va, register) in new (uint va, byte register)[]
    {
        (0x0082A247, 0xC0), // single-character width used by graphics options
        (0x0082A2C6, 0xC0),
        (0x0082A450, 0x38),
        (0x0082A9D2, 0x38)
    })
    {
        int at = Offset(va);
        if (image[at] != 0x0F || image[at + 1] is not (0xB6 or 0xB7) || image[at + 2] != register)
            throw new InvalidDataException($"Unexpected POP2.exe bytes at 0x{va:X8}; executable version may differ.");
        image[at + 1] = 0xB6;
        Console.WriteLine($"Patched VA 0x{va:X8}, file offset 0x{at:X8}");
    }
    File.WriteAllBytes(args[2], image);
    return 0;
}
if (needle == "--va" && args.Length == 3)
{
    uint va = Convert.ToUInt32(args[2].Replace("0x", "", StringComparison.OrdinalIgnoreCase), 16);
    uint rva = checked((uint)(va - imageBase));
    var section = reader.PEHeaders.SectionHeaders.Single(s => rva >= s.VirtualAddress && rva < s.VirtualAddress + s.SizeOfRawData);
    int offset = checked((int)(section.PointerToRawData + rva - section.VirtualAddress));
    int length = Math.Min(512, image.Length - offset);
    var dis = Decoder.Create(32, new ByteArrayCodeReader(image.AsSpan(offset, length).ToArray()));
    dis.IP = va;
    var format = new NasmFormatter();
    while (dis.IP < va + (uint)length)
    {
        var instruction = dis.Decode();
        var output = new StringOutput(); format.Format(instruction, output);
        Console.WriteLine($"{instruction.IP:X8} {output}");
    }
    return 0;
}
var hits = new List<int>();
byte[] token = System.Text.Encoding.ASCII.GetBytes(needle);
Span<byte> bytes = stackalloc byte[4];
for (int p = 0; p + token.Length <= image.Length; p++) if (image.AsSpan(p, token.Length).SequenceEqual(token)) hits.Add(p);
foreach (int offset in hits)
{
    var sec = reader.PEHeaders.SectionHeaders.Single(s => offset >= s.PointerToRawData && offset < s.PointerToRawData + s.SizeOfRawData);
    uint rva = (uint)(sec.VirtualAddress + offset - sec.PointerToRawData);
    uint va = checked((uint)(imageBase + rva));
    Console.WriteLine($"String {needle} file=0x{offset:X} RVA=0x{rva:X} VA=0x{va:X8}");
    BinaryPrimitives.WriteUInt32LittleEndian(bytes, va);
    foreach (var code in reader.PEHeaders.SectionHeaders.Where(s => s.Name == ".text"))
    {
        int begin = code.PointerToRawData, end = begin + code.SizeOfRawData;
        for (int p = begin; p + 4 <= end; p++)
        {
            if (!image.AsSpan(p, 4).SequenceEqual(bytes)) continue;
            uint codeRva = (uint)(code.VirtualAddress + p - begin);
            Console.WriteLine($"  XREF file=0x{p:X} VA=0x{imageBase + codeRva:X8}");
            int start = Math.Max(begin, p - 64), length = Math.Min(1120, end - start);
            var decoder = Decoder.Create(32, new ByteArrayCodeReader(image.AsSpan(start, length).ToArray()));
            decoder.IP = imageBase + (uint)(code.VirtualAddress + start - begin);
            ulong endIp = decoder.IP + (uint)length;
            var formatter = new NasmFormatter();
            while (decoder.IP < endIp)
            {
                var instruction = decoder.Decode();
                var output = new StringOutput(); formatter.Format(instruction, output);
                Console.WriteLine($"    {instruction.IP:X8} {output}");
            }
        }
    }
}
return 0;
