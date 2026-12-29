using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using Nemora.Presentation;
using Nemora.Autonomy;
using Nemora.Communities;

namespace Nemora.Scale;

public enum Mode { Active, Disabled, Damaged, PreviousAvailable, Foreign, UnknownVersion }

// One isolated synthetic branch. Components share a clock and checkpoint, never control signals.
public sealed record Modules(Encounters Journal,Planner Plans,Region Towns)
{
    public Ingress Buffer { get; init; }=new();
    internal void Validate()
    {
        long social=Journal.World.Time;
        // A backlog or suspension legitimately leaves the social branch behind. Nothing may run ahead.
        bool waiting=Buffer.Suspended || Buffer.Pending>0;
        if(Plans.Time!=Towns.Time || social>Plans.Time || social<Plans.Time && !waiting ||
            !Buffer.Suspended && Buffer.Oldest<social)
            throw new InvalidDataException("Simulation clocks differ");
    }
}

public sealed class Archive
{
    const int Header=132, MaxFrame=16*1024*1024-Header, MaxPayload=128*1024*1024;
    readonly Guid lineage;
    readonly byte[]? original;
    byte[] latest=[];
    public Mode Status {get;private set;}
    public long Generation {get;private set;}
    public Modules? Current {get;private set;}
    public bool BackupDamaged {get;private set;}
    public long? RecoveryTime {get;private set;}

    public Archive(Guid lineage,Modules state)
    {
        if(lineage==Guid.Empty) throw new ArgumentException(nameof(lineage));
        state.Validate();
        this.lineage=lineage;
        Current=state;
    }

    Archive(Guid id,byte[] raw,Mode status)
    {
        lineage=id;
        original=raw;
        Status=status;
    }

    static byte[] Pack(Modules state)
    {
        state.Validate();
        using var stream=new MemoryStream();
        using(var zip=new BrotliStream(stream,CompressionLevel.Fastest,true))
        using(var writer=new BinaryWriter(zip))
        {
            int size=0;
            void Part(byte[] part)
            {
                if(part.Length>MaxPayload-16-size) throw new InvalidDataException("Unpacked budget exceeded");
                size+=part.Length;
                writer.Write(part.Length);
                writer.Write(part);
            }
            Part(state.Journal.Save());
            Part(state.Plans.Save());
            Part(state.Towns.Save());
            Part(state.Buffer.Save());
        }
        if(stream.Length>MaxFrame) throw new InvalidDataException("Checkpoint exceeds two-generation budget");
        return stream.ToArray();
    }

    static Modules Unpack(byte[] frame,int capacity,IConversationHost host)
    {
        using var input=new MemoryStream(frame,false);
        using var zip=new BrotliStream(input,CompressionMode.Decompress);
        using var reader=new BinaryReader(zip);
        int remaining=MaxPayload-16;
        byte[] Part()
        {
            int length=reader.ReadInt32();
            if(length<36 || length>remaining) throw new InvalidDataException();
            remaining-=length;
            byte[] part=reader.ReadBytes(length);
            if(part.Length!=length) throw new InvalidDataException();
            return part;
        }
        var modules=new Modules(Encounters.Load(Part(),capacity,host),Planner.Load(Part(),capacity),Region.Load(Part(),capacity,100000)) {Buffer=Ingress.Load(Part())};
        if(zip.ReadByte()!=-1) throw new InvalidDataException();
        modules.Validate();
        return modules;
    }

    // The previous generation comes first so a torn tail need not destroy both copies.
    public byte[] Save()
    {
        if(Status!=Mode.Active) return original!.ToArray();
        byte[] next=Pack(Current!);
        long serial=checked(Generation+1);
        byte[] bytes=new byte[Header+latest.Length+next.Length];
        var head=bytes.AsSpan(0,Header);
        "NMR7"u8.CopyTo(head);
        lineage.TryWriteBytes(head[4..20]);
        BinaryPrimitives.WriteInt64LittleEndian(head[20..],serial);
        BinaryPrimitives.WriteInt32LittleEndian(head[28..],latest.Length);
        BinaryPrimitives.WriteInt32LittleEndian(head[32..],next.Length);
        SHA256.HashData(latest,head[36..68]);
        SHA256.HashData(next,head[68..100]);
        SHA256.HashData(head[..100],head[100..]);
        latest.CopyTo(bytes,Header);
        next.CopyTo(bytes,Header+latest.Length);
        BackupDamaged=false;
        latest=next;
        Generation=serial;
        return bytes;
    }

