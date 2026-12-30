using System.IO.Compression;
using System.Security.Cryptography;

namespace Nemora;

public enum Kind : byte { Begins, LimbLost, LimbCrushed, LimbFitted, LimbHealed, Down, Caged, Side, Joined, LeftSquad, Died, Enslaved, Carried, Moved, Work }

// How something came about, or how a long state ended. Only what the game itself reported.
public enum How : byte { Unknown, Blow, Wound, Eaten, Rack, Surgery, BloodLoss, Starved, Executed, Released, Bought, Escaped, Bailed, Freed }

// One thing that happened. Since >= 0: nobody watched, it happened some time between Since and Time.
// Lasting things (Down, Caged, Enslaved) have an end: Until -1 is still going on, EndSince >= 0 an end nobody watched.
public sealed record Deed(Kind Kind, long Time)
{
    public long Since { get; init; } = -1;
    public long Until { get; init; } = -1;
    public long EndSince { get; init; } = -1;
    public bool Already { get; init; }          // it was so when they were first met
    public string What { get; init; } = "";     // a limb, a side, a trade, a town left behind
    public ulong By { get; init; }
    public string ByName { get; init; } = "";
    public bool ByNamed { get; init; }          // a name of their own, not "Dust Bandit"
    public string Place { get; init; } = "";
    public How How { get; init; }
    public How End { get; init; }
    public bool Lasting => Kind is Kind.Down or Kind.Caged or Kind.Enslaved;
    public bool Open => Lasting && Until < 0;
    public bool Seen => Since < 0 && !Already;
    // What a long life can do without first.
    internal int Weight => Kind switch { Kind.Down or Kind.Carried or Kind.Work => 0, Kind.Moved or Kind.LimbHealed => 1, Kind.Begins => 9, _ => 2 };
}

// What somebody saw happen to somebody else. Near: close enough to see who did it.
public sealed record Account(ulong About, string Name, Deed Deed, bool Near);
public enum Bond : byte { SawFall, Carried }
// Something two people went through together. Through: the one it was about.
public sealed record Tie(ulong With, string Name, Bond Bond, long Time, string Through, string Place);

public sealed class Person
{
    public const int Deeds = 60, Accounts = 8, Ties = 8, Newest = 12;
    public ulong Id;
    public string Name = "", Race = "", Side = "", SideId = "", Town = "", Job = "";
    public bool Named, Robot, Mine, Pinned, Gone, Dead;
    public byte Class, Slave, Voice;
    public long FirstAt = -1, MetAt = -1, SeenAt = -1;
    public int Meetings, Knockouts, Folded;
    public byte[] Limbs = [];
    public readonly List<Deed> Life = new();
    public readonly List<Account> Saw = new();
    public readonly List<Tie> Bonds = new();

    public long Last => Life.Count == 0 ? -1 : Math.Max(Life[^1].Time, Life[^1].Until);
    public bool Eventful => Life.Count > 1;
    public int Open(Kind kind) => Life.FindLastIndex(d => d.Kind == kind && d.Open);

    public void Add(Deed deed)
    {
        Life.Add(deed);
        if (deed.Kind == Kind.Down) Knockouts++;
        if (Life.Count <= Deeds) return;
        // The lightest thing goes, oldest first. Never how it began, what is still going on, or the newest dozen.
        int worst = -1;
        for (int i = 0; i < Life.Count - Newest; i++)
            if (Life[i].Kind != Kind.Begins && !Life[i].Open && (worst < 0 || Life[i].Weight < Life[worst].Weight)) worst = i;
        if (worst < 0) worst = 1;
        Life.RemoveAt(worst);
        Folded++;
    }
    public void Remember(Account a)
    {
        if (Saw.Any(x => x.About == a.About && x.Deed.Kind == a.Deed.Kind && x.Deed.Time == a.Deed.Time && x.Deed.What == a.Deed.What)) return;
        Saw.Add(a);
        if (Saw.Count > Accounts) Saw.RemoveAt(Math.Max(0, Saw.FindIndex(x => x.Deed.Kind != Kind.Died)));
    }
    public void Tie(Tie t)
    {
        Bonds.RemoveAll(x => x.With == t.With && x.Bond == t.Bond);
        Bonds.Add(t);
        if (Bonds.Count > Ties) Bonds.RemoveAt(0);
    }
}

