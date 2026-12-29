using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Nemora.Core;

namespace Nemora.Social;

public sealed partial class Society
{
    sealed record Trip(Route Route, long Due);
    sealed record Snapshot(int Limit, long Period, long Time, byte[] Histories,
        Relationship[] Edges, Testimony[] Claims, Trip[] Trips);

    // A checkpoint includes its own history branch. Never attach claims to another save.
    public byte[] Save()
    {
        var edges = links.Values.SelectMany(x=>x.Values).OrderBy(x=>x.From.Kind).ThenBy(x=>x.From.Id)
            .ThenBy(x=>x.To.Kind).ThenBy(x=>x.To.Id).ToArray();
        var claims = journals.Values.SelectMany(x=>x.Values).Where(x=>Evidence(x.Source)!=null)
            .OrderBy(x=>x.Path.Length).ThenBy(x=>x.Path[^1]).ThenBy(x=>x.Source.Subject)
            .ThenBy(x=>x.Source.Sequence).ThenBy(x=>x.Source.Origin).ToArray();
        var trips = pending.Where(x=>Evidence(x.Key.Source)!=null && !Knows(x.Key.Recipient,x.Key.Source)
                && State(x.Key.Speaker).Presence != Presence.Dead && State(x.Key.Recipient).Presence != Presence.Dead)
            .Select(x=>new Trip(x.Key,x.Value)).OrderBy(x=>x.Due).ThenBy(x=>x.Route.Speaker)
            .ThenBy(x=>x.Route.Recipient).ThenBy(x=>x.Route.Source.Subject)
            .ThenBy(x=>x.Route.Source.Sequence).ThenBy(x=>x.Route.Source.Origin).ToArray();
        using var buffer = new MemoryStream();
        buffer.Position=36;
        using (var encoder=new BoundedWriter(buffer))
            JsonSerializer.Serialize(encoder,new Snapshot(Limit,Period,Time,histories.Save(),edges,claims,trips));
        if (buffer.Length > MaxBytes+36) throw new InvalidDataException();
        var data=buffer.ToArray();
        "SOC1"u8.CopyTo(data);
        SHA256.HashData(data.AsSpan(36),data.AsSpan(4,32));
        return data;
    }

