using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using Meitou.Content;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Data.Save;
using Meitou.Data.Ui;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Saving;
using Nemora;

// Each group is its own process: LifeTests [life|save|scenes|window|perf], or --verify-entry <file>.
if (args is ["--verify-entry", var file])
{
    using var reader = new BinaryReader(File.OpenRead(file));
    if (!reader.ReadBytes(4).AsSpan().SequenceEqual("MTMD"u8) || reader.ReadInt32() != 1 || reader.ReadInt32() != 1 || reader.ReadString() != "chronicle") throw new InvalidDataException();
    int length = reader.ReadInt32();
    if (length != reader.BaseStream.Length - reader.BaseStream.Position) throw new InvalidDataException();
    var b = new Book();
    b.Read(reader.ReadBytes(length));
    if (b.Blocked || b.Recovered) throw new InvalidDataException("blocked");
    Console.WriteLine($"ENTRY people={b.People.Count} gone={b.People.Values.Count(p => p.Gone)} deeds={b.People.Values.Sum(p => p.Life.Count)} accounts={b.People.Values.Sum(p => p.Saw.Count)} ties={b.People.Values.Sum(p => p.Bonds.Count)} bytes={length}");
    if (Environment.GetEnvironmentVariable("SHOW") is { } show)
        foreach (var p in b.People.Values.OrderByDescending(p => p.Life.Count).Take(int.Parse(show))) Console.WriteLine($"{p.Name} [{p.Side}] {(Voice)p.Voice}: {string.Join(" | ", p.Life.Select(Tell.Say))}");
    return;
}
switch (args.FirstOrDefault())
{
    case "life": T.Life(); break;
    case "save": T.Saving(); break;
    case "scenes": T.Scenes(); break;
    case "window": T.Window(); break;
    case "perf": T.Perf(1); break;
    case "storm": T.Perf(10); break;
    default: T.Life(); T.Saving(); T.Scenes(); T.Window(); break;
}

sealed class Land : Realm
{
    public readonly Dictionary<int, (string, string)> Sides = new() { [3] = ("west", "Western Hive"), [4] = ("dust", "Dust Bandits"), [5] = ("16855-gamedata.base", "Cannibal Hunters"), [6] = ("518-gamedata.base", "Cannibals"), [8] = ("tech", "Tech Hunters") };
    public readonly HashSet<int> Enemies = [4, 6];
    public override string? Kind(string record) => record == "dust" ? "Dust Bandit" : null;
    public override (string Id, string Name)? Side(int f) => Sides.TryGetValue(f, out var s) ? s : null;
    public override string? Town(Vector3 at) => at.X > 9000 ? "Squin" : null;
    public override string? Close(Vector3 at) => at.X > 5000 ? "Squin" : at.X > 3000 ? "Stack" : null;
    public override bool Hostile(World world, int faction) => Enemies.Contains(faction);
}

