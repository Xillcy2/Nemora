using System.Diagnostics;
using Meitou.Content;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Data.Save;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Saving;
using Nemora;
using Nemora.Core;

static void Check(bool condition, string label)
{
    if (!condition) throw new Exception(label);
    Console.WriteLine("PASS " + label);
}
static World Make(params ITickSystem[] systems) =>
    new(new WorldSettings { Seed = 7, Threads = 1, PublishSnapshots = false }, new OpenGroundWalkability((x, z) => 0), systems);
static CharacterCold Patient(int serial)
{
    var source = new SaveCharacter(new SavePlatoon(new FcsRecord(), null), new FcsInstance { Target = "test" })
        { GameState = new FcsRecord(), Handle = new Hand(1, 2, 3, 4, serial) };
    var arm = new BodyPartTemplate { StringId = "p", Name = "Arm", Type = BodyPartType.Arm };
    return new CharacterCold {
        Name = "Twin",
        Save = new SavedCharacterLink { Source = source, PlatoonName = "Synthetic", Slot = serial },
        Medical = new MedicalState([new HealthPart(arm, 1, 100)])
    };
}
static byte[] Save(IModSaveData s) { using var m = new MemoryStream(); s.Write(m); return m.ToArray(); }
static Population Load(byte[] b, Action<string>? log = null) { var p = new Population(log ?? (_ => { })); p.Read(new MemoryStream(b)); return p; }

// Reads one entry written by the real client. The driver compares it with the engine's own identity list.
if (args is ["--verify-entry", var file])
{
    using var reader = new BinaryReader(File.OpenRead(file));
    if (!reader.ReadBytes(4).AsSpan().SequenceEqual("MTMD"u8) || reader.ReadInt32() != 1 || reader.ReadInt32() != 1 ||
        reader.ReadString() != "chronicle") throw new InvalidDataException();
    int length = reader.ReadInt32();
    if (length != reader.BaseStream.Length - reader.BaseStream.Position) throw new InvalidDataException();
    var data = reader.ReadBytes(length);
    var probe = Load(data, Console.WriteLine);
    if (probe.Blocked || probe.Suspended) throw new InvalidDataException("blocked");
    Console.WriteLine($"ENTRY identities={probe.Identities} retired={probe.Retired} pending={probe.Pending} gaps={probe.Gaps} bytes={length}");
    return;
}
if (args is ["--perf"]) { Perf(); return; }

