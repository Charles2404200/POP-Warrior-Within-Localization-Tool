using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

// Reads ordinary noninterlaced 8-bit PNGs for atlas import. No image library needed.
internal static class PngCodec
{
    public static byte[] ReadBgra(string path, int expectedWidth, int expectedHeight)
    {
        byte[] png = File.ReadAllBytes(path);
        if (png.Length < 33 || !png.AsSpan(0, 8).SequenceEqual(new byte[] {137,80,78,71,13,10,26,10})) throw new InvalidDataException("Font image is not PNG.");
        int cursor = 8, width = 0, height = 0, channels = 0, color = -1;
        byte[]? palette = null, transparency = null;
        using var idat = new MemoryStream();
        while (cursor + 12 <= png.Length)
        {
            int size = checked((int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(cursor, 4)));
            if (size < 0 || cursor + 12L + size > png.Length) throw new InvalidDataException("PNG chunk is truncated.");
            string type = Encoding.ASCII.GetString(png, cursor + 4, 4);
            var payload = png.AsSpan(cursor + 8, size);
            uint expectedCrc = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(cursor + 8 + size, 4));
            if (Crc(png.AsSpan(cursor + 4, size + 4)) != expectedCrc) throw new InvalidDataException($"PNG {type} CRC mismatch.");
            if (type == "IHDR")
            {
                if (size != 13) throw new InvalidDataException("Invalid PNG IHDR.");
                width = checked((int)BinaryPrimitives.ReadUInt32BigEndian(payload[..4]));
                height = checked((int)BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(4, 4)));
                color = payload[9];
                channels = color switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => throw new InvalidDataException("Unsupported PNG color type.") };
                if (width != expectedWidth || height != expectedHeight || payload[8] != 8 || payload[10] != 0 || payload[11] != 0 || payload[12] != 0)
                    throw new InvalidDataException($"Font PNG must be noninterlaced 8-bit {expectedWidth}x{expectedHeight}.");
            }
            else if (type == "PLTE") palette = payload.ToArray();
            else if (type == "tRNS") transparency = payload.ToArray();
            else if (type == "IDAT") idat.Write(payload);
            else if (type == "IEND") break;
            cursor += size + 12;
        }
        if (channels == 0 || idat.Length == 0) throw new InvalidDataException("PNG image data is missing.");
        int stride = checked(width * channels); byte[] current = new byte[stride], prior = new byte[stride];
        byte[] bgra = new byte[checked(width * height * 4)];
        idat.Position = 0; using var z = new ZLibStream(idat, CompressionMode.Decompress);
        for (int y = 0; y < height; y++)
        {
            int filter = z.ReadByte(); if (filter < 0 || filter > 4) throw new InvalidDataException("Invalid PNG row filter.");
            z.ReadExactly(current);
            for (int i = 0; i < stride; i++)
            {
                int left = i >= channels ? current[i-channels] : 0, up = prior[i], upperLeft = i >= channels ? prior[i-channels] : 0;
                int predictor = filter switch { 0 => 0, 1 => left, 2 => up, 3 => (left+up)/2, _ => Paeth(left,up,upperLeft) };
                current[i] = unchecked((byte)(current[i] + predictor));
            }
            for (int x = 0; x < width; x++)
            {
                int src = x * channels, dst = 4 * (y * width + x);
                byte r,g,b,a;
                switch (color)
                {
                    case 0: r=g=b=current[src]; a=255; break;
                    case 2: r=current[src]; g=current[src+1]; b=current[src+2]; a=255; break;
                    case 3:
                        int index=current[src], c=3*index;
                        if (palette is null || c+2>=palette.Length) throw new InvalidDataException("PNG palette index is invalid.");
                        r=palette[c];g=palette[c+1];b=palette[c+2];a=transparency is not null && index<transparency.Length ? transparency[index] : (byte)255;break;
                    case 4: r=g=b=current[src];a=current[src+1];break;
                    default: r=current[src];g=current[src+1];b=current[src+2];a=current[src+3];break;
                }
                bgra[dst]=b;bgra[dst+1]=g;bgra[dst+2]=r;bgra[dst+3]=a;
            }
            (prior,current)=(current,prior);
        }
        if (z.ReadByte() != -1) throw new InvalidDataException("Extra PNG decompressed bytes.");
        return bgra;
    }
    static int Paeth(int left,int up,int upperLeft)
    {
        int p=left+up-upperLeft,a=Math.Abs(p-left),b=Math.Abs(p-up),c=Math.Abs(p-upperLeft);
        return a<=b&&a<=c?left:b<=c?up:upperLeft;
    }
    static uint Crc(ReadOnlySpan<byte> data)
    {
        uint crc=0xFFFFFFFF;
        foreach(byte value in data){crc^=value;for(int i=0;i<8;i++)crc=(crc>>1)^((crc&1)!=0?0xEDB88320u:0u);}
        return ~crc;
    }
}