// A small world with people in it.
sealed class Set : IDisposable
{
    public readonly Land Land = new();
    public readonly Chronicle Book;
    public readonly World World;
    static int serial;
    public Set(double hour = 24 * 12 + 14, byte[]? from = null)
    {
        Book = new Chronicle(_ => { }, Land);
        if (from != null) Book.Read(new MemoryStream(from));
        World = new World(new WorldSettings { Seed = 7, Threads = 1, PublishSnapshots = false }, new OpenGroundWalkability((x, z) => 0), [Book]) { GameHours = hour };
        World.TellReady(from != null);
    }
    public static CharacterCold Man(string name, int faction = 3, bool mine = false)
    {
        var source = new SaveCharacter(new SavePlatoon(new FcsRecord(), null), new FcsInstance { Target = "test" }) { GameState = new FcsRecord(), Handle = new Hand(1, 2, 3, 4, ++serial) };
        HealthPart Part(string id, string part, BodyPartType type) => new(new BodyPartTemplate { StringId = id, Name = part, Type = type }, 1, 100) { Flesh = 100 };
        return new CharacterCold { Name = name, Faction = faction, IsPlayer = mine, Save = new SavedCharacterLink { Source = source, PlatoonName = "Synthetic", Slot = serial },
            Medical = new MedicalState([Part("a", "Left Arm", BodyPartType.Arm), Part("b", "Right Leg", BodyPartType.Leg)]) };
    }
    public (CharacterId Id, CharacterCold Cold) Add(string name, float x = 0, float z = 0, int faction = 3, bool mine = false) { var c = Man(name, faction, mine); return (Put(c, x, z), c); }
    public CharacterId Put(CharacterCold c, float x = 0, float z = 0)
    {
        var id = World.Characters.Spawn(new CharacterHot { Position = new(x, 0, z) }, c, World.Tick);
        World.RunTicks(3);
        return id;
    }
    public void Pass(double hours) { World.GameHours += hours; World.RunTicks(2); }
    public Person P(CharacterCold c) => Book.Book.People[c.LastingId.Value];
    public string[] Told(CharacterCold c) => P(c).Life.Select(Tell.Say).ToArray();
    public void Out(CharacterCold c, bool on) => typeof(MedicalState).GetProperty("Unconscious")!.SetMethod!.Invoke(c.Medical, [on]);
    public void Down(CharacterId id, CharacterCold c, bool on) { Out(c, on); Book.KnockoutChanged(World, new(World.Tick, id, on, 1, false)); }
    public void Lose(CharacterId id, CharacterCold c, int part, CharacterId by = default, LimbCause how = LimbCause.Blow)
    {
        var before = c.Medical!.Parts[part].Limb;
        c.Medical.Parts[part].Limb = LimbState.Stump;
        Book.LimbChanged(World, new LimbChange(World.Tick, id, part, c.Medical.Parts[part].Template.Name, before, LimbState.Stump) { Cause = how, By = by });
    }
    public void Kill(CharacterId id, CharacterCold c, CharacterId by = default)
    {
        Book.Died(World, new CharacterDeath(World.Tick, id, "", c.Faction, 0, DeathCause.VitalPart, DeathSite.Melee, by, 0));
        c.DiedTick = World.Tick;
    }
    public byte[] Bytes() { using var m = new MemoryStream(); Book.Write(m); return m.ToArray(); }
    // The next scene, shown at once.
    public Scene? Next(int ticks = 400, bool show = true)
    {
        for (int i = 0; i < ticks; i++)
        {
            World.RunTicks(1);
            if (Chronicle.Next is not { } s) continue;
            if (show) { Chronicle.Shown(s); World.RunTicks(30); }
            return s;
        }
        return null;
    }
    public Scene? Until(Func<Scene, bool> want, int tries = 60, double hours = 0) { for (int i = 0; i < tries; i++) { if (hours > 0) Pass(hours); if (Next(120) is { } s && want(s)) return s; } return null; }
    public void Dispose() => World.Dispose();
}

static class T
{
    static void Check(bool ok, string label, object? got = null)
    {
        if (!ok) throw new Exception(label + (got == null ? "" : "\n  got: " + (got is IEnumerable<string> l ? string.Join(" | ", l) : got)));
        Console.WriteLine("PASS " + label);
    }