    static bool Invalid(Exception ex)=>ex is InvalidDataException or IOException or ArgumentException
        or FormatException or OverflowException or InvalidOperationException;

    public static Archive Open(ReadOnlySpan<byte> bytes,Guid id,int capacity,IConversationHost host,bool enabled=true)
    {
        if(id==Guid.Empty || capacity<=0) throw new ArgumentException();
        Archive Keep(Mode mode,byte[] raw)=>new(id,raw,mode);
        if(!enabled) return Keep(Mode.Disabled,bytes.ToArray());
        if(!bytes.StartsWith("NMR7"u8)) return Keep(Mode.UnknownVersion,bytes.ToArray());
        if(bytes.Length<Header || !SHA256.HashData(bytes[..100]).AsSpan().SequenceEqual(bytes[100..Header]))
            return Keep(Mode.Damaged,bytes.ToArray());
        if(new Guid(bytes[4..20])!=id) return Keep(Mode.Foreign,bytes.ToArray());
        long serial=BinaryPrimitives.ReadInt64LittleEndian(bytes[20..]);
        int prior=BinaryPrimitives.ReadInt32LittleEndian(bytes[28..]);
        int size=BinaryPrimitives.ReadInt32LittleEndian(bytes[32..]);
        if(serial<1 || prior is <0 or >MaxFrame || size is <=0 or >MaxFrame || (serial==1)!=(prior==0) ||
            bytes.Length<Header+prior || bytes.Length>Header+prior+size)
            return Keep(Mode.Damaged,bytes.ToArray());
        var backup=bytes.Slice(Header,prior);
        var active=bytes[(Header+prior)..];
        if(active.Length==size && SHA256.HashData(active).AsSpan().SequenceEqual(bytes[68..100]))
        {
            try
            {
                var saved=active.ToArray();
                return new Archive(id,Unpack(saved,capacity,host)) {Generation=serial,latest=saved,BackupDamaged=!SHA256.HashData(backup).AsSpan().SequenceEqual(bytes[36..68])};
            }
            catch(Exception ex) when(Invalid(ex)) { return Keep(Mode.Damaged,bytes.ToArray()); }
        }
        if(prior>0 && SHA256.HashData(backup).AsSpan().SequenceEqual(bytes[36..68]))
        {
            try
            {
                var state=Unpack(backup.ToArray(),capacity,host);
                return new Archive(id,bytes.ToArray(),Mode.PreviousAvailable)
                    {Generation=serial-1,RecoveryTime=state.Plans.Time};
            }
            catch(Exception ex) when(Invalid(ex)) { }
        }
        return Keep(Mode.Damaged,bytes.ToArray());
    }

    // Explicit extraction only. Never overwrite the opaque original or silently resume older decisions.
    public byte[] ExtractPrevious()
    {
        if(Status!=Mode.PreviousAvailable) throw new InvalidOperationException();
        int length=BinaryPrimitives.ReadInt32LittleEndian(original!.AsSpan(28));
        var result=new byte[Header+length];
        var head=result.AsSpan(0,Header);
        original.AsSpan(0,20).CopyTo(head);
        BinaryPrimitives.WriteInt64LittleEndian(head[20..],1);
        BinaryPrimitives.WriteInt32LittleEndian(head[32..],length);
        SHA256.HashData(ReadOnlySpan<byte>.Empty,head[36..68]);
        original.AsSpan(36,32).CopyTo(head[68..100]);
        SHA256.HashData(head[..100],head[100..]);
        original.AsSpan(Header,length).CopyTo(result.AsSpan(Header));
        return result;
    }
}