// Everybody's life, and how it is written into a save: "NEM9", then the save before this one, then this one. Each half is checked on its own.
public sealed class Book
{
    public const int Capacity = 1000, Pins = 24, Text = 96, MaxFrame = 32 << 20;
    public readonly SortedDictionary<ulong, Person> People = new();
    public long Time;
    byte[] latest = [], whole = [];
    byte[]? sealed_;
    public bool Blocked => sealed_ != null;
    public bool Recovered { get; private set; }
    public bool Fresh { get; private set; }      // stories of NEMORA 1 were there and are not read

    public static string Cut(string? s) => string.IsNullOrEmpty(s) ? "" : s.Length <= Text ? s : s[..(char.IsHighSurrogate(s[Text - 1]) ? Text - 1 : Text)];

    public void Clear()
    {
        People.Clear();
        (Time, latest, whole, sealed_, Recovered, Fresh) = (0, [], [], null, false, false);
    }

    public void Read(byte[] raw)
    {
        Clear();
        if (raw.Length == 0) return;
        if (raw.AsSpan().StartsWith("NEM"u8) && raw.Length > 3 && raw[3] is (byte)'1' or (byte)'2' or (byte)'7' or (byte)'8') { Fresh = true; return; }
        try
        {
            if (raw.Length < 5 || !raw.AsSpan().StartsWith("NEM9"u8) || raw[4] != 1) throw new InvalidDataException("Unknown format.");
            int at = 5;
            var before = Frame(raw, ref at, out bool fineBefore);
            var now = Frame(raw, ref at, out bool fineNow);
            if (fineNow && at == raw.Length && Try(now)) { latest = now; whole = raw; return; }
            People.Clear();
            Time = 0;
            if (!fineBefore || before.Length == 0 || !Try(before)) throw new InvalidDataException("Damaged stories.");
            latest = before;
            Recovered = true;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or OverflowException)
        {
            // Never replace what cannot be read, including a newer version's.
            Clear();
            sealed_ = raw;
        }
    }

    public byte[] Write()
    {
        if (sealed_ != null) return sealed_;
        if (People.Count == 0) return [];
        var next = Pack();
        if (whole.Length > 0 && next.AsSpan().SequenceEqual(latest)) return whole;
        using var m = new MemoryStream();
        m.Write("NEM9"u8);
        m.WriteByte(1);
        Put(m, latest);
        Put(m, next);
        latest = next;
        return whole = m.ToArray();
    }

    static void Put(Stream m, byte[] frame)
    {
        m.Write(BitConverter.GetBytes(frame.Length));
        m.Write(SHA256.HashData(frame));
        m.Write(frame);
    }
    static byte[] Frame(byte[] raw, ref int at, out bool fine)
    {
        fine = false;
        if (raw.Length - at < 36) { at = raw.Length; return []; }
        int length = BitConverter.ToInt32(raw, at);
        if (length < 0 || length > raw.Length - at - 36) { at = raw.Length; return []; }
        var frame = raw[(at + 36)..(at + 36 + length)];
        fine = SHA256.HashData(frame).AsSpan().SequenceEqual(raw.AsSpan(at + 4, 32));
        at += 36 + length;
        return frame;
    }