    public static void Life()
    {
        using (var s = new Set())
        {
            var (id, c) = s.Add("Beep", 9500);
            Check(s.Told(c) is ["First met in Squin."], "a story opens with where they were met", s.Told(c));
            var (bad, bandit) = s.Add("Dust Bandit", 9500, 20, 4); bandit.RecordId = "dust";
            var (nam, named) = s.Add("Ruka", 9500, 30, 4);
            s.World.RunTicks(200);
            s.Lose(id, c, 0, bad);
            Check(s.Told(c)[^1] == "Lost the left arm in Squin. A Dust Bandit did it.", "idea 2: where and by whom", s.Told(c));
            s.Lose(id, c, 1, nam);
            Check(s.Told(c)[^1] == "Lost the right leg in Squin. Ruka did it.", "idea 2: a person with a name is named", s.Told(c));
            Check(s.P(c).Life.Count == 3, "one notice, one entry: the engine's own later look adds nothing");
            s.Down(id, c, true); s.Pass(5); s.Down(id, c, false);
            Check(s.Told(c)[^1] == "Knocked out in Squin for 5 hours.", "a knockout that was watched has a length", s.Told(c));
        }
        // Bug 2: no invented lengths.
        using (var s = new Set())
        {
            var (id, c) = s.Add("Hobbs");
            s.Down(id, c, true);
            s.Pass(1);
            s.World.Characters.Remove(id);
            s.Pass(5 * 24);
            s.Out(c, false);
            s.Put(c);
            Check(s.Told(c)[^1] == "Knocked out for at least 1 hour. Nobody saw the end of it: back on their feet by day 17.", "bug 2: an end nobody saw gets no length", s.Told(c));
            var caged = Set.Man("Kang"); caged.InSomething = HeldState.Imprisoned;
            s.Put(caged);
            Check(s.Told(caged)[^1] == "Already behind bars when first met.", "bug 2: a sentence that was running already is said so", s.Told(caged));
            s.Pass(3); caged.InSomething = HeldState.None; s.World.RunTicks(200);
            Check(s.Told(caged)[^1] == "Already behind bars when first met for at least 3 hours.", "bug 2: and its length is only a minimum", s.Told(caged));
        }
        // Bug 3: what changed while away.
        using (var s = new Set())
        {
            var (id, c) = s.Add("Rane");
            s.World.Characters.Remove(id);
            s.Pass(48);
            c.Medical!.Parts[0].Limb = LimbState.Stump; c.Faction = 8; c.InSomething = HeldState.Imprisoned; c.SlaveState = 1;
            s.Put(c, 9500);
            var told = s.Told(c);
            Check(told.Contains("Some time after day 12, out of sight: lost the left arm.") && told.Contains("Some time after day 12, out of sight: joined Tech Hunters.") &&
                told.Any(t => t.StartsWith("Some time after day 12, out of sight: imprisoned")) && told.Any(t => t.StartsWith("Some time after day 12, out of sight: enslaved")), "bug 3: everything that changed out of sight is written down as such", told);
            int before = told.Length;
            s.World.RunTicks(300);
            Check(s.Told(c).Length == before, "bug 3: and only once", s.Told(c));
        }
        // Bug 9: small things go first.
        using (var s = new Set())
        {
            var (id, c) = s.Add("Molly", mine: false);
            c.IsPlayer = true; s.Book.FactionChanged(s.World, new(s.World.Tick, id, 3, s.World.Player.Faction));
            c.InSomething = HeldState.Imprisoned; s.World.RunTicks(120); s.Pass(30); c.InSomething = HeldState.None; s.World.RunTicks(120);
            s.Lose(id, c, 0);
            for (int i = 0; i < 200; i++) { s.Down(id, c, true); s.Pass(1); s.Down(id, c, false); s.Pass(1); }
            var told = s.Told(c);
            Check(told.Length == Person.Deeds && told.Any(t => t.StartsWith("Joined your squad")) && told.Any(t => t.StartsWith("Imprisoned")) && told.Any(t => t.StartsWith("Lost the left arm")) && s.P(c).Knockouts == 200,
                "bug 9: two hundred knockouts push out no arm, no prison and no day they joined", told.Take(6));
            Check(s.Book.TryRead(c.LastingId.Value, out var story) && story!.About.Contains("been knocked out 200 times") && story.Untold > 0, "bug 9: the ones left out are still counted", story?.About);
        }
        // Bug 10: too much at once stops nothing.
        using (var s = new Set())
        {
            var many = Enumerable.Range(0, 400).Select(n => s.World.Characters.Spawn(new CharacterHot { Position = new(n * 60, 0, 0) }, Set.Man("N" + n), 0)).ToArray();
            s.World.RunTicks(60);
            for (int t = 0; t < 200; t++) foreach (var id in many) s.Book.KnockoutChanged(s.World, new(s.World.Tick, id, t % 2 == 0, 1, false));
            var one = s.World.Characters.Cold(many[7].Slot)!;
            s.Lose(many[7], one, 0);
            Check(!s.Book.Blocked && s.Told(one)[^1].StartsWith("Lost the left arm") && s.P(one).Knockouts >= 100, "bug 10: 80,000 changes in one step, and the next one is still recorded");
        }
        // Idea 10: everyday events. Idea 7: accounts. Idea 8: bonds.
        using (var s = new Set())
        {
            var (id, c) = s.Add("Sadneil", 9500);
            c.SlaveState = 1; s.World.RunTicks(200); s.Pass(26); c.SlaveState = 2; s.World.RunTicks(200);
            Check(s.Told(c)[^1] == "Enslaved in Squin for 1 day. Escaped.", "idea 10: slavery and escape", s.Told(c));
            c.NpcClass = FundamentalType.Trader; s.World.RunTicks(200);
            Check(s.Told(c)[^1] == "Became a trader.", "idea 10: a new trade", s.Told(c));
            s.World.Characters.Remove(id); s.Pass(60); s.Put(c, 0);
            Check(!s.Told(c)[^1].Contains("Turned up"), "the open desert is no town to move to");
            s.Land.Sides[9] = ("x", "x");
            var move = s.Add("Tibbs", 9500); s.World.Characters.Remove(move.Id); s.Pass(60);
            var other = new Moved(); using var s2 = new Set(24 * 20, s.Bytes());
            _ = other;
        }
        using (var s = new Set())
        {
            var (vid, victim) = s.Add("Ells", 0, 0);
            var (near, a) = s.Add("Nori", 60, 0);
            var (_, b) = s.Add("Pasha", 300, 0);
            var (_, farOff) = s.Add("Quill", 1500, 0);
            var (_, asleep) = s.Add("Doze", 50, 0); s.Out(asleep, true);
            var (kid, killer) = s.Add("Vex", 10, 0, 4);
            s.Kill(vid, victim, kid);
            string A(CharacterCold c) => s.P(c).Saw.Count == 0 ? "" : Tell.Saw(s.P(c).Saw[^1], s.Book.Book.Time + 7200);
            Check(A(a) == "Ells died, 2 hours ago. It was Vex. I was close enough to be sure.", "idea 7: whoever stood close knows who did it", A(a));
            Check(A(b) == "Ells died, 2 hours ago. I was too far off to see who did it.", "idea 7: whoever stood further off does not", A(b));
            Check(s.P(farOff).Saw.Count == 0 && s.P(asleep).Saw.Count == 0, "idea 7: nobody tells what they did not see");
            Check(s.P(a).Bonds is [{ Name: "Pasha", Through: "Ells" }] && s.P(b).Bonds.Count == 1 && s.P(killer).Bonds.Count == 0, "idea 8: two who came through it share that, the killer does not");
            Check(s.Book.TryRead(a.LastingId.Value, out var story) && story!.Others.Any(o => o.Name == "Ells" && o.Why == "saw them die") && story.Others.Any(o => o.Name == "Pasha" && o.Why == "was there too"), "idea 3: the story links to them");
            var (cid, carried) = s.Add("Finch", 0, 40); s.Out(carried, true);
            s.Book.CarryChanged(s.World, new(s.World.Tick, near, cid, true));
            Check(s.Told(carried)[^1] == "Was carried off the field by Nori.", "idea 8: being carried by their own side", s.Told(carried));
            s.Book.CarryChanged(s.World, new(s.World.Tick, kid, cid, true));
            Check(!s.Told(carried)[^1].Contains("Vex"), "a kidnapping is not called help");
        }
        // Idea 1: chapters.
        using (var s = new Set())
        {
            var (id, c) = s.Add("Beep");
            c.Faction = 8; s.Book.FactionChanged(s.World, new(s.World.Tick, id, 3, 8));
            c.IsPlayer = true; s.Book.FactionChanged(s.World, new(s.World.Tick, id, 8, s.World.Player.Faction));
            s.Kill(id, c);
            s.Book.TryRead(c.LastingId.Value, out var story);
            Check(story!.Chapters.Select(x => x.Title).SequenceEqual(["How it began", "With Tech Hunters", "In your squad", "The end"]) && story.Now == "Dead", "idea 1: chapters of a life", story.Chapters.Select(x => x.Title));
            Check(LifeStories.Version == 2 && LifeStories.Read(story.Id)?.Name == "Beep" && LifeStories.Read(12345) == null && LifeStories.People().Count == 1, "other mods can read stories");
        }
    }
    sealed class Moved;

