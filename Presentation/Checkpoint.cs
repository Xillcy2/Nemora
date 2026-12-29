using System.Security.Cryptography;
using System.Text.Json;
using Nemora.Social;

namespace Nemora.Presentation;

public sealed partial class Encounters
{
    sealed record Visit(ulong Listener,long Number,long Time);
    sealed record Snapshot(byte[] Society,long Cooldown,Visit[] Visits,Key[] Delivered);
    // A pending host lease never crosses a save boundary. Keep the visit and cooldown.
    public byte[] Save()
    {
        var rows=visits.OrderBy(x=>x.Key).Select(x=>new Visit(x.Key,x.Value.Visit,x.Value.Time)).ToArray();
        var keys=delivered.OrderBy(k=>k.Listener).ThenBy(k=>k.Speaker).ThenBy(k=>k.Scene)
            .ThenBy(k=>k.Evidence.Subject).ThenBy(k=>k.Evidence.Sequence).ThenBy(k=>k.Evidence.Origin).ToArray();
        using var buffer=new MemoryStream();
        buffer.Position=36;
        JsonSerializer.Serialize(buffer,new Snapshot(World.Save(),Cooldown,rows,keys));
        var bytes=buffer.ToArray();
        "JRN1"u8.CopyTo(bytes);
        SHA256.HashData(bytes.AsSpan(36),bytes.AsSpan(4,32));
        return bytes;
    }

    public static Encounters Load(ReadOnlySpan<byte> data,int capacity,IConversationHost host)
    {
        if(data.Length is <38 or >200*1024*1024 || !data.StartsWith("JRN1"u8) ||
            !SHA256.HashData(data[36..]).AsSpan().SequenceEqual(data[4..36])) throw new InvalidDataException();
        Snapshot s;
        try { s=JsonSerializer.Deserialize<Snapshot>(data[36..]) ?? throw new InvalidDataException(); }
        catch(JsonException error) { throw new InvalidDataException("Invalid journal",error); }
        if(s.Cooldown<=0 || s.Society==null || s.Visits==null || s.Visits.Length>capacity ||
            s.Delivered==null || s.Delivered.Length>4096) throw new InvalidDataException();
        var b=new Encounters(Society.Load(s.Society,capacity),host,s.Cooldown);
        foreach(var v in s.Visits)
            if(v==null || v.Number<=0 || v.Time<0 || v.Time>b.World.Time || b.World.State(v.Listener).Sequence==0 ||
                !b.visits.TryAdd(v.Listener,(v.Number,v.Time))) throw new InvalidDataException();
        foreach(var k in s.Delivered)
            if(!Enum.IsDefined(k.Scene) || k.Speaker==k.Listener || !b.visits.ContainsKey(k.Listener) ||
                b.World.State(k.Speaker).Sequence==0 || k.Evidence.Origin==0 || k.Evidence.Sequence<=0 ||
                b.World.State(k.Evidence.Subject).Sequence<k.Evidence.Sequence || !b.delivered.Add(k))
                throw new InvalidDataException();
        if(!data.SequenceEqual(b.Save())) throw new InvalidDataException();
        return b;
    }
}