    byte[] Pack()
    {
        // Written out first and packed in one go: packing thousands of tiny pieces takes ten times as long.
        using var m = new MemoryStream();
        using (var w = new BinaryWriter(m, System.Text.Encoding.UTF8, true))
        {
            w.Write(Time);
            w.Write(People.Count);
            foreach (var p in People.Values)
            {
                w.Write(p.Id);
                foreach (var s in new[] { p.Name, p.Race, p.Side, p.SideId, p.Town, p.Job }) w.Write(s);
                w.Write((byte)((p.Named ? 1 : 0) | (p.Robot ? 2 : 0) | (p.Mine ? 4 : 0) | (p.Pinned ? 8 : 0) | (p.Gone ? 16 : 0) | (p.Dead ? 32 : 0)));
                w.Write(p.Class); w.Write(p.Slave); w.Write(p.Voice);
                w.Write(p.FirstAt); w.Write(p.MetAt); w.Write(p.SeenAt);
                w.Write(p.Meetings); w.Write(p.Knockouts); w.Write(p.Folded);
                w.Write((byte)p.Limbs.Length); w.Write(p.Limbs);
                w.Write((byte)p.Life.Count);
                foreach (var d in p.Life) Put(w, d);
                w.Write((byte)p.Saw.Count);
                foreach (var a in p.Saw) { w.Write(a.About); w.Write(a.Name); w.Write(a.Near); Put(w, a.Deed); }
                w.Write((byte)p.Bonds.Count);
                foreach (var t in p.Bonds) { w.Write(t.With); w.Write(t.Name); w.Write((byte)t.Bond); w.Write(t.Time); w.Write(t.Through); w.Write(t.Place); }
            }
        }
        using var packed = new MemoryStream();
        using (var z = new BrotliStream(packed, CompressionLevel.Fastest, true)) z.Write(m.GetBuffer(), 0, (int)m.Length);
        return packed.ToArray();
    }
    static void Put(BinaryWriter w, Deed d)
    {
        w.Write((byte)d.Kind); w.Write(d.Time); w.Write(d.Since); w.Write(d.Until); w.Write(d.EndSince);
        w.Write((byte)((d.Already ? 1 : 0) | (d.ByNamed ? 2 : 0)));
        w.Write(d.What); w.Write(d.By); w.Write(d.ByName); w.Write(d.Place); w.Write((byte)d.How); w.Write((byte)d.End);
    }

    bool Try(byte[] frame)
    {
        try
        {
            using var z = new BufferedStream(new BrotliStream(new MemoryStream(frame), CompressionMode.Decompress), 1 << 16);
            using var r = new BinaryReader(z);
            string S() { string s = r.ReadString(); return s.Length <= Text ? s : throw new InvalidDataException("Long text."); }
            int N(int most) { int n = r.ReadByte(); return n <= most ? n : throw new InvalidDataException("Too many."); }
            Deed D()
            {
                var kind = (Kind)r.ReadByte();
                long time = r.ReadInt64(), since = r.ReadInt64(), until = r.ReadInt64(), ended = r.ReadInt64();
                byte flags = r.ReadByte();
                var d = new Deed(kind, time) { Since = since, Until = until, EndSince = ended, Already = (flags & 1) != 0, ByNamed = (flags & 2) != 0,
                    What = S(), By = r.ReadUInt64(), ByName = S(), Place = S(), How = (How)r.ReadByte(), End = (How)r.ReadByte() };
                return Enum.IsDefined(d.Kind) && Enum.IsDefined(d.How) && Enum.IsDefined(d.End) && flags < 4 ? d : throw new InvalidDataException("Unknown event.");
            }
            Time = r.ReadInt64();
            int count = r.ReadInt32();
            if (Time < 0 || count is < 0 or > Capacity) throw new InvalidDataException("Invalid table.");
            for (int i = 0; i < count; i++)
            {
                var p = new Person { Id = r.ReadUInt64(), Name = S(), Race = S(), Side = S(), SideId = S(), Town = S(), Job = S() };
                byte f = r.ReadByte();
                (p.Named, p.Robot, p.Mine, p.Pinned, p.Gone, p.Dead) = ((f & 1) != 0, (f & 2) != 0, (f & 4) != 0, (f & 8) != 0, (f & 16) != 0, (f & 32) != 0);
                (p.Class, p.Slave, p.Voice) = (r.ReadByte(), r.ReadByte(), r.ReadByte());
                (p.FirstAt, p.MetAt, p.SeenAt) = (r.ReadInt64(), r.ReadInt64(), r.ReadInt64());
                (p.Meetings, p.Knockouts, p.Folded) = (r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
                p.Limbs = r.ReadBytes(r.ReadByte());
                for (int n = N(Person.Deeds); n > 0; n--) p.Life.Add(D());
                for (int n = N(Person.Accounts); n > 0; n--) { ulong about = r.ReadUInt64(); string name = S(); bool near = r.ReadBoolean(); p.Saw.Add(new(about, name, D(), near)); }
                for (int n = N(Person.Ties); n > 0; n--) p.Bonds.Add(new(r.ReadUInt64(), S(), (Bond)r.ReadByte(), r.ReadInt64(), S(), S()));
                if (p.Id == 0 || p.Voice >= Lines.Voices || !People.TryAdd(p.Id, p)) throw new InvalidDataException("Invalid person.");
            }
            if (z.ReadByte() != -1) throw new InvalidDataException("Trailing data.");
            return true;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or OverflowException) { return false; }
    }
}