    public static void Saving()
    {
        byte[] raw;
        using (var s = new Set())
        {
            var (id, c) = s.Add("Beep", 9500);
            var (k, _) = s.Add("Vex", 9500, 10, 4);
            s.Add("Nori", 9500, 20);
            s.Lose(id, c, 0, k);
            s.Kill(id, c, k);
            Check(s.Book.Follow(c.LastingId.Value, true) == true, "following somebody");
            byte[] first = s.Bytes();
            Check(first.AsSpan().SequenceEqual(s.Bytes()), "saving twice gives the same bytes");
            s.World.RunTicks(2); s.Pass(1);
            raw = s.Bytes();
            var b = new Book(); b.Read(raw);
            Check(!b.Blocked && b.People.Count == 3 && b.Write().AsSpan().SequenceEqual(raw), "a round trip changes nothing");
            string All(Book x) => string.Join("\n", x.People.Values.Select(p => $"{p.Id}{p.Name}{p.Side}{p.Pinned}{p.Voice}{p.SeenAt}{p.MetAt}{p.Dead}{Convert.ToHexString(p.Limbs)}{string.Join(";", p.Life)}{string.Join(";", p.Saw)}{string.Join(";", p.Bonds)}"));
            Check(All(b) == All(s.Book.Book), "every part of a life is kept");
            var torn = raw.ToArray(); torn[^5] ^= 0x40;
            b.Read(torn);
            Check(!b.Blocked && b.Recovered && b.People.Count == 3, "a damaged newest half falls back to the save before it");
            b.Read(raw[..^20]);
            Check(!b.Blocked && b.Recovered, "a cut-off save falls back too");
        }
        foreach (var (bad, label) in new[] { (new byte[] { 1, 2, 3, 4, 5 }, "garbage"), (raw[..9], "a stump of a save"), ("NEM9\x02rest"u8.ToArray(), "a newer version") })
        {
            var logs = new List<string>();
            var book = new Chronicle(logs.Add);
            book.Read(new MemoryStream(bad));
            using var m = new MemoryStream(); book.Write(m);
            Check(book.Blocked && m.ToArray().AsSpan().SequenceEqual(bad) && logs.Count == 1, $"{label} is kept byte for byte");
        }
        {
            var logs = new List<string>();
            var book = new Chronicle(logs.Add);
            book.Read(new MemoryStream([.. "NEM8"u8, .. new byte[500]]));
            Check(!book.Blocked && book.Book.People.Count == 0 && logs is [var l] && l.Contains("NEMORA 1"), "stories of version 1 start fresh and say so");
            var rnd = new Random(5);
            for (int i = 0; i < 4000; i++) { var x = raw.ToArray(); for (int n = rnd.Next(1, 6); n > 0; n--) x[rnd.Next(x.Length)] = (byte)rnd.Next(256); new Book().Read(x); }
            Check(true, "4,000 randomly damaged saves, none crashes");
            var passive = new Record(_ => { }); passive.Read(new MemoryStream(raw));
            using var m = new MemoryStream(); passive.Write(m);
            Check(m.ToArray().AsSpan().SequenceEqual(raw), "switched off, the save keeps every byte");
        }
        // Room for newcomers.
        using (var s = new Set())
        {
            var cold = Enumerable.Range(0, 1000).Select(n => Set.Man("N" + n, mine: n < 5)).ToArray();
            var ids = cold.Select(c => s.World.Characters.Spawn(new CharacterHot { Position = new(5000, 0, 0) }, c, 0)).ToArray();
            s.World.RunTicks(120);
            s.Lose(ids[500], cold[500], 0);
            s.Book.Follow(cold[20].LastingId.Value, true);
            foreach (var id in ids[..900]) s.World.Characters.Remove(id);
            s.World.RunTicks(2);
            var born = Enumerable.Range(0, 64).Select(n => { var c = Set.Man("Born" + n); c.Save = null; return c; }).ToArray();
            foreach (var c in born) s.World.Characters.Spawn(default, c, s.World.Tick);
            s.World.RunTicks(30);
            var p = s.Book.Book.People;
            Check(born.All(c => !c.LastingId.IsNone && p.ContainsKey(c.LastingId.Value)) && p.Count == 1000 && s.Book.Evicted == 64, "a full book makes room for new people");
            Check(new[] { 1, 20, 500, 950 }.All(n => p.ContainsKey(cold[n].LastingId.Value)), "never your own, the followed, those with a story or those present");
        }
        // Same world with and without anyone speaking.
        byte[] Run(bool on)
        {
            using var s = new Set();
            var (_, mine) = s.Add("Hero", mine: true);
            var (id, c) = s.Add("A", 40); s.Add("B", 60);
            Chronicle.Speaking = on; Chronicle.Gap = 0;
            s.Lose(id, c, 0);
            for (int i = 0; i < 600; i++) { s.World.RunTicks(1); if (Chronicle.Next is { } n) Chronicle.Shown(n); }
            return [.. BitConverter.GetBytes(s.World.StateHash()), .. s.Bytes()];
        }
        Set2.Reset(); var with = Run(true); Set2.Reset(); var without = Run(false);
        Check(with.AsSpan().SequenceEqual(without), "speaking changes neither the world nor the stories");
    }
    static class Set2 { public static void Reset() => typeof(Set).GetField("serial", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, 0); }

