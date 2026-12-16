namespace GTAnimator.Formats.Gta;

/// <summary>Czytnik binarnego słownika animacji (.ycd).</summary>
internal static class YcdBinary
{
    public static List<ClipData> Read(Resource r)
    {
        var clips = new List<ClipData>();
        var animations = new Dictionary<int, AnimationData>();
        var buckets = r.Pointer(0x28);
        int capacity = r.U16(0x30);

        for (var i = 0; i < capacity; i++)
            for (var entry = r.Pointer(buckets + i * 8); entry != 0; entry = r.Pointer(entry + 0x10))
            {
                var clip = r.Pointer(entry + 8);
                if (clip == 0) continue;
                var parts = new List<ClipPart>();

                void Add(int pointer, float start, float end)
                {
                    if (pointer == 0) return;
                    if (!animations.TryGetValue(pointer, out var animation))
                        animations[pointer] = animation = ReadAnimation(r, pointer);
                    parts.Add(new ClipPart(animation, start, end));
                }

                switch (r.U32(clip + 0x10))
                {
                    case 1:
                        Add(r.Pointer(clip + 0x50), r.F32(clip + 0x58), r.F32(clip + 0x5C));
                        break;
                    case 2:
                        var list = r.Pointer(clip + 0x50);
                        for (int n = 0, count = r.U16(clip + 0x58); n < count; n++)
                        {
                            var item = list + n * 24;
                            Add(r.Pointer(item + 0x10), r.F32(item), r.F32(item + 4));
                        }
                        break;
                }
                if (parts.Count > 0) clips.Add(new ClipData(r.String(r.Pointer(clip + 0x18)), parts));
            }
        return clips;
    }

    private static AnimationData ReadAnimation(Resource r, int at)
    {
        var sequenceList = r.Pointer(at + 0x40);
        var sequences = new Channel[r.U16(at + 0x48)][][];
        var trackList = r.Pointer(at + 0x50);
        var tracks = new (ushort, byte)[r.U16(at + 0x58)];
        for (var i = 0; i < tracks.Length; i++)
            tracks[i] = (r.U16(trackList + i * 4), r.U8(trackList + i * 4 + 3));
        for (var i = 0; i < sequences.Length; i++)
            sequences[i] = ReadSequence(r, r.Pointer(sequenceList + i * 8), tracks.Length);

        return new AnimationData
        {
            Frames = r.U16(at + 0x14),
            FramesPerSequence = r.U16(at + 0x16),
            Duration = r.F32(at + 0x18),
            Tracks = tracks,
            Sequences = sequences,
        };
    }