    sealed class BoundedWriter(Stream stream) : Stream
    {
        readonly BrotliStream encoder=new(stream,CompressionLevel.Fastest,leaveOpen:true);
        int remaining=MaxBytes;
        public override bool CanRead=>false;
        public override bool CanWrite=>true;
        public override bool CanSeek=>false;
        public override long Length=>MaxBytes-remaining;
        public override long Position { get=>Length; set=>throw new NotSupportedException(); }
        public override int Read(byte[] b,int start,int size)=>throw new NotSupportedException();
        public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();
        public override void SetLength(long value)=>throw new NotSupportedException();
        public override void Flush()=>encoder.Flush();
        protected override void Dispose(bool disposing)
        {
            if (disposing) encoder.Dispose();
            base.Dispose(disposing);
        }
        public override void Write(byte[] buffer,int offset,int count) => Write(buffer.AsSpan(offset,count));
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (buffer.Length > remaining) throw new InvalidDataException();
            remaining-=buffer.Length;
            encoder.Write(buffer);
        }
    }

    static Snapshot Decode(ReadOnlySpan<byte> compressed)
    {
        using var decoder=new BrotliDecoder();
        using var output=new MemoryStream();
        var chunk=new byte[65536];
        while (true)
        {
            var status=decoder.Decompress(compressed,chunk,out int used,out int written);
            if (output.Length+written > MaxBytes) throw new InvalidDataException();
            output.Write(chunk,0,written);
            compressed=compressed[used..];
            if (status==System.Buffers.OperationStatus.Done && compressed.IsEmpty) break;
            if (status!=System.Buffers.OperationStatus.DestinationTooSmall || written==0)
                throw new InvalidDataException();
        }
        return JsonSerializer.Deserialize<Snapshot>(output.GetBuffer().AsSpan(0,(int)output.Length))
            ?? throw new InvalidDataException();
    }

    const int MaxBytes = 128 * 1024 * 1024;
    Society(Snapshot s)
    {
        Limit=s.Limit;
        Period=s.Period;
        Time=s.Time;
        histories=CharacterHistories.Load(Limit,s.Histories);
        if (histories.HasFutureObservations(Time)) throw new InvalidDataException();
    }

    public static Society Load(ReadOnlySpan<byte> bytes, int capacity)
    {
        if (bytes.Length is < 38 or > MaxBytes+36 || !bytes.StartsWith("SOC1"u8) ||
            !SHA256.HashData(bytes[36..]).AsSpan().SequenceEqual(bytes[4..36])) throw new InvalidDataException();
        Snapshot s;
        try { s=Decode(bytes[36..]); }
        catch (JsonException ex) { throw new InvalidDataException("Invalid social checkpoint",ex); }
        if (s.Limit <= 0 || s.Limit > capacity || s.Period <= 0 || s.Time < 0 || s.Histories == null ||
            s.Edges == null || s.Claims == null || s.Trips == null || s.Trips.Length > QueueLimit ||
            s.Edges.Length > (long)s.Limit*EdgeLimit || s.Claims.Length > (long)s.Limit*ClaimLimit)
            throw new InvalidDataException();
        var world = new Society(s);
        foreach (var e in s.Edges)
        {
            if (!e.From.Valid || !e.To.Valid || e.From == e.To || e.Changed < 0 || e.Changed > s.Time ||
                e.Revision <= 0 || e.Values != e.Values.Fade(0)) throw new InvalidDataException();
            if (!world.links.TryGetValue(e.From,out var group)) world.links.Add(e.From,group=new());
            if (world.links.Count > s.Limit || group.Count >= EdgeLimit || !group.TryAdd(e.To,e))
                throw new InvalidDataException();
        }
        foreach (var c in s.Claims)
        {
            if (c == null || c.Path is not { Length: > 0 and <= HopLimit+1 } || c.Path[0]!=c.Source.Origin ||
                c.Path.Contains(0UL) || c.Path.Length>1 && c.Path.Distinct().Count()!=c.Path.Length || !Enum.IsDefined(c.Account) ||
                c.Learned > s.Time || c.Confidence <= 0 || world.Evidence(c.Source) is not {} evidence ||
                c.Learned < evidence.Evidence.Time || world.State(c.Path[^1]).Sequence == 0)
                throw new InvalidDataException();
            if (!c.Hearsay)
            {
                if (c.Confidence != evidence.Confidence) throw new InvalidDataException();
            }
            else
            {
                if (!world.Knows(c.Path[^2],c.Source)) throw new InvalidDataException();
                var parent=world.journals[c.Path[^2]][c.Source];
                if (parent.Account != c.Account || parent.Learned >= c.Learned ||
                    parent.Confidence*9/10 < c.Confidence || !parent.Path.AsSpan().SequenceEqual(c.Path.AsSpan()[..^1]))
                    throw new InvalidDataException();
            }
            if (world.Store(c)!=Outcome.Accepted) throw new InvalidDataException();
        }
        foreach (var t in s.Trips)
        {
            if (t == null || t.Route.Recipient==0 || !world.Knows(t.Route.Speaker,t.Route.Source))
                throw new InvalidDataException();
            var source=world.journals[t.Route.Speaker][t.Route.Source];
            if (t.Due <= source.Learned || source.Path.Length > HopLimit || source.Path.Contains(t.Route.Recipient) ||
                !world.Track(t.Route,t.Due)) throw new InvalidDataException();
        }
        if (!bytes.SequenceEqual(world.Save())) throw new InvalidDataException();
        return world;
    }
}
