using System.Security.Cryptography;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Locks;
using Nemora.Core;
using Nemora.Presentation;
using Nemora.Scale;
using Nemora.Social;
using CoreResult = Nemora.Core.Result;

namespace Nemora;

public sealed class PopulationOptions : DialogueUnframed.DialogueSettings
{
    [Setting("Follow people's lives", Hint = "Records what happens to the people around you and to your own squad: up to 1,000 of them. Restart the game after changing this. Off keeps the stories already recorded.")]
    public bool Track { get; set; } = true;

    [Setting("Show the line in the character panel", Hint = "The Life story line under a character's stats. Click it to read the story.")]
    public bool ShowLine { get; set; } = true;

    [Setting("Show the row in the right-click menu", Hint = "The Life story row when you hold the right mouse button on someone.")]
    public bool ShowRow { get; set; } = true;

    [Setting("Story moments", Hint = "People near you say a line about what they went through, and the camera goes to them for it. Never during a fight. Escape or moving the camera ends one.")]
    public bool Moments { get; set; } = true;

    [Setting("How often", Options = ["Very often", "Often", "Sometimes", "Rarely"], VisibleWhen = "Moments", Hint = "The shortest time between two quiet moments: about 25 seconds, 1 minute, 2 and a half minutes or 7 minutes. After something happened it can be sooner.")]
    public string HowOften { get; set; } = "Often";

    [Setting("Life stories", Button = "Open", Hint = "Opens the window with the latest events.")]
    public Action Open { get; } = StoryWindow.OpenRecent;

    [Setting("Start over", Button = "Erase", Hint = "Only works when NEMORA says the stories in this save cannot be read. Starts empty stories in the running game. Your save files change only when you save.")]
    public Action StartOver { get; } = () => Population.Current?.RequestStartOver();
}

public sealed class PopulationEntry : IMod
{
    public void Initialize(ModContext context)
    {
        var options = new PopulationOptions();
        context.AddSettings(options);
        bool enabled = options.Track;
        // The first checkpoint would otherwise compile its serializers inside the player's save.
        if (enabled) new Thread(Population.Prepare) { IsBackground = true, Name = "Nemora prepare" }.Start();
        var people = context.Population;
        (string, string)? Faction(int f) => people.FactionRecord(f) is { } record ? (record.Id, record.Name) : null;
        // Passive mode registers no gameplay observer at all.
        context.AddSystem("chronicle", _ => enabled ? new Population(context.Log, Faction) : new PopulationRecord(context.Log), SystemAnchor.End);
        StoryWindow.Register(context, options);
        // The separate Dialogue Unframed wins when it is enabled, so there is never a second one.
        options.Unframed = !context.HasDependency("DialogueUnframed");
        if (options.Unframed) DialogueUnframed.Built.Start(context, options);
        else context.Log("Using the separate Dialogue Unframed.");
        Stage.Register(context, options);
    }
}

// Owns the saved entry. Used directly while tracking is off.
// NEM8 = checked table of people, clock and faction names, followed by one two-generation NMR7 archive.
// The two halves are checked separately, so a torn archive can fall back to its previous generation.
public class PopulationRecord(Action<string> log) : ITickSystem, IModSaveData, IWorldReady, IStateHashed
{
    public const int Capacity = 1000;
    protected sealed class Person
    {
        public bool Retired, Dead, Seen, Mine;
        public string Name = "";
        public long Last;
        public bool? Held, Unconscious;
        public long Sequence;
        public CharacterId Who = CharacterId.None;
        public MedicalState? Body;
        public (HealthPart Part, LimbState State)[] Limbs = [];
    }
    protected readonly SortedDictionary<ulong, Person> People = new();
    protected void Log(string text) => log(text);
    // Reading a story from the interface never waits for the simulation, and never sees half a change.
    protected readonly object Gate = new();
    protected readonly SortedDictionary<ulong, string> Factions = new();
    public const int FactionNames = 512, NameLength = 64;
    // Game seconds since day 0, so an event keeps its date across saves, loads and pauses in tracking.
    protected long Time;
    protected ulong Trail;
    protected byte[] Stored = [];
    protected Guid Lineage;
    byte[]? opaque;
    byte[] whole = [];
    public bool Blocked => opaque != null;
    public bool Recovered { get; protected set; }
    public int Identities => People.Count;
    public int Retired => People.Values.Count(p => p.Retired);