    private static Channel[][] ReadSequence(Resource r, int at, int trackCount)
    {
        var data = r.Data.AsSpan(at + 0x20, (int)r.U32(at + 4)).ToArray();
        var frameOffset = (int)r.U32(at + 0x0C);
        int frames = r.U16(at + 0x16), frameLength = r.U16(at + 0x18), chunkSize = r.U8(at + 0x1E);

        var channelList = frameOffset + frameLength * frames;
        var channelData = channelList + 9 * 2;
        var position = 0;

        var found = new List<(int Track, int Index, Channel Channel)>();
        var perFrame = new List<(int Bits, Action<int, uint> Store)>();

        float Float()
        {
            var value = BitConverter.ToSingle(data, position);
            position += 4;
            return value;
        }

        int Int()
        {
            var value = BitConverter.ToInt32(data, position);
            position += 4;
            return value;
        }

        // Kanały są pogrupowane według typu; dane klatek idą w tej samej kolejności.
        for (var type = 0; type < 9; type++)
        {
            int count = BitConverter.ToUInt16(data, channelList + type * 2);
            for (var c = 0; c < count; c++)
            {
                int reference = BitConverter.ToUInt16(data, channelData);
                channelData += 2;
                int track = reference >> 2, index = reference & 3;
                Channel channel;
                switch (type)
                {
                    case 0: // stały kwaternion
                    {
                        float x = Float(), y = Float(), z = Float();
                        channel = Channel.Quaternion(x, y, z);
                        break;
                    }
                    case 1: // stały wektor
                    {
                        float x = Float(), y = Float(), z = Float();
                        channel = Channel.Constant(x, y, z);
                        break;
                    }
                    case 2: // stała liczba
                        channel = Channel.Constant(Float());
                        break;
                    case 3: // surowe liczby
                    {
                        var values = new float[frames];
                        channel = Channel.Track(values);
                        perFrame.Add((32, (f, bits) => values[f] = BitConverter.UInt32BitsToSingle(bits)));
                        break;
                    }
                    case 4: // skwantowane
                    {
                        var valueBits = Int();
                        float quantum = Float(), offset = Float();
                        var values = new float[frames];
                        channel = Channel.Track(values);
                        perFrame.Add((valueBits, (f, bits) => values[f] = bits * quantum + offset));
                        break;
                    }
                    case 5: // skwantowane przez tablicę
                    {
                        int frameBits = Int(), valueBits = Int(), ints = Int();
                        float quantum = Float(), offset = Float();
                        var values = new float[Math.Min(ints * 32 / valueBits, (1L << frameBits) - 1)];
                        for (int i = 0, bit = position * 8; i < values.Length; i++, bit += valueBits)
                            values[i] = Bits(data, bit, valueBits) * quantum + offset;
                        position += ints * 4;
                        var indices = new uint[frames];
                        channel = Channel.Track(values, indices);
                        perFrame.Add((frameBits, (f, bits) => indices[f] = bits));
                        break;
                    }
                    case 6: // przyrostowe
                    {
                        var start = position;
                        var ints = Int();
                        var counts = Int();
                        float quantum = Float(), offset = Float();
                        channel = Channel.Track(Linear(data, position * 8, counts, frames, chunkSize, quantum, offset));
                        position = start + ints * 4;
                        break;
                    }
                    default: // brakująca składowa kwaternionu; numer składowej siedzi w "index"
                        channel = new Channel([], index);
                        index = type == 7 ? 3 : 4;
                        break;
                }
                found.Add((track, index, channel));
            }
            if (count % 4 > 0) channelData += (4 - count % 4) * 2;
        }

        for (var f = 0; f < frames; f++)
        {
            var bit = (frameOffset + frameLength * f) * 8;
            foreach (var (bits, store) in perFrame)
            {
                store(f, Bits(data, bit, bits));
                bit += bits;
            }
        }

        var result = new Channel[trackCount][];
        for (var track = 0; track < trackCount; track++)
            result[track] = found.Where(x => x.Track == track).OrderBy(x => x.Index).Select(x => x.Channel).ToArray();
        return result;
    }

    private static uint Bits(byte[] data, int start, int length)
    {
        ulong value = 0;
        var first = start / 8;
        for (var i = 0; i < 5; i++)
            if (first + i < data.Length) value |= (ulong)data[first + i] << (8 * i);
        return (uint)((value >> (start % 8)) & ((1UL << length) - 1));
    }

    /// <summary>Kanał kodowany różnicami drugiego rzędu, w blokach po chunkSize klatek.</summary>
    private static float[] Linear(byte[] data, int bit, int counts, int frames, int chunkSize, float quantum, float offset)
    {
        int offsetBits = counts & 0xFF, valueBits = (counts >> 8) & 0xFF, deltaBits = (counts >> 16) & 0xFF;
        var chunks = (chunkSize + frames - 1) / chunkSize;
        var deltas = bit + chunks * (offsetBits + valueBits);
        var end = data.Length * 8;

        uint Read(int length)
        {
            var value = length > 0 ? Bits(data, bit, length) : 0;
            bit += length;
            return value;
        }

        var chunkOffsets = new int[chunks];
        var chunkValues = new int[chunks];
        for (var i = 0; i < chunks; i++) chunkOffsets[i] = (int)Read(offsetBits);
        for (var i = 0; i < chunks; i++) chunkValues[i] = (int)Read(valueBits);

        var result = new float[frames];
        for (var chunk = 0; chunk < chunks; chunk++)
        {
            bit = chunkOffsets[chunk] + deltas;
            int value = chunkValues[chunk], increment = 0;
            for (var j = 0; j < chunkSize; j++)
            {
                var frame = chunk * chunkSize + j;
                if (frame >= frames) break;
                result[frame] = value * quantum + offset;
                if (j + 1 >= chunkSize) break;

                var delta = (int)Read(deltaBits);
                var mark = bit;
                while (Read(1) == 0 && bit < end) { }
                delta |= (bit - mark - 1) << deltaBits;
                if (delta != 0 && Read(1) == 1) delta = -delta;
                increment += delta;
                value += increment;
            }
        }
        return result;
    }
}