var active = new Population(Console.WriteLine);
using (var world = Make(active))
{
    var cold = Enumerable.Range(1, 300).Select(Patient).ToArray();
    var who = cold.Select(c => world.Characters.Spawn(default, c, 0)).ToArray();
    var hero = Patient(999); hero.IsPlayer = true;
    world.Characters.Spawn(default, hero, 0);
    world.TellReady(false);
    world.RunTicks(1);
    Check(active.Identities == 16, "admission is bounded per step");
    world.RunTicks(40);
    var ids = cold.Select(c => c.LastingId.Value).ToArray();
    Check(active.Identities == 301 && ids.Distinct().Count() == 300 && !hero.LastingId.IsNone, "everyone tracked once, the player's own people too");
    Check(ids.All(i => active.StateOf(i) is { Sequence: 1, Presence: Presence.Seen }), "one sighting each");

    // Everyone is hurt in the same tick: far above the 64 event budget.
    foreach (var c in cold) c.Medical!.Parts[0].Limb = LimbState.Stump;
    world.RunTicks(1);
    Check(active.Pending == 300 && !active.Suspended, "a mass injury queues without loss");
    world.RunTicks(2);
    Check(active.Pending > 0, "backlog still draining");
    var mid = Save(active);
    var resumed = Load(mid, Console.WriteLine);
    Check(!resumed.Blocked && resumed.Pending == active.Pending, "a save taken during a backlog reloads with the backlog");
    // The restored copy follows the same people through the engine's own notices.
    resumed.Ready(world, true);
    foreach (var c in who) resumed.Loaded(world, new(world.Tick, c));
    for (int n = 0; n < 20; n++) { world.GameHours += 2 / 3600.0; resumed.Inputs(world, []); resumed.SlowWorld(world); }
    Check(ids.All(i => resumed.StateOf(i) is { Sequence: 2, Losses: 1 }) && resumed.Pending == 0 && resumed.Retired == 0,
        "resumed backlog gives each person exactly one injury");
    world.RunTicks(20);
    Check(ids.All(i => active.StateOf(i) is { Sequence: 2, Losses: 1, Fittings: 0 }) && active.Gaps == 0, "300 separate injuries, none crossed");

    // Unload, change while away, return in another slot beside a lookalike.
    world.Characters.Remove(who[5]);
    world.RunTicks(1);
    int present = active.Present;
    cold[5].Medical!.Parts[0].Limb = LimbState.Replaced;
    var twin = Patient(5000);
    var twinId = world.Characters.Spawn(default, twin, world.Tick);
    world.RunTicks(3);
    var back = world.Characters.Spawn(default, cold[5], world.Tick);
    world.RunTicks(3);
    Check(present == 300 && back.Slot != twinId.Slot && active.StateOf(ids[5]).Sequence == 2 &&
        active.StateOf(twin.LastingId.Value) is { Sequence: 1, Losses: 0 }, "a return is not an event, a lookalike inherits nothing");
    cold[5].Medical!.Parts[0].Limb = LimbState.Stump;
    world.RunTicks(3);
    Check(active.StateOf(ids[5]).Sequence == 3 && active.Gaps == 1 && !active.Suspended, "an unseen fitting marks one record incomplete");
    cold[6].Medical!.Parts[0].Limb = LimbState.Replaced;
    world.RunTicks(3);
    Check(active.StateOf(ids[6]) is { Sequence: 3, Fittings: 1 }, "everyone else keeps being tracked after a gap");

    // Change between arrival and the engine's own first baseline.
    var late = Patient(6000);
    world.Characters.Spawn(default, late, world.Tick);
    world.RunTicks(1);
    int before = (int)active.StateOf(late.LastingId.Value).Sequence;
    Check(before <= 1, "newcomer admitted");
    active.HeldStateChanged(world, new(world.Tick, who[7], HeldState.None, HeldState.Bed, ""));
    active.HeldStateChanged(world, new(world.Tick, who[8], HeldState.None, HeldState.Imprisoned, ""));
    active.KnockoutChanged(world, new(world.Tick, who[8], true, 1, false));
    active.KnockoutChanged(world, new(world.Tick, who[8], true, 1, false));
    active.Died(world, new(world.Tick, who[9], "", 0, 0, default, default, default, 0));
    active.KnockoutChanged(world, new(world.Tick, who[9], true, 1, false));
    world.RunTicks(2);
    Check(active.StateOf(ids[7]).Held == null && active.StateOf(ids[8]) is { Sequence: 4, Held: true, Unconscious: true },
        "custody and knockout once, a bed is not custody");
    Check(active.StateOf(ids[9]).Presence == Presence.Dead, "death ends the record");
    // The fixture body was never actually jailed, so the ten-minute review must correct both states.
    world.RunTicks(1200);
    Check(active.StateOf(ids[8]) is { Held: false, Unconscious: false } && active.StateOf(ids[9]).Sequence == 3,
        "periodic review repairs a missed release, never the dead");
    Check(active.Recall(ids[8]).Any(m => m.Evidence.Kind == LifeEvent.Held), "personal memory available per person");

    var bytes = Save(active);
    Check(Load(bytes) is { Blocked: false } copy && ids.All(i => copy.StateOf(i) == active.StateOf(i)) && copy.Gaps == 1, "whole population reload");
    var passive = new PopulationRecord(_ => { });
    passive.Read(new MemoryStream(bytes));
    passive.Ready(world, true);
    Check(Save(passive).SequenceEqual(bytes), "passive mode preserves every byte");
    using var empty = Make();
    passive.Ready(empty, true);
    var closed = Load(Save(passive));
    Check(closed.Retired == closed.Identities && !closed.Blocked && closed.Recall(ids[0]).Length == 0, "identities lost in passive mode stay closed");
    foreach (var bad in new[] { bytes[..60], new byte[] { 1, 2, 3 }, [.. bytes, 0], "NEM9 newer history"u8.ToArray() })
    {
        var p = Load(bad);
        p.Ready(world, true);
        p.Inputs(world, []);
        Check(p.Blocked && Save(p).SequenceEqual(bad), "unreadable entry preserved exactly");
    }
    Check(Save(new Population(_ => { })).Length == 0, "nothing is written before anyone is tracked");
}

var full = new Population(Console.WriteLine);
using (var world = Make(full))
{
    for (int i = 1; i <= 1100; i++) world.Characters.Spawn(default, Patient(i), 0);
    world.TellReady(false);
    world.RunTicks(200);
    Check(full.Identities == 1000 && full.Refused == 100 && world.Characters.HighWater == 1100, "capacity refuses newcomers and counts them");
}

