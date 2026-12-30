using System.Collections.Concurrent;
using System.Numerics;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Ai;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Aggro;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Population;

namespace Nemora;

// Owns the save entry. Used as it is while following is switched off: every byte stays.
public class Record(Action<string> log) : ITickSystem, IModSaveData, IWorldReady, IStateHashed
{
    protected readonly object Gate = new();
    public readonly Book Book = new();
    protected void Log(string text) => log(text);
    public bool Blocked => Book.Blocked;

    public void Read(Stream stream)
    {
        using var m = new MemoryStream();
        stream.CopyTo(m);
        lock (Gate)
        {
            Book.Read(m.ToArray());
            if (Book.Blocked) log("The stories in this save cannot be read. They are kept unchanged and nothing new is recorded.");
            if (Book.Recovered) log("The latest stories in this save were damaged. Continuing from the save before it.");
            if (Book.Fresh) log("Stories written by NEMORA 1 are not read by version 2. Starting new ones.");
            Restored();
        }
    }
    protected virtual void Restored() { }
    protected virtual void Saving() { }
    public void Write(Stream stream)
    {
        lock (Gate) { if (!Book.Blocked) Saving(); stream.Write(Book.Write()); }
    }
    public virtual void Ready(World world, bool fromSave)
    {
        if (Blocked || Book.People.Count == 0) return;
        var kept = fromSave ? world.LastingIds.KeptIds() : [];
        lock (Gate) foreach (var p in Book.People.Values) if (!kept.Contains(new LastingId(p.Id))) p.Gone = true;
    }
    public void Hash(ref StateHasher hash)
    {
        hash.Add(this is Chronicle);
        hash.Add(Blocked);
        hash.Add(Book.Time);
        hash.Add(Book.People.Count);
    }
}

// What the game's own data says about sides and places.
public class Realm(PopulationData? data = null)
{
    // The plain name of a kind of person, "Dust Bandit".
    public virtual string? Kind(string record) => data?.Db?.Find(record)?.ShownName();
    public virtual (string Id, string Name)? Side(int faction) =>
        data != null && faction >= 0 && faction < data.Factions.Count && data.FactionRecord(faction) is { } f ? (f.Id, f.Name) : null;
    // Only towns anybody can know about.
    static bool Known(TownData t, bool camps) => t is { IsPublic: true, IsSecret: false, Name.Length: > 0 } &&
        (t.Type is TownType.Town or TownType.Village or TownType.Outpost || camps && t.Type is TownType.SlaveCamp or TownType.Prison or TownType.Military);
    public virtual string? Town(Vector3 at) => data is { Sites.Count: > 0 } && data.TownAt(at) is >= 0 and var i && Known(data.Sites[i].Town, true) ? data.Sites[i].Town.Name : null;
    public virtual string? Close(Vector3 at)
    {
        (float Far, string? Name) best = (4000, null);
        foreach (var s in data?.Sites ?? [])
            if (Known(s.Town, false) && Vector2.Distance(new(at.X, at.Z), new(s.Position.X, s.Position.Z)) - s.Town.Radius is var far && far < best.Far) best = (far, s.Town.Name);
        return best.Name;
    }
    public virtual bool Hostile(World world, int faction) => world.SystemOf<AggroSystem>()?.Relations is { } r && r.Knows(faction) && r.IsHostile(world.Player.Faction, faction);
}