    public static void Scenes()
    {
        Chronicle.Speaking = true; Chronicle.Gap = 0; Chronicle.Pairs = false;
        using (var s = new Set())
        {
            var (_, hero) = s.Add("Hero", mine: true);
            Check(s.Next()?.Topic is Topic.OursDay, "a quiet moment has an everyday remark");
            var (id, c) = s.Add("Beep", 100);
            s.Lose(id, c, 0);
            // Bug 1: nobody shows it for a long time. It waits, and it is not forgotten.
            var first = s.Next(400, show: false);
            Check(first is { Topic: Topic.Lost } && first.Shots[0].Name == "Beep", "whoever lost a limb speaks about it", first?.Topic);
            Thread.Sleep(60); s.World.RunTicks(500);
            Check(ReferenceEquals(Chronicle.Next, first), "bug 1: a line that was not shown yet is still waiting");
            Chronicle.Refuse(first!); s.World.RunTicks(40);
            Check(Chronicle.Next?.Topic != Topic.Lost, "bug 1: no clear view for a while: later");
            var back = s.Until(x => x.Topic == Topic.Lost, hours: .1);
            Check(back != null, "bug 1: and it comes back");
            Check(s.Until(x => x.Topic == Topic.Lost, 15, .1) == null, "told once, it is told");
            // Bug 7: what is no longer so is not said.
            var (jid, j) = s.Add("Jib", 100, 50);
            s.Lose(jid, j, 0); j.Medical!.Parts[0].Limb = LimbState.Replaced; s.World.RunTicks(3);
            var said = s.Until(x => x.Speaker == j.LastingId.Value && x.Topic is Topic.Lost or Topic.Metal, hours: .1);
            Check(said?.Topic == Topic.Metal, "bug 7: an arm that was replaced is not mourned as missing", said?.Topic);
        }
        using (var s = new Set())
        {
            s.Add("Hero", mine: true);
            var (mid, m) = s.Add("Lekko", 30, mine: true);
            while (s.Next(100) != null) { }
            s.Down(mid, m, true); s.World.RunTicks(1); s.Down(mid, m, false);
            Check(s.Until(x => x.Topic == Topic.DownOurs, 12, .1) == null, "bug 7: nobody calls for help for someone who is up again");
            s.Down(mid, m, true);
            Check(s.Until(x => x.Topic == Topic.DownOurs, 12, .05) is { } help && help.Shots[0].Name == "Hero", "and does while they are down");
        }
        // Bug 4 and 5: meeting again.
        byte[] saved;
        var beep = Set.Man("Beep");
        using (var s = new Set())
        {
            s.Add("Hero", mine: true);
            var id = s.Put(beep, 100);
            s.Lose(id, beep, 0);
            s.Until(x => x.Topic == Topic.Lost, hours: .1);
            s.World.Characters.Remove(id); s.Pass(48); s.Put(beep, 100);
            var again = s.Until(x => x.Topic.ToString().StartsWith("Again"), hours: .1);
            Check(again?.Topic == Topic.Again, "bug 4: an arm that was gone the last time is no news", again?.Topic);
            Check(s.Until(x => x.Topic.ToString().StartsWith("Again"), 10, .1) == null, "bug 4: said once for one meeting");
            var id2 = s.Book.TryWho(beep.LastingId.Value)!.Value;
            s.World.Characters.Remove(id2); s.Pass(48); beep.Medical!.Parts[1].Limb = LimbState.Stump; s.Put(beep, 100);
            var lost = s.Until(x => x.Topic.ToString().StartsWith("Again"), hours: .1);
            Check(lost?.Topic == Topic.AgainLost, "bug 4: a leg lost in between is", lost?.Topic);
            s.World.Characters.Remove(s.Book.TryWho(beep.LastingId.Value)!.Value); s.Pass(1);
            saved = s.Bytes();
        }
        using (var s = new Set(24 * 30, saved))
        {
            s.Add("Hero", mine: true);
            var p = s.Book.Book.People.Values.Single(x => x.Name == "Beep");
            Check(p.SeenAt > 0 && p.SeenAt < 24 * 20 * 3600, "bug 5: when they were last seen is in the save");
        }
        // Bug 6: how it went.
        foreach (var (label, beaten, enemyStays, hurt, want) in new[] {
            ("beaten enemies, nobody hurt: won", true, false, false, (Topic?)Topic.Won), ("beaten enemies, someone bleeding: hurt", true, false, true, Topic.Hurt),
            ("an enemy still standing: no victory", true, true, false, null), ("nobody beaten: no victory", false, false, false, null) })
        {
            using var s = new Set();
            var (_, hero) = s.Add("Hero", mine: true);
            var (eid, e) = s.Add("Vex", 60, 0, 4);
            var (_, e2) = s.Add("Rag", 2600, 0, 4);
            hero.InCombat = true; s.World.RunTicks(60);
            for (int i = 0; i < 4; i++) s.Pass(.02);
            if (beaten) s.Down(eid, e, true);
            if (enemyStays) s.Add("Zed", 90, 0, 4);
            if (hurt) hero.Medical!.Parts[0].Flesh = 40;
            s.World.RunTicks(60); hero.InCombat = false;
            var got = s.Until(x => x.Topic is Topic.Won or Topic.Hurt or Topic.Escaped, 12, .05);
            // Without anybody beaten and enemies gone the squad may only say that it got away, never that it won.
            Check(want == null ? got == null || got.Topic == Topic.Escaped : got?.Topic == want, "bug 6: " + label, got?.Topic);
        }
        using (var s = new Set())
        {
            var (hid, hero) = s.Add("Hero", mine: true);
            s.Add("Vex", 60, 0, 4);
            hero.InCombat = true; s.World.RunTicks(60); for (int i = 0; i < 4; i++) s.Pass(.02);
            hero.Fleeing = true; s.World.RunTicks(60); hero.InCombat = false;
            Check(s.Until(x => x.Topic is Topic.Won or Topic.Hurt or Topic.Escaped, 12, .05)?.Topic == Topic.Escaped, "bug 6: running away is running away");
        }
        // Bug 8: who may speak.
        using (var s = new Set())
        {
            s.Add("Hero", mine: true);
            var names = new HashSet<string>();
            s.Add("Hunter", 50, 0, 5); s.Add("Eater", 50, 30, 6); s.Add("Vex", 50, 60, 4);
            s.Until(x => { names.Add(x.Shots[0].Name); return false; }, 60, 4);
            Check(names.Contains("Hunter") && !names.Contains("Eater") && !names.Contains("Vex"), "bug 8: Cannibal Hunters speak; cannibals and enemies on their feet do not", names);
        }
        // Idea 4: following.
        using (var s = new Set())
        {
            s.Add("Hero", mine: true);
            var (id, c) = s.Add("Quiet", 100);
            s.Book.Follow(c.LastingId.Value, true);
            s.World.Characters.Remove(id); s.Pass(48); while (Chronicle.Notices.TryDequeue(out _)) { }
            s.Put(c, 100);
            Check(Chronicle.Notices.TryDequeue(out var note) && note == "Quiet is near. Last seen 2 days ago.", "idea 4: a notice when they are near", note);
            Check(s.Until(x => x.Topic == Topic.Again && x.Shots[0].Name == "Quiet", hours: .1) != null, "idea 4: and a scene, even for someone nothing has happened to");
            foreach (int n in Enumerable.Range(0, 30)) s.Add("F" + n);
            Check(s.Book.Book.People.Values.Count(p => s.Book.Follow(p.Id, true) == true) == Book.Pins, "at most 24 are followed");
        }
        // Idea 5: two people. Idea 6: a steady voice. Idea 9: closing scene. Idea 7: asking.
        Chronicle.Pairs = true;
        using (var s = new Set())
        {
            s.Add("Hero", mine: true);
            var (aid, a) = s.Add("Nori", 100); var (bid, b) = s.Add("Pasha", 130);
            var two = s.Until(x => x.Topic == Topic.Talk && x.Shots.Length >= 2 && x.Shots[0].Name != "Hero", 80, 4);
            Check(two != null && two.Shots[0].Who != two.Shots[1].Who, "idea 5: two people talk to each other", two?.Shots.Select(x => $"{x.Name}: {x.Text}"));
            var (vid, v) = s.Add("Ells", 110, 20); s.Kill(vid, v);
            var shared = s.Until(x => x.Topic == Topic.Talk && x.Shots[0].Text.Contains("Ells"), 80, 4);
            Check(shared != null, "idea 8: the two who saw it talk about it later", shared?.Shots.Select(x => $"{x.Name}: {x.Text}"));
            Check(s.Until(x => x.Topic == Topic.Tie, 80, 4) != null, "idea 8: and mention each other");
            s.World.RunTicks(130);
            var ask = s.Book.Ask(a.LastingId.Value);
            Check(ask is { Length: 3 } && ask[1].Text.StartsWith("Ells died"), "idea 7: asked, they tell it", ask?.Select(x => x.Text));
            var voices = new Dictionary<string, HashSet<Voice>>();
            s.Until(x => { foreach (var line in x.Said) if (x.Topic != Topic.Talk) (voices.TryGetValue(x.Shots[0].Name, out var set) ? set : voices[x.Shots[0].Name] = new()).Add(Lines.Of(line)); return false; }, 60, 4);
            Check(voices.Count >= 2 && voices.Values.All(x => x.Count == 1), "idea 6: one voice each, for life", voices.Select(x => $"{x.Key}={string.Join(",", x.Value)}"));
        }
        using (var s = new Set())
        {
            s.Add("Hero", mine: true);
            var (id, c) = s.Add("Molly", 60, mine: true);
            s.Lose(id, c, 0); s.Pass(2); s.Kill(id, c);
            var end = s.Until(x => x.Topic == Topic.Closing, hours: .05);
            Check(end is { Shots.Length: 3 } && end.Shots[0].Text.StartsWith("First met on day 12. Died") && end.Shots[1].Text.Contains("lost the left arm") && end.Shots[2].Name == "Hero", "idea 9: a closing scene", end?.Shots.Select(x => $"{x.Name}: {x.Text}"));
            Check(s.Until(x => x.Topic == Topic.Closing, 10, .1) == null, "idea 9: only once");
        }
        using (var s = new Set())
        {
            var (_, hero) = s.Add("Hero", mine: true);
            var (id, c) = s.Add("Beep", 100); s.Lose(id, c, 0);
            hero.InCombat = true;
            Check(s.Next(500) == null && Chronicle.Fighting, "never during a fight");
            Chronicle.Speaking = false; hero.InCombat = false;
            Check(s.Next(500) == null, "switched off, nobody speaks");
        }
        // Every line can be said, and every person can say something about everything.
        foreach (var (topic, lines) in Lines.All)
            for (int v = 0; v < Lines.Voices; v++)
                if (lines.Count(l => (int)Lines.Of(l) == v) < 2) throw new Exception($"{topic} has too few lines for voice {v}");
        string[] all = [.. Lines.All.Values.SelectMany(x => x).Select(l => l[1..]), .. Lines.Talks.SelectMany(t => new[] { t.First, t.Grim, t.Dry, t.Proud, t.Soft, t.Wary, t.Last ?? "x" }), .. Lines.Opens.Concat(Lines.Ends).Select(l => l[1..])];
        Check(all.All(l => !l.Contains('—') && l.Length < 170 && !l.Contains("  ")) && Lines.All.Values.All(x => x.Distinct().Count() == x.Length), $"{all.Length} lines, no repeats, five voices for every subject");
        var share = Enumerable.Range(1, 5000).GroupBy(n => Lines.VoiceFor((ulong)n, 0, false)).Select(g => g.Count()).ToArray();
        Check(share.Length == 5 && share.Min() > 700, "all five voices are about", string.Join(",", share));
    }