Release();
Moments();
Recovery();
Telling();

// Who speaks, when, and that every line is whole.
static void Moments()
{
    foreach (Topic t in Enum.GetValues<Topic>())
    {
        var lines = Lines.Of(t);
        Check(lines.Length >= 6 && lines.Distinct().Count() == lines.Length && lines.All(l =>
            Lines.Fill(l, "left arm", "2 days") is { Length: > 3 and < 170 } x && !x.Contains('{') && !x.Contains('\u2014') &&
            (Lines.Needs(t) || !(l.Contains("{limb}") || l.Contains("{name}") || l.Contains("{side}"))) &&
            (t is >= Topic.PastLost and <= Topic.OursDown || !l.Contains("{ago}"))), "lines for " + t);
    }
    var book = new Population(_ => { });
    using var world = Make(book);
    var cold = Enumerable.Range(1, 3).Select(Patient).ToArray();
    cold[0].IsPlayer = true;
    var who = cold.Select(c => world.Characters.Spawn(default, c, 0)).ToArray();
    world.TellReady(false);
    Population.Speaking = true;
    Population.Gap = 0;
    Cue? Next(int ticks)
    {
        for (int i = 0; i < ticks; i++) { world.RunTicks(1); if (Population.NextCue is { } c) { Population.NextCue = null; return c; } }
        return null;
    }
    Check(Next(200) is { Topic: Topic.OursDay or Topic.StrangerDay or Topic.OursNight or Topic.StrangerNight }, "a quiet moment has everyday remarks");
    while (Next(200) != null) { }
    cold[1].Medical!.Parts[0].Limb = LimbState.Stump;
    var said = Next(400);
    Check(said is { Topic: Topic.Lost } && said.Who == who[1] && said.Name == "Twin", "whoever lost a limb speaks about it");
    cold[0].InCombat = true;
    cold[0].Medical!.Parts[0].Limb = LimbState.Stump;
    Check(Next(400) == null && Population.Fighting, "never during a fight");
    cold[0].InCombat = false;
    var after = Enumerable.Range(0, 5).Select(_ => Next(900)).ToArray();
    Check(after.Any(c => c?.Topic == Topic.LostOurs) && after.Any(c => c?.Topic == Topic.Hurt) && !Population.Fighting, "the squad speaks after the fight");
    Population.Speaking = false;
    cold[2].Medical!.Parts[0].Limb = LimbState.Stump;
    Check(Next(600) == null, "switched off, nobody speaks");
    Population.Speaking = true;
    world.GameHours += 30;
    var old = Enumerable.Range(0, 12).Select(_ => { world.GameHours += 7; return Next(300); }).FirstOrDefault(c => c is { Topic: >= Topic.PastLost and <= Topic.OursDown });
    Check(old is { Topic: Topic.PastLost or Topic.OursLost } && !old.Text.Contains('{'), "an old story comes up in a quiet moment");
    // The same world with and without anyone speaking.
    byte[] Run(bool on)
    {
        var b = new Population(_ => { });
        using var w = Make(b);
        var c = Enumerable.Range(1, 6).Select(Patient).ToArray();
        c[0].IsPlayer = true;
        foreach (var x in c) w.Characters.Spawn(default, x, 0);
        w.TellReady(false);
        Population.Speaking = on;
        w.RunTicks(30);
        c[2].Medical!.Parts[0].Limb = LimbState.Stump;
        w.RunTicks(600);
        return [.. BitConverter.GetBytes(w.StateHash()), .. Save(b)];
    }
    Check(Run(true).AsSpan().SequenceEqual(Run(false)), "speaking changes neither the world nor the stories");
    Population.Speaking = false;
}