    protected virtual void Restore() { }
    // Null means no new checkpoint could be made.
    protected virtual byte[]? Capture() => Stored;

    protected void Clear()
    {
        opaque = null;
        whole = [];
        People.Clear();
        Factions.Clear();
        Time = 0;
        Trail = 0;
        Stored = [];
        Lineage = Guid.Empty;
        Recovered = false;
    }

    public void Read(Stream stream)
    {
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        var raw = copy.ToArray();
        lock (Gate)
        {
            Clear();
            // Private test versions were never released. Their saves simply start new stories.
            if (raw.AsSpan().StartsWith("NEM1"u8) || raw.AsSpan().StartsWith("NEM2"u8) || raw.AsSpan().StartsWith("NEM7"u8))
            {
                log("Stories from a test version are not read. Starting new ones.");
                raw = [];
            }
            whole = raw;
            if (raw.Length == 0) { Restore(); return; }
            try
            {
                if (raw.Length < 80 || !raw.AsSpan().StartsWith("NEM8"u8)) throw new InvalidDataException("Unknown format.");
                int size = BitConverter.ToInt32(raw, 4);
                if (size < 40 || size > raw.Length - 40 ||
                    !SHA256.HashData(raw.AsSpan(0, 8 + size)).AsSpan().SequenceEqual(raw.AsSpan(8 + size, 32)))
                    throw new InvalidDataException("Damaged table.");
                using var r = new BinaryReader(new MemoryStream(raw, 8, size));
                Lineage = new Guid(r.ReadBytes(16));
                Time = r.ReadInt64();
                Trail = r.ReadUInt64();
                int count = r.ReadInt32();
                if (Lineage == Guid.Empty || Time < 0 || count is < 0 or > Capacity) throw new InvalidDataException("Invalid table.");
                ulong last = 0;
                for (int i = 0; i < count; i++)
                {
                    ulong id = r.ReadUInt64();
                    byte state = r.ReadByte();
                    string name = r.ReadString();
                    if (id <= last || state > 3 || name.Length > NameLength) throw new InvalidDataException("Invalid person.");
                    People.Add(last = id, new Person { Retired = (state & 1) != 0, Mine = (state & 2) != 0, Name = name });
                }
                count = r.ReadInt32();
                if (count is < 0 or > FactionNames) throw new InvalidDataException("Invalid factions.");
                for (int i = 0; i < count; i++) Factions.Add(r.ReadUInt64(), r.ReadString());
                if (r.BaseStream.Position != size) throw new InvalidDataException("Invalid table.");
                Stored = raw[(40 + size)..];
                Restore();
            }
            catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or FormatException)
            {
                // Never replace what cannot be read, including a newer version's.
                Clear();
                whole = opaque = raw;
                log("The stories in this save cannot be read. They are kept unchanged and nothing new is recorded. " + e.Message);
            }
        }
    }

    // Retire before later identities can reuse a missing number, in passive mode too.
    public virtual void Ready(World world, bool fromSave)
    {
        if (Blocked || People.Count == 0) return;
        var kept = fromSave ? world.LastingIds.KeptIds() : [];
        lock (Gate) Close(kept);
    }

    void Close(HashSet<LastingId> kept)
    {
        int lost = 0;
        foreach (var (id, person) in People)
            if (!person.Retired && !kept.Contains(new LastingId(id))) { person.Retired = true; lost++; }
        if (lost > 0) log($"{lost} people are gone from the world. Their stories are closed.");
    }

    public void Write(Stream stream)
    {
        lock (Gate)
        {
            if (opaque != null) { stream.Write(opaque); return; }
            var archive = Capture();
            if (archive == null) { stream.Write(whole); return; }
            if (archive.Length == 0) return;
            using var body = new MemoryStream();
            using var w = new BinaryWriter(body);
            w.Write("NEM8"u8);
            w.Write(0);
            w.Write(Lineage.ToByteArray());
            w.Write(Time);
            w.Write(Trail);
            w.Write(People.Count);
            foreach (var (id, person) in People)
            {
                w.Write(id);
                w.Write((byte)((person.Retired ? 1 : 0) | (person.Mine ? 2 : 0)));
                w.Write(person.Name);
            }
            w.Write(Factions.Count);
            foreach (var (id, name) in Factions) { w.Write(id); w.Write(name); }
            var table = body.ToArray();
            BitConverter.TryWriteBytes(table.AsSpan(4), table.Length - 8);
            whole = [.. table, .. SHA256.HashData(table), .. archive];
            stream.Write(whole);
        }
    }

    public void Hash(ref StateHasher hash)
    {
        hash.Add(this is Population);
        hash.Add(Blocked);
        hash.Add(Time);
        hash.Add(Trail);
        hash.Add(People.Count);
    }
}