    public static void Window()
    {
        var layout = MyGuiReader.ParseLayout(StoryWindow.Layout());
        Check(layout != null, "the window layout reads");
        using var s = new Set();
        s.Add("Hero", mine: true);
        var (id, c) = s.Add("Beep Two", 60); s.Lose(id, c, 0);
        s.Add("Ruka", 80, 0, 8);
        s.Book.TryPeople(out var all);
        string[] Find(int filter, string text) => StoryWindow.Rows(all, filter, text, out _).Select(r => r.Caption).ToArray();
        Check(Find(0, "").Length == 3 && Find(0, "beep").Length == 1 && Find(0, "tech ruk").Length == 1 && Find(2, "").Length == 1 && Find(4, "").Length == 0, "idea 3: search by name and side, and filters");
        s.Book.TryRead(c.LastingId.Value, out var story);
        Check(StoryWindow.Page(story!).Contains("How it began") && StoryWindow.Page(story!).Contains("Lost the left arm."), "idea 1: the page", StoryWindow.Page(story!));
        Check(StoryWindow.Trouble(null).Contains("Turn on") && StoryWindow.Trouble(s.Book) == "", "the window says when it cannot show anything");
        // The window reads while the world runs.
        bool stop = false; long reads = 0; Exception? fault = null;
        var reader = new Thread(() => { try { while (!Volatile.Read(ref stop)) { if (s.Book.TryRead(c.LastingId.Value, out _)) reads++; s.Book.TryRecent(60, out _); s.Book.TryPeople(out _); s.Book.Follow(c.LastingId.Value, reads % 2 == 0); } } catch (Exception e) { fault = e; } });
        reader.Start();
        for (int n = 0; n < 3000; n++) { c.Medical!.Parts[0].Limb = n % 2 == 0 ? LimbState.Replaced : LimbState.Stump; s.World.RunTicks(1); }
        Volatile.Write(ref stop, true); reader.Join();
        Check(fault == null && reads > 0, "reading never disturbs the world");
    }