static World MakeOne(ITickSystem s) => Make(s);
// A full book, then people leave the world and new ones arrive.
static void Release()
{
    var book = new Population(_ => { });
    using var world = Make(book);
    var cold = Enumerable.Range(1, 1000).Select(Patient).ToArray();
    for (int i = 0; i < 10; i++) cold[i].IsPlayer = true;
    var who = cold.Select(c => world.Characters.Spawn(default, c, 0)).ToArray();
    world.TellReady(false);
    world.RunTicks(120);
    // Number 500 loses an arm and stays eventful. Everyone leaves except numbers 900 and up.
    cold[500].Medical!.Parts[0].Limb = LimbState.Stump;
    world.RunTicks(3);
    ulong scarred = cold[500].LastingId.Value, plain = cold[20].LastingId.Value, mine = cold[3].LastingId.Value, near = cold[950].LastingId.Value;
    for (int i = 0; i < 900; i++) world.Characters.Remove(who[i]);
    world.RunTicks(2);
    // Someone the save never heard of: made during play, no saved record at all.
    var born = Enumerable.Range(1, 64).Select(n => { var c = Patient(9000 + n); c.Save = null; c.Name = "Born " + n; return c; }).ToArray();
    foreach (var c in born) world.Characters.Spawn(default, c, world.Tick);
    world.RunTicks(30);
    Check(born.All(c => book.StateOf(c.LastingId.Value).Sequence == 1) && book.Identities == 1000 && book.Evicted == 64 && book.Refused == 0,
        "a full book makes room, people made during play are followed");
    Check(book.TryRead(plain, out var gone) && gone == null && book.StateOf(mine).Sequence == 1 && book.StateOf(near).Sequence == 1,
        "the uneventful leave first, never your own people or anyone present");
    Check(book.TryRead(scarred, out var kept) && kept is { Events.Count: 2 }, "a person with a story keeps it");
    var next = Enumerable.Range(1, 8).Select(n => Patient(9500 + n)).ToArray();
    foreach (var c in next) world.Characters.Spawn(default, c, world.Tick);
    world.RunTicks(30);
    Check(next.All(c => c.LastingId.IsNone) && book.Refused == 0, "at most one sweep per game hour, newcomers wait their turn");
    world.RunTicks(3400);
    Check(next.All(c => book.StateOf(c.LastingId.Value).Sequence == 1), "waiting newcomers get their place");
    var saved = Save(book);
    Check(Load(saved) is { Blocked: false } copy && copy.Identities == book.Identities, "a book with released places reloads");
    // The same person comes back and starts again.
    var again = world.Characters.Spawn(default, cold[20], world.Tick);
    world.RunTicks(3400);
    Check(book.StateOf(plain).Sequence == 1 && !book.Suspended && book.Gaps == 0, "a released person can return");
    // Arrive, leave and be released to make room, all before the arrival is compared.
    foreach (int n in Enumerable.Range(1, 200)) world.Characters.Spawn(default, Patient(9600 + n), world.Tick);
    world.RunTicks(30);
    var visitors = Enumerable.Range(74, 800).Where(n => n != 500).Select(n => cold[n]).Where(c => book.TryRead(c.LastingId.Value, out var s) && s != null).ToArray();
    long released = book.Evicted;
    var visits = visitors.Take(80).Select(c => (c, id: world.Characters.Spawn(default, c, world.Tick))).ToArray();
    for (int tick = 0; tick < 3600 && book.Evicted == released; tick++)
    {
        foreach (var (c, id) in visits)
        {
            book.Loaded(world, new(world.Tick, id));
            book.Removed(world, new(world.Tick, id, c.RecordId, c.Faction, -1, false));
        }
        world.RunTicks(1);
    }
    world.RunTicks(30);
    Check(visits.Length == 80 && book.Evicted > released && !book.Suspended && !book.Blocked && Load(Save(book)).Identities == book.Identities,
        "someone released in the moment they pass by breaks nothing");
}