public sealed partial class Population(Action<string> log, Func<int, (string Id, string Name)?>? faction = null) : PopulationRecord(log),
    ILimbObserver, ICharacterDeathObserver, IKnockoutObserver, IHeldStateObserver, IFactionChangeObserver,
    ICharacterLoadedObserver, ICharacterRemovedObserver
{
    public const int AdmissionsPerStep = 16;
    // When every place is taken, free this many at once, at most once per game hour.
    public const int Released = 64;
    public const long SweepEvery = 3600;
    // Stands for the player's faction in a membership record. Real factions use a hash of their record id.
    public const ulong Yours = 1;
    // One strength point of a memory fades each game day.
    public const long MemoryPeriod = 86400;
    sealed class NoConversations : IConversationHost
    {
        public bool Open(Exchange line) => false;
        public void Reply(Exchange line) { }
        public void Close(Exchange line, Exit reason) { }
    }

    Archive? archive;
    Attention attention = new(Capacity);
    readonly Dictionary<CharacterId, ulong> live = new();
    readonly Queue<CharacterId> waiting = new();
    readonly List<ulong> arrivals = new();
    readonly Dictionary<(ulong Id, int Part), LimbState> caught = new();
    readonly ulong[] due = new ulong[Attention.Budget];
    bool told, settled;
    (long Steps, ulong Trail) savedAt = (-1, 0);
    long steps, nextSweep;
    volatile bool startOver;

    Modules State => archive!.Current!;
    Ingress Events => State.Buffer;
    bool Stopped => Blocked || archive == null || Events.Suspended;
    public bool Suspended => archive?.Current?.Buffer.Suspended == true;
    public int Present => live.Count;
    public int Pending => archive == null ? 0 : Events.Pending;
    public long Gaps => archive == null ? 0 : Events.Gaps;
    public long Refused { get; private set; }
    public long Evicted { get; private set; }
    public Attention Reviews => attention;
    public LifeState StateOf(ulong id) => State.Journal.World.State(id);
    public bool IsRetired(ulong id) => People.TryGetValue(id, out var p) && p.Retired;

    static Modules Empty() => new(new Encounters(new Society(Capacity, MemoryPeriod), new NoConversations()),
        new Autonomy.Planner(Capacity), new Communities.Region(Capacity));

    // Private synthetic data only. Shares nothing with any world.
    internal static void Prepare()
    {
        try
        {
            var id = new Guid(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11);
            var state = Empty();
            for (ulong n = 1; n <= 4; n++)
            {
                state.Buffer.Offer(new(n, 1, 0, LifeEvent.Seen));
                state.Buffer.Offer(new(n, 2, 0, LifeEvent.Injury, Injury: new(0, 0, "Arm", Limb.Original, Limb.Stump)));
            }
            state.Buffer.Drain(state.Journal.World, 0);
            state.Buffer.Offer(new(1, 3, 0, LifeEvent.Knockout));
            Archive.Open(new Archive(id, state).Save(), id, Capacity, new NoConversations());
        }
        catch (Exception) { }  // Only ever a missed optimisation.
    }

    protected override void Restore()
    {
        archive = null;
        attention = new(Capacity);
        live.Clear();
        waiting.Clear();
        arrivals.Clear();
        caught.Clear();
        told = settled = false;
        savedAt = (-1, 0);
        nextSweep = 0;
        Forget();
        if (Stored.Length == 0) return;
        var opened = Archive.Open(Stored, Lineage, Capacity, new NoConversations());
        if (opened.Status == Mode.PreviousAvailable)
        {
            Stored = opened.ExtractPrevious();
            opened = Archive.Open(Stored, Lineage, Capacity, new NoConversations());
            Recovered = true;
        }
        if (opened.Status != Mode.Active) throw new InvalidDataException(opened.Status.ToString());
        if (Recovered ? opened.Current!.Plans.Time > Time : opened.Current!.Plans.Time != Time) throw new InvalidDataException("Clock mismatch");
        var world = opened.Current.Journal.World;
        // Someone may have left the table since the older generation was made.
        if (Recovered)
        {
            foreach (var id in world.Ids.ToArray())
                if (!People.ContainsKey(id) && !opened.Current.Buffer.Queued.Any(f => f.Subject == id)) world.Drop(id);
            Log("The latest stories in this save were damaged. Continuing from the save before it.");
        }
        foreach (var (id, p) in People)
        {
            var s = world.State(id);
            p.Sequence = s.Sequence;
            p.Held = s.Held;
            p.Unconscious = s.Unconscious;
            p.Seen = s.Presence == Presence.Seen;
            p.Dead = s.Presence == Presence.Dead;
            p.Last = s.Time;
        }
        // Facts still queued are already part of each person's sequence.
        foreach (var f in opened.Current.Buffer.Queued)
        {
            if (!People.TryGetValue(f.Subject, out var p)) throw new InvalidDataException("Unknown subject");
            Mirror(p, f);
        }
        archive = opened;
    }

    static void Mirror(Person p, in Fact f)
    {
        p.Sequence = f.Sequence;
        p.Last = f.Time;
        switch (f.Kind)
        {
            case LifeEvent.Seen: p.Seen = true; break;
            case LifeEvent.Held: p.Held = true; break;
            case LifeEvent.Released: p.Held = false; break;
            case LifeEvent.Knockout: p.Unconscious = true; break;
            case LifeEvent.Awoke: p.Unconscious = false; break;
            case LifeEvent.Death: p.Dead = true; break;
        }
    }

    static long Clock(World world) => double.IsFinite(world.GameHours) ? (long)Math.Clamp(world.GameHours * 3600, 0, 1L << 50) : 0;

    public override void Ready(World world, bool fromSave)
    {
        base.Ready(world, fromSave);
        Current = this;
        if (Blocked || archive != null) return;
        Begin(world);
    }

    void Begin(World world)
    {
        Span<byte> seed = stackalloc byte[24];
        "NEMORA10"u8.CopyTo(seed);
        BitConverter.TryWriteBytes(seed[8..], (long)world.Settings.Seed);
        BitConverter.TryWriteBytes(seed[16..], world.GameHours);
        Lineage = new Guid(SHA256.HashData(seed).AsSpan(0, 16));
        archive = new Archive(Lineage, Empty());
    }

    public void RequestStartOver() => startOver = true;

    // Asked for by the player, and only for stories that cannot be read or continued.
    void StartOver(World world)
    {
        startOver = false;
        if (!Blocked && !Suspended) return;
        Clear();
        Restore();
        Begin(world);
        for (int slot = 0; slot < world.Characters.HighWater; slot++)
            if (Eligible(world.Characters.Cold(slot)) && world.Characters.IdOf(slot) is var who) waiting.Enqueue(who);
        Log("Started new stories.");
    }

    bool Add(World world, ulong id, Person p, long tick, LifeEvent kind, Change? injury = null, ulong group = 0)
    {
        var f = new Fact(id, p.Sequence + 1, tick, kind, group, injury, Time);
        switch (Events.Offer(f))
        {
            case Admission.Buffered:
                Mirror(p, f);
                Notice(world, id, p, f);
                Trail = (Trail ^ id ^ (ulong)f.Sequence << 8 ^ (ulong)kind) * 0x9E3779B97F4A7C15UL ^ (ulong)Time;
                return true;
            case Admission.Backpressure:
                attention.Raise(id, Time);
                return false;
            case Admission.Suspended:
                if (!told) Log($"History queue overflow at {id:X16}. Tracking suspended, saved history kept.");
                told = true;
                return false;
            default:
                Log($"{id:X16} {kind}: rejected");
                return false;
        }
    }

    // Anyone alive with a body: the player's own people, and everyone else who is not an animal.
    static bool Eligible(CharacterCold? c) => c is { DiedTick: < 0, Medical: not null } && (c.IsPlayer || !CharacterFacts.Animal(c));

    static string Shorten(string name) => name.Length <= NameLength ? name : name[..(char.IsHighSurrogate(name[NameLength - 1]) ? NameLength - 1 : NameLength)];

    // The engine takes its own first baseline a tick after arrival. Cover that interval here.
    void Arrive(World world, ulong id, Person p, CharacterId who)
    {
        if (p.Retired || p.Dead || world.Characters.Cold(who.Slot) is not { Medical: { } body } cold) return;
        // Somebody with a past, back after a while.
        if (gone.Remove(id, out long left) && Time - left >= Away && p.Sequence > 1) Expect(id, Topic.AgainDown);
        p.Name = Shorten(cold.Name);
        p.Mine = cold.IsPlayer;
        live[who] = id;
        p.Who = who;
        p.Body = body;
        var parts = body.Parts;
        if (p.Limbs.Length != parts.Count) p.Limbs = new (HealthPart, LimbState)[parts.Count];
        for (int i = 0; i < parts.Count; i++) p.Limbs[i] = (parts[i], parts[i].Limb);
        arrivals.Add(id);
        var at = world.Characters.Next[who.Slot].Position;
        int region = (int)MathF.Floor(at.X / 5000) * 1024 + (int)MathF.Floor(at.Z / 5000);
        attention.Place(id, region, Level.Loaded, Time);
        attention.Raise(id, Time);
    }

    public void Loaded(World world, in CharacterLoaded notice)
    {
        lock (Gate)
        {
        if (Stopped || world.Settings.Server != null) return;
        var cold = world.Characters.Cold(notice.Character.Slot);
        if (cold != null && !cold.LastingId.IsNone && People.TryGetValue(cold.LastingId.Value, out var known))
            Arrive(world, cold.LastingId.Value, known, notice.Character);
        else if (Eligible(cold)) { waiting.Enqueue(notice.Character); settled = false; }
        }
    }

    public void Removed(World world, in CharacterRemoved removed)
    {
        lock (Gate)
        {
        if (!live.Remove(removed.Character, out var id) || !People.TryGetValue(id, out var p) || p.Who != removed.Character) return;
        p.Who = CharacterId.None;
        p.Body = null;
        if (gone.Count < Capacity) gone[id] = Time;
        attention.Place(id, 0, Level.None, Time);
        }
    }

    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        if (world.Settings.Server != null) return;
        lock (Gate) Step(world);
    }

    void Step(World world)
    {
        if (startOver) StartOver(world);
        if (Stopped) return;
        steps++;
        Time = Math.Max(Time, Clock(world));
        caught.Clear();
        Events.Drain(State.Journal.World, Time);
        for (int n = 0; n < AdmissionsPerStep && waiting.TryPeek(out var who); n++)
        {
            if (!world.Characters.TryResolveNext(who, out int slot) || !Eligible(world.Characters.Cold(slot))) { waiting.Dequeue(); continue; }
            if (People.Count >= Capacity)
            {
                // Newcomers keep their turn until the next sweep. Only a world full of people already followed turns them away.
                if (Time < nextSweep || Events.Pending > 0) break;
                if (!MakeRoom(world)) { Refused += waiting.Count; waiting.Clear(); break; }
            }
            waiting.Dequeue();
            var id = world.LastingIds.GetOrGive(who);
            if (id.IsNone || world.LastingIds.Find(id) != who) continue;
            if (!People.TryGetValue(id.Value, out var p)) People.Add(id.Value, p = new Person());
            Arrive(world, id.Value, p, who);
        }
        if (steps % 30 == 0) Direct(world);
        int count = attention.Take(Time, due);
        for (int i = 0; i < count; i++) Review(world, due[i]);
        if (!settled && waiting.Count == 0 && Events.Pending == 0 && live.Count > 0)
        {
            settled = true;
            Log($"Population tracked={People.Count} loaded={live.Count} retired={Retired} refused={Refused} released={Evicted} gaps={Events.Gaps} step={Time}");
        }
    }

    // Gives up the places that matter least: people gone from the world, then those nothing happened to, then the dead,
    // then whoever has been quiet the longest. Never anyone in the world now, and never the player's own people.
    bool MakeRoom(World world)
    {
        nextSweep = Time + SweepEvery;
        var kept = world.LastingIds.KeptIds();
        var leaving = People.Where(x => x.Value is { Mine: false, Who.IsNone: true })
            .Select(x => (Id: x.Key, x.Value.Last, Rank: x.Value.Retired || !kept.Contains(new LastingId(x.Key)) ? 0 :
                x.Value.Sequence <= 1 ? 1 : x.Value.Dead ? 2 : 3))
            .OrderBy(x => x.Rank).ThenBy(x => x.Last).ThenBy(x => x.Id).Take(Released).ToArray();
        foreach (var (id, _, _) in leaving)
        {
            State.Journal.World.Drop(id);
            attention.Place(id, 0, Level.None, Time);
            People.Remove(id);
            Trail = (Trail ^ id) * 0x9E3779B97F4A7C15UL;
        }
        Evicted += leaving.Length;
        return leaving.Length > 0;
    }

    bool Resolve(World world, ulong id, Person p, out CharacterCold cold)
    {
        cold = null!;
        if (p.Who.IsNone || p.Retired || p.Dead || world.LastingIds.Find(new LastingId(id)) != p.Who ||
            world.Characters.Cold(p.Who.Slot) is not { } found || found.LastingId.Value != id) return false;
        cold = found;
        return true;
    }

    // Observers report changes. A review only states what is visibly true now and was not yet known.
    void Review(World world, ulong id)
    {
        if (!People.TryGetValue(id, out var p)) { attention.Place(id, 0, Level.None, Time); return; }
        if (!Resolve(world, id, p, out var actor))
        {
            if (!p.Who.IsNone) live.Remove(p.Who);
            p.Who = CharacterId.None;
            attention.Place(id, 0, Level.None, Time);
            return;
        }
        if (actor.DiedTick >= 0)
        {
            Add(world, id, p, actor.DiedTick, LifeEvent.Death);
            attention.Place(id, 0, Level.None, Time);
            return;
        }
        if (actor.Name.Length > 0 && !p.Name.Equals(actor.Name, StringComparison.Ordinal)) p.Name = Shorten(actor.Name);
        if (!p.Seen && !Add(world, id, p, world.Tick, LifeEvent.Seen)) return;
        bool held = actor.InSomething == HeldState.Imprisoned;
        if (held != (p.Held == true)) Add(world, id, p, world.Tick, held ? LifeEvent.Held : LifeEvent.Released);
        bool down = actor.Medical?.Unconscious == true;
        if (down != (p.Unconscious == true)) Add(world, id, p, world.Tick, down ? LifeEvent.Knockout : LifeEvent.Awoke);
        attention.Resolve(id, Time);
    }

    public void SlowWorld(World world)
    {
        if (arrivals.Count == 0) return;
        lock (Gate) Compare(world);
    }

    void Compare(World world)
    {
        if (!Stopped)
            foreach (var id in arrivals)
            {
                // Someone can arrive, leave and be released again before this runs.
                if (!People.TryGetValue(id, out var p) || !Resolve(world, id, p, out var actor) || actor.Medical is not { } body ||
                    !ReferenceEquals(body, p.Body) || body.Parts.Count != p.Limbs.Length) continue;
                for (int i = 0; i < p.Limbs.Length; i++)
                {
                    var part = body.Parts[i];
                    var (reference, before) = p.Limbs[i];
                    if (!ReferenceEquals(part, reference) || part.Limb == before) continue;
                    if (Injure(world, id, p, world.Tick, i, part.Template.Name, before, part.Limb))
                        caught[(id, i)] = part.Limb;
                }
            }
        arrivals.Clear();
    }

    bool Injure(World world, ulong id, Person p, long tick, int part, string name, LimbState before, LimbState after)
    {
        if (name.Length > 128) name = name[..128];
        return Add(world, id, p, tick, LifeEvent.Injury, new Change(tick, part, name, (Limb)(int)before, (Limb)(int)after));
    }

    bool Known(World world, CharacterId who, out ulong id, out Person p)
    {
        p = null!;
        return live.TryGetValue(who, out id) && !Stopped && People.TryGetValue(id, out p!) && Resolve(world, id, p, out _);
    }

    public void LimbChanged(World world, in LimbChange change)
    {
        lock (Gate)
        {
            if (!Known(world, change.Character, out var id, out var p)) return;
            var before = change.Before;
            if (caught.TryGetValue((id, change.Part), out var seen))
            {
                if (seen == change.After) return;
                before = seen;
            }
            Injure(world, id, p, change.Tick, change.Part, change.PartName, before, change.After);
        }
    }
    public void Died(World world, in CharacterDeath death)
    {
        lock (Gate)
            if (Known(world, death.Victim, out var id, out var p)) Add(world, id, p, death.Tick, LifeEvent.Death);
    }
    public void KnockoutChanged(World world, in KnockoutChange change)
    {
        lock (Gate)
            if (Known(world, change.Character, out var id, out var p) && (p.Unconscious == true) != change.Unconscious)
                Add(world, id, p, change.Tick, change.Unconscious ? LifeEvent.Knockout : LifeEvent.Awoke);
    }
    public void HeldStateChanged(World world, in HeldStateChange change)
    {
        bool held = change.After == HeldState.Imprisoned;
        if (held == (change.Before == HeldState.Imprisoned)) return;
        lock (Gate)
            if (Known(world, change.Character, out var id, out var p) && (p.Held == true) != held)
                Add(world, id, p, change.Tick, held ? LifeEvent.Held : LifeEvent.Released);
    }
    public void FactionChanged(World world, in FactionChange change)
    {
        lock (Gate)
        {
            if (!Known(world, change.Character, out var id, out var p)) return;
            p.Mine = world.Characters.Cold(change.Character.Slot)?.IsPlayer == true;
            ulong group = Yours;
            if (change.After != world.Player.Faction)
            {
                if (faction?.Invoke(change.After) is not { } joined || string.IsNullOrWhiteSpace(joined.Name)) return;
                group = BitConverter.ToUInt64(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(joined.Id))) | 2;
                if (!Factions.ContainsKey(group) && Factions.Count >= FactionNames) return;
                Factions[group] = Shorten(joined.Name);
            }
            Add(world, id, p, change.Tick, LifeEvent.Faction, group: group);
        }
    }

    public Memory[] Recall(ulong id) => archive == null || IsRetired(id) ? [] :
        State.Journal.World.Recall(id);

    protected override byte[]? Capture()
    {
        if (archive == null || People.Count == 0) return Stored;
        if (savedAt == (steps, Trail)) return Stored;
        try
        {
            State.Plans.Advance(Time);
            State.Towns.Advance(Time);
            Stored = archive.Save();
            savedAt = (steps, Trail);
        }
        catch (InvalidDataException e)
        {
            // Repeat the last complete entry rather than losing the history.
            Log("History checkpoint failed, previous entry kept: " + e.Message);
            return null;
        }
        return Stored;
    }
}
