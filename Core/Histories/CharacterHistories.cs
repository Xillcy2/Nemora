using System.Buffers.Binary;
using System.IO.Compression;
namespace Nemora.Core;

public enum LifeEvent { Seen, Missing, Held, Released, Faction, Squad, Injury, Death, Knockout, Awoke, Rescued }
public enum Presence { Unknown, Seen, Missing, Dead }
public readonly record struct Fact(ulong Subject, long Sequence, long Tick, LifeEvent Kind,
    ulong Group = 0, Change? Injury = null, long Time = 0, ulong Witness = 0);
public readonly record struct Membership(ulong Id, long Since, long Tick);
public readonly record struct LifeState(long Sequence, long Tick, Presence Presence,
    bool? Held, Membership? Faction, Membership? Squad, long Losses, long Fittings, long Time = 0, bool? Unconscious = null);
public sealed record Biography(LifeState ThroughEviction, Fact[] Recent, LifeState Current, byte[] Medical);

// One book per save branch. Sequences start at one per lasting ID and survive tick resets.
public sealed partial class CharacterHistories
{
    sealed class Entry
    {
        public History Medical = new();
        public readonly Queue<Fact> Recent = new(History.Capacity);
        public LifeState Prefix, Current;
    }

    readonly Dictionary<ulong, Entry> entries = new();
    public int Limit { get; }
    public CharacterHistories(int limit)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        Limit = limit;
    }

    public Biography? Read(ulong id) => entries.TryGetValue(id, out var e)
        ? new(e.Prefix, e.Recent.ToArray(), e.Current, Codec.Encode(e.Medical)) : null;

    public IEnumerable<ulong> Ids => entries.Keys;
    // Frees one place. A later sighting of the same person starts a new record.
    public bool Drop(ulong id) => entries.Remove(id);

    // Group zero means an observed departure. Unknown membership has no interval.
    static LifeState Apply(LifeState state, Fact f)
    {
        state = state with { Sequence = f.Sequence, Tick = f.Tick, Time = f.Time };
        Membership? group = new Membership(f.Group, f.Sequence, f.Tick);
        switch (f.Kind)
        {
            case LifeEvent.Rescued: return state;
            case LifeEvent.Knockout: return state with { Unconscious = true };
            case LifeEvent.Awoke: return state with { Unconscious = false };
            case LifeEvent.Seen: return state with { Presence = Presence.Seen };
            case LifeEvent.Missing: return state with { Presence = Presence.Missing };
            case LifeEvent.Death: return state with { Presence = Presence.Dead, Unconscious = null, Held = null, Faction = null, Squad = null };
            case LifeEvent.Held: return state with { Held = true };
            case LifeEvent.Released: return state with { Held = false };
            case LifeEvent.Faction: return state with { Faction = state.Faction?.Id == f.Group ? state.Faction : group };
            case LifeEvent.Squad: return state with { Squad = state.Squad?.Id == f.Group ? state.Squad : group };
            case LifeEvent.Injury:
                var c = f.Injury!.Value;
                return state with {
                    Losses = state.Losses + (c.Before is Limb.Original or Limb.Crushed && c.After == Limb.Stump ? 1 : 0),
                    Fittings = state.Fittings + (c.After == Limb.Replaced ? 1 : 0)
                };
            default: throw new InvalidDataException();
        }
    }

    public Result Record(Fact f)=>Record(f,out _);

    public Result Record(Fact f,out Fact? evicted)
    {
        evicted=null;
        if (f.Time < 0 || f.Witness == f.Subject || f.Subject == 0 || f.Sequence <= 0 || f.Tick < 0 || !Enum.IsDefined(f.Kind)
            || (f.Kind == LifeEvent.Injury) != f.Injury.HasValue
            || (f.Injury is Change c && c.Tick != f.Tick)
            || (f.Group != 0 && f.Kind is not (LifeEvent.Faction or LifeEvent.Squad)))
            return Result.Invalid;

        bool fresh = !entries.TryGetValue(f.Subject, out var entry);
        if (entry == null)
        {
            if (entries.Count >= Limit) return Result.Unrelated;
            entry = new Entry();
            entry.Medical.Bind(f.Subject);
        }
        if (f.Sequence <= entry.Current.Sequence)
            return entry.Recent.Contains(f) ? Result.Duplicate : Result.Invalid;
        if (entry.Current.Presence == Presence.Dead) return Result.Unrelated;
        if (f.Time < entry.Current.Time || f.Sequence != entry.Current.Sequence + 1) return Result.Invalid;

        var result = f.Injury is Change injury ? entry.Medical.Record(f.Subject, injury) : Result.Accepted;
        if (result is not (Result.Accepted or Result.Gap)) return result;
        if (fresh) entries.Add(f.Subject, entry);
        if (entry.Recent.Count == History.Capacity)
        {
            var removed=entry.Recent.Dequeue();
            entry.Prefix=Apply(entry.Prefix,removed);
            evicted=removed;
        }
        entry.Recent.Enqueue(f);
        entry.Current = Apply(entry.Current, f);
        return result;
    }

    public IEnumerable<(Membership Group, long? Until)> Intervals(ulong id, LifeEvent kind)
    {
        if (kind is not (LifeEvent.Faction or LifeEvent.Squad)) throw new ArgumentException(nameof(kind));
        if (Read(id) is not {} bio) yield break;
        var active = kind == LifeEvent.Faction ? bio.ThroughEviction.Faction : bio.ThroughEviction.Squad;
        foreach (var f in bio.Recent)
        {
            if (f.Kind != kind && f.Kind != LifeEvent.Death) continue;
            if (f.Kind == kind && active?.Id == f.Group) continue;
            if (active is { Id: > 0 } old) yield return (old, f.Sequence);
            active = f.Kind == LifeEvent.Death ? null : new Membership(f.Group, f.Sequence, f.Tick);
        }
        if (active is { Id: > 0 } current) yield return (current, null);
    }

    // BIO2 is embedded in the candidate NEM2 entry alongside the original medical archive.
    sealed record Row(ulong Id, LifeState Prefix, Fact[] Recent, byte[] Medical);
    ReadOnlySpan<byte> Payload()
    {
        var rows = entries.OrderBy(p => p.Key).Select(p => new Row(p.Key, p.Value.Prefix,
            p.Value.Recent.ToArray(), Codec.Encode(p.Value.Medical)));
        // Estimate the retained window, not the configured identity limit. Return a view of
        // the finished buffer to avoid another full payload allocation before compression.
        int capacity=(int)Math.Min(64L<<20,entries.Values.Sum(e=>384L+96L*e.Recent.Count));
        using var buffer = new MemoryStream(capacity);
        System.Text.Json.JsonSerializer.Serialize(buffer,rows);
        return buffer.GetBuffer().AsSpan(0,(int)buffer.Length);
    }

    public byte[] Save()
    {
        var payload = Payload();
        var buffer = new byte[4 + BrotliEncoder.GetMaxCompressedLength(payload.Length)];
        BinaryPrimitives.WriteInt32LittleEndian(buffer, payload.Length);
        if (!BrotliEncoder.TryCompress(payload, buffer.AsSpan(4), out int written, quality: 1, window: 20))
            throw new InvalidDataException();
        var body = buffer.AsSpan(0, 4 + written);
        return [.. "BIO2"u8, .. System.Security.Cryptography.SHA256.HashData(body), .. body];
    }

    public static CharacterHistories Load(int limit, ReadOnlySpan<byte> bytes)
    {
        var book = new CharacterHistories(limit);
        if (bytes.Length < 41 || bytes.Length > 38L + 100000L * limit || !bytes.StartsWith("BIO2"u8)
            || !bytes[4..36].SequenceEqual(System.Security.Cryptography.SHA256.HashData(bytes[36..])))
            throw new InvalidDataException();
        int size = BinaryPrimitives.ReadInt32LittleEndian(bytes[36..]);
        if (size < 2 || size > 2L + 100000L * limit || size > 256 * 1024 * 1024)
            throw new InvalidDataException();
        var payload = new byte[size];
        using var decoder = new BrotliDecoder();
        if (decoder.Decompress(bytes[40..],payload,out int used,out int written) != System.Buffers.OperationStatus.Done
            || used != bytes.Length - 40 || written != size) throw new InvalidDataException();
        Row[] rows;
        try { rows = System.Text.Json.JsonSerializer.Deserialize<Row[]>(payload) ?? throw new InvalidDataException(); }
        catch (System.Text.Json.JsonException ex) { throw new InvalidDataException("Invalid biography", ex); }
        if (rows.Length > limit) throw new InvalidDataException();
        foreach (var row in rows)
        {
            if (row == null || row.Id == 0 || row.Medical == null ||
                row.Recent is not { Length: > 0 and <= History.Capacity } ||
                row.Prefix.Sequence < 0 || row.Prefix.Sequence > long.MaxValue - row.Recent.Length ||
                (row.Prefix.Sequence == 0 ? row.Prefix != default : row.Recent.Length != History.Capacity)
                || row.Prefix.Time < 0 || row.Prefix.Tick < 0 || row.Prefix.Losses < 0 || row.Prefix.Fittings < 0
                || row.Prefix.Losses > row.Prefix.Sequence - row.Prefix.Fittings
                || !Enum.IsDefined(row.Prefix.Presence) || row.Prefix.Presence == Presence.Dead)
                throw new InvalidDataException();
            var entry = new Entry { Prefix = row.Prefix, Current = row.Prefix };
            if (!book.entries.TryAdd(row.Id, entry)) throw new InvalidDataException();
            entry.Medical.Bind(row.Id);
            foreach (var fact in row.Recent)
                if (fact.Subject != row.Id || book.Record(fact) is not (Result.Accepted or Result.Gap))
                    throw new InvalidDataException();
            var medical = Codec.Decode(row.Medical);
            if (medical.Subject != row.Id || medical.Detached || medical.Total > entry.Current.Sequence ||
                !medical.Events.TakeLast(entry.Medical.Events.Count).SequenceEqual(entry.Medical.Events))
                throw new InvalidDataException();
            entry.Medical = medical;
        }
        if (!payload.AsSpan().SequenceEqual(book.Payload())) throw new InvalidDataException();
        return book;
    }
}
