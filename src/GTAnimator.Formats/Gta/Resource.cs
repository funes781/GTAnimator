using System.Text;

namespace GTAnimator.Formats.Gta;

/// <summary>Dostęp do rozpakowanego zasobu RAGE. Wskaźniki mają postać 0x50000000 + przesunięcie.</summary>
internal readonly struct Resource(byte[] data, int systemSize)
{
    public byte[] Data { get; } = data;

    /// <summary>Plik .ycd zapisany luzem na dysku (nagłówek RSC7 + skompresowane dane).</summary>
    public static Resource FromLooseFile(byte[] file)
    {
        if (file.Length <= 16 || BitConverter.ToUInt32(file) != 0x37435352)
            throw new InvalidDataException("Not a RAGE resource file (missing RSC7 header).");
        return new Resource(Rpf.Inflate(file[16..]), PagesSize(BitConverter.ToUInt32(file, 8)));
    }

    public byte U8(int at) => Data[at];
    public ushort U16(int at) => BitConverter.ToUInt16(Data, at);
    public uint U32(int at) => BitConverter.ToUInt32(Data, at);
    public float F32(int at) => BitConverter.ToSingle(Data, at);

    /// <summary>Przesunięcie, na które wskazuje wskaźnik zapisany pod <paramref name="at"/>; 0 = brak.</summary>
    public int Pointer(int at)
    {
        var pointer = BitConverter.ToUInt64(Data, at);
        var offset = (int)(pointer & 0x0FFFFFFF);
        // Segment "graficzny" (0x6...) leży w rozpakowanych danych zaraz za systemowym.
        return (pointer & 0xF0000000) == 0x60000000 ? systemSize + offset : offset;
    }

    /// <summary>Rozmiar sekcji zasobu zakodowany we flagach nagłówka RSC7.</summary>
    public static int PagesSize(uint f)
    {
        var pages = ((f >> 27) & 1) + (((f >> 26) & 1) << 1) + (((f >> 25) & 1) << 2) + (((f >> 24) & 1) << 3) +
                    (((f >> 17) & 0x7F) << 4) + (((f >> 11) & 0x3F) << 5) + (((f >> 7) & 0xF) << 6) +
                    (((f >> 5) & 3) << 7) + (((f >> 4) & 1) << 8);
        return (int)((0x200u << (int)(f & 0xF)) * pages);
    }

    public string String(int at)
    {
        if (at == 0) return "";
        var end = Array.IndexOf(Data, (byte)0, at);
        return Encoding.ASCII.GetString(Data, at, end - at);
    }
}