    // 1,000 people in the engine's own loop, beside the same world without NEMORA.
    // changes: how many of them lose or regain an arm in every step. One is 60 a second, far beyond any battle. Ten is only looked at.
    public static void Perf(int changes)
    {
        var got = new List<(double P95, double P99, double Save, double Load, int Size)>();
        for (int round = 0; round < 3; round++)
        {
            var times = new Dictionary<bool, double[]>();
            double save = 0, load = 0; int size = 0;
            foreach (bool on in round % 2 == 0 ? new[] { false, true } : new[] { true, false })
            {
                var book = new Chronicle(_ => { }, new Land());
                Chronicle.Speaking = on; Chronicle.Gap = 20000;   // the shortest a player can choose
                using var world = new World(new WorldSettings { Seed = 7, Threads = 1, PublishSnapshots = false }, new OpenGroundWalkability((x, z) => 0), on ? [book] : []);
                var cold = Enumerable.Range(0, 1000).Select(n => Set.Man("N" + n, mine: n < 30)).ToArray();
                for (int n = 0; n < 1000; n++) world.Characters.Spawn(new CharacterHot { Position = new(n % 40 * 30, 0, n / 40 * 30) }, cold[n], 0);
                world.TellReady(false);
                world.RunTicks(1000);
                var t = new double[3000];
                for (int i = 0; i < t.Length; i++)
                {
                    for (int n = i % (1000 / changes); n < 1000; n += 1000 / changes) cold[n].Medical!.Parts[0].Limb = i / (1000 / changes) % 2 == 0 ? LimbState.Stump : LimbState.Replaced;
                    long start = Stopwatch.GetTimestamp();
                    world.RunTicks(1);
                    t[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    if (Chronicle.Next is { } x) Chronicle.Shown(x);
                }
                Array.Sort(t);
                times[on] = t;
                if (!on) continue;
                using var m = new MemoryStream();
                var clock = Stopwatch.StartNew(); book.Write(m); save = clock.Elapsed.TotalMilliseconds; size = (int)m.Length;
                clock.Restart(); new Book().Read(m.ToArray()); load = clock.Elapsed.TotalMilliseconds;
            }
            got.Add((times[true][2849] - times[false][2849], times[true][2969] - times[false][2969], save, load, size));
            Console.WriteLine($"PERF {round} added p95={got[^1].P95:F3} p99={got[^1].P99:F3} save={save:F1} load={load:F1} bytes={size}");
        }
        double Mid(Func<(double P95, double P99, double Save, double Load, int Size), double> f) => got.Select(f).Order().ElementAt(1);
        Console.WriteLine($"MEDIAN added p95={Mid(x => x.P95):F3} ms p99={Mid(x => x.P99):F3} ms");
        if (changes == 1) Check(Mid(x => x.P95) <= .5 && Mid(x => x.P99) <= 1, "1,000 people crowded together within 0.5 ms p95 and 1 ms p99");
    }
}