// Watches the people around the player and writes down what the game reports. Changes nothing in the world.
public sealed partial class Chronicle(Action<string> log, Realm? realm = null) : Record(log),
    ILimbObserver, ICharacterDeathObserver, IKnockoutObserver, IHeldStateObserver, IFactionChangeObserver, ICarryObserver,
    ICharacterLoadedObserver, ICharacterRemovedObserver
{
    public const int AdmissionsPerStep = 16, Released = 64;
    public const long SweepEvery = 3600;
    // Away this long counts as a new meeting. Shorter than a minute counts as never gone.
    public const long Away = 3 * 3600, Blink = 60;
    // Units: ten to a metre.
    const float Sight = 400, Close = 150;

    sealed class Here(Person p, CharacterId who, MedicalState body) { public readonly Person P = p; public readonly CharacterId Who = who; public readonly MedicalState Body = body; }
    readonly Dictionary<CharacterId, Here> live = new();
    readonly Dictionary<ulong, Here> present = new();
    readonly Queue<CharacterId> waiting = new();
    readonly List<CharacterId> arrivals = new();
    readonly List<Here> round = new();
    int turn;
    long steps, nextSweep;
    volatile bool startOver;
    public long Evicted { get; private set; }
    public long Refused { get; private set; }
    public int Present => live.Count;

    static volatile Chronicle? current;
    public static Chronicle? Current { get => current; private set => current = value; }

    static long Clock(World world) => double.IsFinite(world.GameHours) ? (long)Math.Clamp(world.GameHours * 3600, 0, 1L << 50) : 0;

    protected override void Restored()
    {
        live.Clear(); present.Clear(); waiting.Clear(); arrivals.Clear(); round.Clear();
        (turn, steps, nextSweep) = (0, 0, 0);
        Forget();
    }
    protected override void Saving()
    {
        foreach (var h in live.Values) h.P.SeenAt = Book.Time;
    }
    public override void Ready(World world, bool fromSave)
    {
        base.Ready(world, fromSave);
        Current = this;
    }
    // Asked for by the player, and only for stories that cannot be read.
    public void RequestStartOver() => startOver = true;

    // Anyone alive with a body: the player's own, and everyone else who is not an animal.
    static bool Eligible(CharacterCold? c) => c is { DiedTick: < 0, Medical: not null } && (c.IsPlayer || !CharacterFacts.Animal(c));

    public void Loaded(World world, in CharacterLoaded notice)
    {
        if (Blocked || world.Settings.Server != null) return;
        lock (Gate)
        {
            var cold = world.Characters.Cold(notice.Character.Slot);
            if (cold != null && !cold.LastingId.IsNone && Book.People.TryGetValue(cold.LastingId.Value, out var known)) Arrive(world, known, notice.Character, cold);
            else if (Eligible(cold)) waiting.Enqueue(notice.Character);
        }
    }
    public void Removed(World world, in CharacterRemoved removed)
    {
        lock (Gate) if (live.TryGetValue(removed.Character, out var h)) Leave(h);
    }
    void Leave(Here h)
    {
        live.Remove(h.Who);
        if (present.GetValueOrDefault(h.P.Id) == h) present.Remove(h.P.Id);
        h.P.SeenAt = Book.Time;
        answers.Remove(h.P.Id);
    }

    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        if (world.Settings.Server != null) return;
        lock (Gate)
        {
            if (startOver) StartOver(world);
            if (Blocked) return;
            steps++;
            Book.Time = Math.Max(Book.Time, Clock(world));
            Admit(world);
            // Everybody is looked at again and again for what the game sends no notice of: a trade, a town, chains, a new name.
            if (turn >= round.Count) { round.Clear(); round.AddRange(live.Values); turn = 0; }
            for (int n = Math.Max(1, round.Count / 60 + 1); n > 0 && turn < round.Count; n--) Review(world, round[turn++]);
            if (steps % 30 == 0) Direct(world);
        }
    }

    void Admit(World world)
    {
        for (int n = 0; n < AdmissionsPerStep && waiting.TryPeek(out var who); n++)
        {
            if (!world.Characters.TryResolveNext(who, out int slot) || world.Characters.Cold(slot) is not { } cold || !Eligible(cold)) { waiting.Dequeue(); continue; }
            if (Book.People.Count >= Book.Capacity)
            {
                // Newcomers keep their turn until the next sweep. Only a world full of people already followed turns them away.
                if (Book.Time < nextSweep) break;
                if (!MakeRoom(world)) { Refused += waiting.Count; waiting.Clear(); break; }
            }
            waiting.Dequeue();
            var id = world.LastingIds.GetOrGive(who);
            if (id.IsNone || world.LastingIds.Find(id) != who) continue;
            if (!Book.People.TryGetValue(id.Value, out var p)) Book.People.Add(id.Value, p = new Person { Id = id.Value });
            Arrive(world, p, who, cold);
        }
    }

    // Gives up the places that matter least: people gone from the world, then those nothing happened to, then the dead, then whoever has been
    // quiet the longest. Never anyone here now, the player's own people, or someone the player follows.
    bool MakeRoom(World world)
    {
        nextSweep = Book.Time + SweepEvery;
        var kept = world.LastingIds.KeptIds();
        var leaving = Book.People.Values.Where(p => !p.Mine && !p.Pinned && !present.ContainsKey(p.Id))
            .OrderBy(p => p.Gone || !kept.Contains(new LastingId(p.Id)) ? 0 : !p.Eventful ? 1 : p.Dead ? 2 : 3).ThenBy(p => p.Last).ThenBy(p => p.Id).Take(Released).ToArray();
        foreach (var p in leaving) Book.People.Remove(p.Id);
        Evicted += leaving.Length;
        return leaving.Length > 0;
    }

    void StartOver(World world)
    {
        startOver = false;
        if (!Blocked) return;
        Book.Clear();
        Restored();
        for (int slot = 0; slot < world.Characters.HighWater; slot++) if (Eligible(world.Characters.Cold(slot))) waiting.Enqueue(world.Characters.IdOf(slot));
        Log("Started new stories.");
    }

    void Arrive(World world, Person p, CharacterId who, CharacterCold cold)
    {
        if (p.Dead || cold.Medical is not { } body) return;
        p.Gone = false;
        var h = new Here(p, who, body);
        live[who] = present[p.Id] = h;
        arrivals.Add(who);
        Describe(world, p, cold);
        string place = Place(world, who), town = Town(world, who);
        long now = Book.Time;
        bool down = body.Unconscious, held = cold.InSomething == HeldState.Imprisoned, chained = cold.SlaveState == 1;
        if (p.Life.Count == 0)
        {
            p.FirstAt = p.MetAt = p.SeenAt = now;
            p.Limbs = States(body);
            p.Slave = cold.SlaveState;
            p.Class = (byte)cold.NpcClass;
            p.Town = town;
            (p.SideId, p.Side) = cold.IsPlayer ? ("you", "your squad") : SideOf(cold.Faction);
            p.Voice = Lines.VoiceFor(p.Id, p.Class, p.Robot);
            // Limbs already gone belong to the time before, and are said so.
            var gone = body.Parts.Where(x => x.Limb is LimbState.Stump or LimbState.Crushed or LimbState.Replaced)
                .Select(x => Limb(x) + (x.Limb == LimbState.Stump ? " missing" : x.Limb == LimbState.Crushed ? " crushed" : " artificial"));
            p.Add(new(Kind.Begins, now) { What = Book.Cut(string.Join(", ", gone)), Place = place });
            if (held) p.Add(new(Kind.Caged, now) { Already = true, Place = place });
            if (chained) p.Add(new(Kind.Enslaved, now) { Already = true, Place = place });
            if (down) p.Add(new(Kind.Down, now) { Already = true, Place = place });
            return;
        }
        long seen = p.SeenAt < 0 ? now : p.SeenAt, apart = now - seen;
        // What changed while nobody watched is written down as exactly that.
        long since = apart > Blink ? seen : -1;
        var limbs = new List<Deed>();
        if (p.Limbs.Length == body.Parts.Count)
            for (int i = 0; i < p.Limbs.Length; i++)
                if (p.Limbs[i] != (byte)body.Parts[i].Limb) limbs.Add(Changed(p, i, Limb(body.Parts[i]), (LimbState)p.Limbs[i], body.Parts[i].Limb, "") with { Since = since });
        var before = p.Limbs;
        p.Limbs = States(body);
        foreach (var d in limbs) p.Add(d);
        bool wasCaged = p.Open(Kind.Caged) >= 0;
        Settle(p, Kind.Caged, held, since, place);
        Settle(p, Kind.Enslaved, chained, since, place, cold.SlaveState > 1 ? How.Escaped : How.Unknown);
        Settle(p, Kind.Down, down, since, place);
        p.Slave = cold.SlaveState;
        Turn(world, p, cold, since, place);
        if (apart >= 86400 && town.Length > 0 && p.Town.Length > 0 && town != p.Town && !p.Mine) p.Add(new(Kind.Moved, now) { Since = since, What = p.Town, Place = town });
        if (town.Length > 0) p.Town = town;
        if (apart < Away) return;
        long met = p.MetAt;
        p.MetAt = now;
        p.Meetings++;
        Reunited(p, limbs, wasCaged && !held, seen, met);
    }

    // A long state compared with how it was left.
    void Settle(Person p, Kind kind, bool on, long since, string place, How end = How.Unknown)
    {
        int open = p.Open(kind);
        if (on == open >= 0) return;
        if (on) p.Add(new(kind, Book.Time) { Since = since, Place = place });
        else p.Life[open] = p.Life[open] with { Until = Book.Time, EndSince = since, End = end };
    }

    static byte[] States(MedicalState body) => body.Parts.Take(255).Select(x => (byte)x.Limb).ToArray();
    static string Limb(HealthPart part) => Limb(part.Template.Name);
    static string Limb(string? name) => Book.Cut((name ?? "").Trim().ToLowerInvariant());

    void Describe(World world, Person p, CharacterCold cold)
    {
        p.Name = Book.Cut(cold.Name);
        p.Named = Named(cold);
        p.Mine = cold.IsPlayer;
        p.Race = Book.Cut(cold.Race?.Name);
        p.Robot = cold.Race?.IsRobot == true;
    }
    // "Dust Bandit" is what the record is called. "Ruka" is a name.
    bool Named(CharacterCold cold) => cold.IsPlayer || cold.Name.Length > 0 &&
        !string.Equals(realm?.Kind(cold.RecordId ?? ""), cold.Name, StringComparison.OrdinalIgnoreCase) && !Common(cold.Name);
    static readonly string[] Trades = ["bandit", "guard", "soldier", "ninja", "slave", "servant", "trader", "farmer", "mercenary", "barman", "citizen", "hunter", "warrior", "samurai", "nomad", "drifter"];
    static bool Common(string name) => name.Contains(' ') && Trades.Any(t => name.EndsWith(t, StringComparison.OrdinalIgnoreCase));

    (string Id, string Name) SideOf(int faction) => realm?.Side(faction) is { } f && !string.IsNullOrWhiteSpace(f.Name) ? (Book.Cut(f.Id), Book.Cut(f.Name)) : ("", "");

    #region Places

    // Names of regions come from the interface, one per square of 200 metres. Unknown until it was asked for.
    internal static readonly ConcurrentDictionary<(int, int), string> Regions = new();
    internal static readonly ConcurrentQueue<(int, int)> Asked = new();
    internal const float Square = 2000;
    static (int, int) SquareOf(Vector3 at) => ((int)MathF.Floor(at.X / Square), (int)MathF.Floor(at.Z / Square));

    Vector3 At(World world, CharacterId who) => world.Characters.Next[who.Slot].Position;
    string Town(World world, CharacterId who) => Book.Cut(realm?.Town(At(world, who)));
    // "in Squin", "near Squin", "in Border Zone" or nothing.
    string Place(World world, CharacterId who)
    {
        if (Town(world, who) is { Length: > 0 } town) return Book.Cut("in " + town);
        var at = At(world, who);
        if (realm?.Close(at) is { Length: > 0 } close) return Book.Cut("near " + close);
        var square = SquareOf(at);
        if (Regions.TryGetValue(square, out var region)) return region.Length > 0 ? Book.Cut("in " + region) : "";
        if (Asked.Count < 64) Asked.Enqueue(square);
        return "";
    }

    #endregion

    #region What happens

    bool Known(World world, CharacterId who, out Here h, out CharacterCold cold)
    {
        cold = null!;
        if (Blocked || !live.TryGetValue(who, out h!)) { h = null!; return false; }
        if (h.P.Dead || world.LastingIds.Find(new LastingId(h.P.Id)) != who || world.Characters.Cold(who.Slot) is not { } c || c.LastingId.Value != h.P.Id) return false;
        cold = c;
        return true;
    }

    Deed Blame(World world, Deed deed, CharacterId by, Person p)
    {
        if (by.IsNone || !world.Characters.TryResolveNext(by, out int slot) || world.Characters.Cold(slot) is not { Name.Length: > 0 } c) return deed;
        ulong id = c.LastingId.IsNone ? 0 : c.LastingId.Value;
        return id == p.Id ? deed : deed with { By = id, ByName = Book.Cut(c.Name), ByNamed = Named(c) };
    }

    Deed Changed(Person p, int part, string name, LimbState before, LimbState after, string place) => new(after switch
    {
        LimbState.Stump => Kind.LimbLost, LimbState.Crushed => Kind.LimbCrushed, LimbState.Replaced => Kind.LimbFitted, _ => Kind.LimbHealed
    }, Book.Time) { What = before == LimbState.Replaced && after == LimbState.Stump ? Book.Cut("artificial " + name) : name, Place = place };

    void Injure(World world, Here h, int part, string name, LimbState after, How how, CharacterId by)
    {
        var p = h.P;
        if (part < 0 || part >= p.Limbs.Length || p.Limbs[part] == (byte)after) return;
        var before = (LimbState)p.Limbs[part];
        p.Limbs[part] = (byte)after;
        var deed = Blame(world, Changed(p, part, name, before, after, Place(world, h.Who)) with { How = how }, how == How.Blow || how == How.Eaten ? by : CharacterId.None, p);
        p.Add(deed);
        if (deed.Kind == Kind.LimbLost && how != How.Surgery) Witnessed(world, h, deed);
        Told(world, h, deed);
    }

    public void LimbChanged(World world, in LimbChange change)
    {
        lock (Gate)
            if (Known(world, change.Character, out var h, out _))
                Injure(world, h, change.Part, Limb(change.PartName), change.After, change.Cause switch
                {
                    LimbCause.Blow => How.Blow, LimbCause.Wound => How.Wound, LimbCause.Eaten => How.Eaten, LimbCause.Rack => How.Rack, LimbCause.Surgery => How.Surgery, _ => How.Unknown
                }, change.By);
    }

    // The engine takes its own first look at a body one step after it arrives. This covers the step between.
    public void SlowWorld(World world)
    {
        if (arrivals.Count == 0) return;
        lock (Gate)
        {
            foreach (var who in arrivals)
                if (Known(world, who, out var h, out var cold) && ReferenceEquals(cold.Medical, h.Body) && h.Body.Parts.Count == h.P.Limbs.Length)
                    for (int i = 0; i < h.P.Limbs.Length; i++) Injure(world, h, i, Limb(h.Body.Parts[i]), h.Body.Parts[i].Limb, How.Unknown, CharacterId.None);
            arrivals.Clear();
        }
    }

    public void Died(World world, in CharacterDeath death)
    {
        lock (Gate)
            if (Known(world, death.Victim, out var h, out _))
                Die(world, h, death.Site switch { DeathSite.Execution => How.Executed, DeathSite.Eaten => How.Eaten, DeathSite.Rack => How.Rack, _ => death.Cause switch
                {
                    DeathCause.BloodLoss => How.BloodLoss, DeathCause.Starvation => How.Starved, DeathCause.Eaten => How.Eaten, DeathCause.VitalPart => How.Blow, _ => How.Unknown
                } }, death.Killer);
    }
    void Die(World world, Here h, How how, CharacterId by)
    {
        var p = h.P;
        for (int i = 0; i < p.Life.Count; i++) if (p.Life[i].Open) p.Life[i] = p.Life[i] with { Until = Book.Time };
        var deed = Blame(world, new Deed(Kind.Died, Book.Time) { Place = Place(world, h.Who), How = how }, by, p);
        p.Add(deed);
        p.Dead = true;
        Witnessed(world, h, deed);
        Told(world, h, deed);
    }

    void Set(World world, Here h, Kind kind, bool on, How end = How.Unknown, CharacterId by = default)
    {
        var p = h.P;
        int open = p.Open(kind);
        if (on == open >= 0) return;
        Deed deed;
        if (on) p.Add(deed = Blame(world, new Deed(kind, Book.Time) { Place = Place(world, h.Who) }, by, p));
        else p.Life[open] = deed = p.Life[open] with { Until = Book.Time, End = end };
        if (on && kind != Kind.Down) Witnessed(world, h, deed);
        Told(world, h, deed);
    }

    public void KnockoutChanged(World world, in KnockoutChange change)
    {
        lock (Gate)
            if (Known(world, change.Character, out var h, out var cold)) Set(world, h, Kind.Down, change.Unconscious, by: change.Unconscious ? cold.DefeatedBy : CharacterId.None);
    }
    public void HeldStateChanged(World world, in HeldStateChange change)
    {
        bool held = change.After == HeldState.Imprisoned;
        if (held == (change.Before == HeldState.Imprisoned)) return;
        lock (Gate)
            if (Known(world, change.Character, out var h, out _))
                Set(world, h, Kind.Caged, held, change.Cause switch { HeldCause.Released => How.Released, HeldCause.Bought => How.Bought, HeldCause.GotOut => How.Escaped, HeldCause.Bailed => How.Bailed, _ => How.Unknown },
                    held ? change.By : CharacterId.None);
    }
    public void CarryChanged(World world, in CarryChange change)
    {
        if (!change.PickedUp) return;
        lock (Gate)
        {
            if (!Known(world, change.Carried, out var h, out var cold) || !Known(world, change.Carrier, out var by, out var carrier)) return;
            // Help is one of their own, out cold, being carried by their own side. Anything else may be a kidnapping, and is not called help.
            if (cold.Medical is not { Unconscious: true } || cold.Faction != carrier.Faction || cold.SlaveState == 1) return;
            if (h.P.Life.Any(d => d.Kind == Kind.Carried && d.By == by.P.Id && Book.Time - d.Time < 86400)) return;
            var deed = Blame(world, new Deed(Kind.Carried, Book.Time) { Place = Place(world, h.Who) }, change.Carrier, h.P);
            h.P.Add(deed);
            h.P.Tie(new(by.P.Id, by.P.Name, Bond.Carried, Book.Time, "", deed.Place));
            Told(world, h, deed);
        }
    }
    public void FactionChanged(World world, in FactionChange change)
    {
        lock (Gate)
            if (Known(world, change.Character, out var h, out var cold)) Turn(world, h.P, cold, -1, Place(world, h.Who), h, change.After);
    }
    void Turn(World world, Person p, CharacterCold cold, long since, string place, Here? h = null, int? after = null)
    {
        bool mine = after is { } f ? f == world.Player.Faction : cold.IsPlayer;
        var (id, name) = SideOf(after ?? cold.Faction);
        if (mine ? p.SideId == "you" : id == p.SideId || id.Length == 0 && p.SideId != "you") { p.Mine = mine; return; }
        var deed = new Deed(mine ? Kind.Joined : p.SideId == "you" ? Kind.LeftSquad : Kind.Side, Book.Time) { Since = since, What = mine ? "" : name, Place = place };
        p.Mine = mine;
        (p.SideId, p.Side) = mine ? ("you", "your squad") : (id, name);
        p.Add(deed);
        if (h != null) Told(world, h, deed);
    }

    // What the game sends no notice of.
    void Review(World world, Here h)
    {
        if (!live.TryGetValue(h.Who, out var now) || now != h) return;
        if (!Known(world, h.Who, out _, out var cold)) { answers.Remove(h.P.Id); if (!h.P.Dead) Leave(h); return; }
        var p = h.P;
        if (p.Saw.Count > 0 && !Fighting && Near(world, h, false) && CanSpeak(world, h, out _)) answers.Add(p.Id); else answers.Remove(p.Id);
        if (cold.DiedTick >= 0) { Die(world, h, How.Unknown, CharacterId.None); return; }
        Describe(world, p, cold);
        Set(world, h, Kind.Caged, cold.InSomething == HeldState.Imprisoned);
        Set(world, h, Kind.Down, cold.Medical!.Unconscious);
        if (cold.SlaveState != p.Slave)
        {
            p.Slave = cold.SlaveState;
            Set(world, h, Kind.Enslaved, cold.SlaveState == 1, cold.SlaveState > 1 ? How.Escaped : How.Freed);
        }
        if (Town(world, h.Who) is { Length: > 0 } town) p.Town = town;
        string job = p.Mine ? cold.Jobs.Count > 0 ? Work(cold.Jobs[0].Type) : "" : "";
        if (job.Length > 0 && job != p.Job)
        {
            bool first = !p.Life.Any(d => d.Kind == Kind.Work && d.What == job);
            p.Job = job;
            if (first) p.Add(new(Kind.Work, Book.Time) { What = job, Place = Place(world, h.Who) });
        }
        if ((byte)cold.NpcClass != p.Class)
        {
            p.Class = (byte)cold.NpcClass;
            if (!p.Mine && Trade(cold.NpcClass) is { Length: > 0 } trade) p.Add(new(Kind.Work, Book.Time) { What = trade, Place = Place(world, h.Who) });
        }
    }
    static string Trade(FundamentalType c) => c switch
    {
        FundamentalType.LawEnforcement => "a guard", FundamentalType.Military => "a soldier", FundamentalType.Trader => "a trader", FundamentalType.Slaver => "a slaver",
        FundamentalType.Bandit => "a bandit", FundamentalType.Adventurer => "an adventurer", FundamentalType.Diplomat => "an envoy", _ => ""
    };
    static string Work(TaskType t) => t switch
    {
        TaskType.JobMedic or TaskType.FirstAidOrder => "a medic", TaskType.JobRepairRobot or TaskType.FirstAidRobot => "a robot mechanic", TaskType.JobBuilder or TaskType.Build => "a builder",
        TaskType.JobKeepEverythingRunning => "an engineer", TaskType.OperateMachinery => "a worker at the machines", TaskType.AutoLabouringMines => "a miner",
        TaskType.ManATurret or TaskType.ManATurretPlayerJob or TaskType.ManATurretOnBuilding => "a turret gunner", TaskType.Bodyguard => "a bodyguard",
        TaskType.FindAndRescue or TaskType.FindAndRescueIfTheresBeds => "the one who brings back the wounded", _ => ""
    };

    // Who was close enough to see it, awake, and not on the other side of a wall. Nothing they do depends on it.
    void Witnessed(World world, Here victim, Deed deed)
    {
        var at = At(world, victim.Who);
        var house = world.Sight.BuildingOf(victim.Who.Slot);
        int side = world.Characters.Cold(victim.Who.Slot)?.Faction ?? -1;
        var saw = new List<(float Far, Here H, bool Own)>();
        foreach (var h in live.Values)
        {
            if (h == victim || h.P.Dead) continue;
            float far = Vector3.DistanceSquared(at, At(world, h.Who));
            if (far > Sight * Sight || world.Characters.Cold(h.Who.Slot) is not { DiedTick: < 0, Medical.Unconscious: false } cold || CharacterFacts.Animal(cold) ||
                world.Sight.BuildingOf(h.Who.Slot) != house) continue;
            saw.Add((far, h, cold.Faction == side));
        }
        foreach (var (far, h, _) in saw.OrderBy(x => x.Far).ThenBy(x => x.H.P.Id).Take(12))
            h.P.Remember(new(victim.P.Id, victim.P.Name, deed, far < Close * Close));
        if (deed.Kind != Kind.Died) return;
        // Those on the same side who came through it share that from now on.
        var through = saw.Where(x => x.Own).OrderBy(x => x.Far).ThenBy(x => x.H.P.Id).Take(4).Select(x => x.H.P).ToArray();
        foreach (var a in through) foreach (var b in through) if (a != b) a.Tie(new(b.Id, b.Name, Bond.SawFall, Book.Time, victim.P.Name, deed.Place));
    }

    #endregion
}
