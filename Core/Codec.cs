using System.Security.Cryptography;
using System.Text;

namespace Nemora.Core;

// One bounded system entry. Reject the whole candidate on any schema or integrity error.
public static class Codec
{
    const int Magic = 0x314D454E; // NEM1
    static readonly UTF8Encoding Utf8 = new(false, true);

    public static byte[] Encode(History h)
    {
        using var buffer = new MemoryStream();
        using var w = new BinaryWriter(buffer, Utf8, true);
        w.Write(Magic);
        w.Write(h.Subject);
        w.Write(h.Total);
        w.Write(h.Incomplete);
        w.Write(h.Detached);
        w.Write(h.Events.Count);
        foreach (var e in h.Events)
        {
            w.Write(e.Tick);
            w.Write(e.Part);
            w.Write(e.Name);
            w.Write((byte)e.Before);
            w.Write((byte)e.After);
        }
        w.Flush();
        w.Write(SHA256.HashData(buffer.GetBuffer().AsSpan(0, (int)buffer.Length)));
        return buffer.ToArray();
    }

    public static History Decode(byte[] bytes)
    {
        if (bytes.Length is < 58 or > 16384 ||
            !SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32)).AsSpan().SequenceEqual(bytes.AsSpan(bytes.Length - 32)))
            throw new InvalidDataException();
        using var r = new BinaryReader(new MemoryStream(bytes, 0, bytes.Length - 32, false), Utf8);
        if (r.ReadInt32() != Magic) throw new InvalidDataException();
        var h = new History();
        var id = r.ReadUInt64();
        if (id != 0) h.Bind(id);
        long total = r.ReadInt64();
        var incomplete = r.ReadBoolean();
        bool detached = r.ReadBoolean();
        int count = r.ReadInt32();
        if (count is < 0 or > History.Capacity) throw new InvalidDataException();
        for (int i = 0; i < count; i++)
        {
            var e = new Change(r.ReadInt64(), r.ReadInt32(), r.ReadString(), (Limb)r.ReadByte(), (Limb)r.ReadByte());
            if (h.Record(id, e) is not (Result.Accepted or Result.Gap)) throw new InvalidDataException();
        }
        if (detached) h.Detach();
        h.RestoreCounters(total, incomplete);
        if (!Encode(h).AsSpan().SequenceEqual(bytes)) throw new InvalidDataException();
        return h;
    }
}
