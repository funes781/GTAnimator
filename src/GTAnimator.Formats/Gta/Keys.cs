using System.IO.Compression;
using System.Security.Cryptography;

namespace GTAnimator.Formats.Gta;

/// <summary>GTA V keys needed to read .rpf tables of contents. Derived from the user's game executable.</summary>
internal sealed class Keys
{
    private static readonly byte[] AesKeyHash = Convert.FromHexString("A0796128A775720AC204D9819F68C172E3952C6D");
    private static readonly int[] Straight = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15];
    private static readonly int[] Mixed = [0, 7, 10, 13, 1, 4, 11, 14, 2, 5, 8, 15, 3, 6, 9, 12];

    private readonly byte[] _aes;
    private readonly uint[][] _ngKeys = new uint[101][];
    private readonly uint[][][] _tables = new uint[17][][];
    private readonly byte[] _lut = new byte[256];

    private Keys(byte[] aes)
    {
        _aes = aes;

        using var stream = typeof(Keys).Assembly.GetManifestResourceStream("magic.dat")!;
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var data = buffer.ToArray();

        var random = new Random((int)Hash(aes));
        var masks = new byte[4][];
        for (var i = 0; i < 4; i++) random.NextBytes(masks[i] = new byte[data.Length]);
        for (var i = 0; i < data.Length; i++)
            data[i] = (byte)(data[i] - masks[0][i] - masks[1][i] - masks[2][i] - masks[3][i]);

        using var inflated = new MemoryStream(Rpf.Inflate(DecryptAes(data)));
        var reader = new BinaryReader(inflated);

        for (var i = 0; i < 101; i++)
        {
            _ngKeys[i] = new uint[68];
            for (var j = 0; j < 68; j++) _ngKeys[i][j] = reader.ReadUInt32();
        }
        for (var round = 0; round < 17; round++)
        {
            _tables[round] = new uint[16][];
            for (var j = 0; j < 16; j++)
            {
                _tables[round][j] = new uint[256];
                for (var k = 0; k < 256; k++) _tables[round][j][k] = reader.ReadUInt32();
            }
        }
        reader.BaseStream.ReadExactly(_lut);
    }

    public static Keys FromExecutable(string path)
    {
        var exe = File.ReadAllBytes(path);
        byte[]? found = null;
        Parallel.For(0, (exe.Length - 32) / 8 + 1, (i, loop) =>
        {
            Span<byte> hash = stackalloc byte[20];
            var window = exe.AsSpan(i * 8, 32);
            SHA1.HashData(window, hash);
            if (!hash.SequenceEqual(AesKeyHash)) return;
            found = window.ToArray();
            loop.Stop();
        });
        return new Keys(found ?? throw new InvalidDataException($"Encryption key not found in {path}."));
    }

    public byte[] DecryptAes(byte[] data)
    {
        using var aes = Aes.Create();
        aes.Key = _aes;
        var result = (byte[])data.Clone();
        var length = data.Length - data.Length % 16;
        if (length > 0) aes.DecryptEcb(data.AsSpan(0, length), result, PaddingMode.None);
        return result;
    }

    /// <summary>The "NG" cipher; the key depends on the file name and size.</summary>
    public byte[] DecryptNg(byte[] data, string name, uint length)
    {
        uint hash = 0;
        foreach (var c in name)
        {
            var temp = 1025 * (_lut[(byte)c] + hash);
            hash = (temp >> 6) ^ temp;
        }
        hash = 32769 * (((9 * hash) >> 11) ^ (9 * hash));
        var key = _ngKeys[(hash + length + 61) % 101];

        var result = (byte[])data.Clone();
        Span<uint> words = stackalloc uint[4];
        for (var block = 0; block + 16 <= result.Length; block += 16)
        {
            var bytes = result.AsSpan(block, 16);
            for (var round = 0; round < 17; round++)
            {
                var table = _tables[round];
                // Rounds 0, 1 and 16 take the bytes in order, the others interleaved.
                var order = round is 0 or 1 or 16 ? Straight : Mixed;
                for (var w = 0; w < 4; w++)
                {
                    var value = key[round * 4 + w];
                    for (var n = 0; n < 4; n++)
                    {
                        var source = order[w * 4 + n];
                        value ^= table[source][bytes[source]];
                    }
                    words[w] = value;
                }
                for (var w = 0; w < 4; w++) BitConverter.TryWriteBytes(bytes[(w * 4)..], words[w]);
            }
        }
        return result;
    }

    /// <summary>Jenkins hash used by RAGE.</summary>
    private static uint Hash(byte[] data)
    {
        uint h = 0;
        foreach (var b in data)
        {
            h += b;
            h += h << 10;
            h ^= h >> 6;
        }
        h += h << 3;
        h ^= h >> 11;
        h += h << 15;
        return h;
    }
}