static void Recovery()
{
    var book = new Population(_ => { });
    using var world = Make(book);
    var cold = Enumerable.Range(1, 40).Select(Patient).ToArray();
    foreach (var c in cold) world.Characters.Spawn(default, c, 0);
    world.TellReady(false);
    world.RunTicks(10);
    cold[0].Medical!.Parts[0].Limb = LimbState.Stump;
    world.RunTicks(3);
    Save(book);
    cold[1].Medical!.Parts[0].Limb = LimbState.Stump;
    var late = Patient(777);
    world.Characters.Spawn(default, late, world.Tick);
    world.RunTicks(3);
    var whole = Save(book);
    ulong a = cold[0].LastingId.Value, b = cold[1].LastingId.Value;
    Check(Load(whole) is { Recovered: false } fine && fine.StateOf(b).Losses == 1, "an undamaged save uses its newest stories");
    int notes = 0;
    foreach (var torn in new[] { whole[..^40], Flip(whole, whole.Length - 20) })
    {
        var back = Load(torn, m => { if (m.Contains("damaged")) notes++; });
        Check(back is { Blocked: false, Recovered: true } && back.StateOf(a).Losses == 1 && back.StateOf(b).Losses == 0, "torn newest stories fall back to the save before");
        back.Ready(world, true);
        for (int slot = 0; slot < world.Characters.HighWater; slot++) back.Loaded(world, new(world.Tick, world.Characters.IdOf(slot)));
        for (int n = 0; n < 5; n++) { world.GameHours += 2 / 3600.0; back.Inputs(world, []); back.SlowWorld(world); }
        Check(back.StateOf(late.LastingId.Value).Sequence == 1 && !back.Suspended && Load(Save(back)) is { Blocked: false, Recovered: false },
            "recovered stories continue and save cleanly");
    }
    Check(notes == 2, "recovery is reported once per load");
    // Every byte, one at a time: never a crash, and never a silent change.
    int opened = 0;
    for (int i = 0; i < whole.Length; i++)
    {
        var p = Load(Flip(whole, i));
        if (p.Blocked) { if (!Save(p).SequenceEqual(Flip(whole, i))) throw new Exception("damaged entry changed at " + i); }
        else { opened++; if (!p.Recovered && p.StateOf(b).Losses != 1) throw new Exception("silent change at " + i); }
    }
    Check(opened > 0 && opened < whole.Length, $"{whole.Length} single-byte faults, each kept or recovered");
    foreach (var old in new[] { "NEM1", "NEM2", "NEM7" })
        Check(Load([.. System.Text.Encoding.ASCII.GetBytes(old), .. new byte[90]]) is { Blocked: false, Identities: 0 }, old + " test saves start new stories");
    var stuck = Load(Flip(whole, 30));
    using var second = Make(stuck);
    foreach (var c in Enumerable.Range(1, 5).Select(Patient)) second.Characters.Spawn(default, c, 0);
    second.TellReady(false);
    second.RunTicks(5);
    Check(stuck.Blocked && stuck.Identities == 0, "unreadable stories block recording");
    stuck.RequestStartOver();
    second.RunTicks(5);
    Check(!stuck.Blocked && stuck.Identities == 5, "starting over follows the people already there");
    stuck.RequestStartOver();
    second.RunTicks(5);
    Check(stuck.Identities == 5, "starting over does nothing to readable stories");
}
static byte[] Flip(byte[] data, int at) { var copy = data.ToArray(); copy[at] ^= 0x40; return copy; }

static void Telling()
{
    var book = new Population(_ => { }, f => f == 3 ? ("west", "Western Hive") : null);
    using var world = MakeOne(book);
    world.GameHours = 24 * 12 + 14;
    var person = Patient(1);
    person.Name = "Beep";
    var who = world.Characters.Spawn(default, person, 0);
    world.TellReady(false);
    world.RunTicks(3);
    ulong id = person.LastingId.Value;
    Story Read() { if (!book.TryRead(id, out var s) || s == null) throw new Exception("no story"); return s; }
    Check(Read() is { Name: "Beep", Now: "Alive", Events: [{ Text: "The story begins", When: "Day 12, 14:00" }] }, "a story opens with the game's own day and hour");
    person.Medical!.Parts[0].Limb = LimbState.Stump;
    world.RunTicks(3);
    book.HeldStateChanged(world, new(world.Tick, who, HeldState.None, HeldState.Imprisoned, ""));
    world.GameHours += 5;
    book.Inputs(world, []);
    book.HeldStateChanged(world, new(world.Tick, who, HeldState.Imprisoned, HeldState.None, ""));
    book.FactionChanged(world, new(world.Tick, who, 9, 3));
    book.FactionChanged(world, new(world.Tick, who, 3, 8));
    book.FactionChanged(world, new(world.Tick, who, 8, world.Player.Faction));
    world.RunTicks(2);
    var texts = Read().Events.Select(e => e.Text).ToArray();
    Check(texts is ["Joined your squad", "Joined Western Hive", "Imprisoned for 5 hours", "Lost a limb (arm)", "The story begins"], "events read newest first: " + string.Join(" | ", texts));
    Check(LifeStories.Read(id)?.Name == "Beep" && LifeStories.Read(12345) == null && LifeStories.Available, "other mods can read a story");
    var kept = Load(Save(book));
    Check(kept.TryRead(id, out var reread) && reread!.Events.Select(e => e.Text).SequenceEqual(texts) && reread is { Name: "Beep", Now: "Not nearby" }, "names, factions and dates survive a reload");
    // Forty knockouts push the injury out of the recent window. It must still be told.
    for (int n = 0; n < 40; n++)
    {
        world.GameHours += 1;
        book.Inputs(world, []);
        book.KnockoutChanged(world, new(world.Tick, who, true, 1, false));
        book.KnockoutChanged(world, new(world.Tick, who, false, 1, false));
    }
    world.RunTicks(3);
    var longer = Read();
    Check(longer.Events[^1] is { Text: "Lost a limb (arm)", When: null } && longer.Untold > 0 && longer.Events[0].Text.StartsWith("Knocked out for"), "an old injury is never forgotten");
    Check(book.TryRecent(10, out var news) && news.All(n => n.Event.Text != "Knocked out"), "latest list leaves knockouts out");
    Check(StoryWindow.Page(longer, null).Contains("Beep\nAlive"), "window text");
    // The window reads while the simulation runs.
    bool stop = false; long reads = 0; Exception? fault = null;
    var reader = new Thread(() => { try { while (!Volatile.Read(ref stop)) { if (book.TryRead(id, out _)) reads++; book.TryRecent(60, out _); } } catch (Exception e) { fault = e; } });
    reader.Start();
    for (int n = 0; n < 4000; n++) { person.Medical!.Parts[0].Limb = n % 2 == 0 ? LimbState.Replaced : LimbState.Stump; world.RunTicks(1); }
    Volatile.Write(ref stop, true);
    reader.Join();
    Check(fault == null && reads > 0, "reading a story never disturbs the simulation");
}

// 1,000 tracked people in the engine's own tick loop, paired with the same world without NEMORA.
static void Perf()
{
    var deltas = new List<(double P50, double P95, double P99, double Bytes, double SaveMs, double LoadMs, int Size)>();
    for (int round = 0; round < 5; round++)
    {
        var got = new Dictionary<bool, (double P50, double P95, double P99, long Bytes)>();
        double save = 0, load = 0; int size = 0;
        foreach (bool on in round % 2 == 0 ? new[] { false, true } : new[] { true, false })
        {
            var system = new Population(_ => { });
            using var world = on ? Make(system) : Make();
            var cold = Enumerable.Range(1, 1000).Select(Patient).ToArray();
            foreach (var c in cold) world.Characters.Spawn(default, c, 0);
            world.TellReady(false);
            world.RunTicks(1500);
            var times = new long[6000];
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            for (int t = 0; t < times.Length; t++)
            {
                // Ten people change every tick, for 60 changes each: far busier than play.
                for (int i = t % 100; i < 1000; i += 100)
                    cold[i].Medical!.Parts[0].Limb = t / 100 % 2 == 0 ? LimbState.Stump : LimbState.Replaced;
                long start = Stopwatch.GetTimestamp();
                world.RunTicks(1);
                times[t] = Stopwatch.GetTimestamp() - start;
            }
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            Array.Sort(times);
            double P(int n) => times[n] * 1000.0 / Stopwatch.Frequency;
            got[on] = (P(2999), P(5699), P(5939), bytes);
            if (!on) continue;
            world.RunTicks(5);
            if (cold.Any(c => system.StateOf(c.LastingId.Value).Sequence != 61) || system.Suspended || system.Gaps != 0 || system.Identities != 1000)
                throw new Exception("lost change");
            var clock = Stopwatch.StartNew();
            var data = Save(system);
            save = clock.Elapsed.TotalMilliseconds;
            size = data.Length;
            clock.Restart();
            if (Load(data).Blocked) throw new Exception("reload");
            load = clock.Elapsed.TotalMilliseconds;
        }
        var (a, b) = (got[false], got[true]);
        deltas.Add((b.P50 - a.P50, b.P95 - a.P95, b.P99 - a.P99, (b.Bytes - a.Bytes) / 6000.0, save, load, size));
        Console.WriteLine($"PERF {round} absent p50={a.P50:F4} p95={a.P95:F4} p99={a.P99:F4} tracked p50={b.P50:F4} p95={b.P95:F4} p99={b.P99:F4} bytes/tick={(b.Bytes - a.Bytes) / 6000.0:F0} save_ms={save:F1} load_ms={load:F1} entry={size}");
    }
    double Median(Func<(double P50, double P95, double P99, double Bytes, double SaveMs, double LoadMs, int Size), double> f) => deltas.Select(f).Order().ElementAt(2);
    double p95 = Median(d => d.P95), p99 = Median(d => d.P99);
    Console.WriteLine($"MEDIAN added p95={p95:F4} ms p99={p99:F4} ms save={Median(d => d.SaveMs):F1} ms load={Median(d => d.LoadMs):F1} ms");
    Check(p95 <= 0.5 && p99 <= 1, "1,000 tracked people within the 0.5 ms p95 and 1 ms p99 tick budget");
}
