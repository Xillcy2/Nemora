using System.Collections.Concurrent;
using System.Numerics;
using Meitou.Data.Gameplay;
using Meitou.Simulation;
using Meitou.Simulation.Aggro;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Locks;

namespace Nemora;

internal sealed record Shot(CharacterId Who, string Name, string Text);
// One or more lines, one after the other. Small: only small talk, dropped as soon as something happens.
internal sealed record Scene(Shot[] Shots, Topic Topic, bool Small)
{
    internal ulong Speaker { get; init; }
    internal ulong Second { get; init; }
    internal object? Wait { get; init; }
    internal string[] Said { get; init; } = [];
    internal Deed? Past { get; init; }
}

// Chooses who speaks and what they say, from what was written down. Reads the world and changes nothing in it:
// nobody's plans, orders, relations or feelings depend on a line, on whether it was shown, or on who heard it.
public sealed partial class Chronicle
{
    internal static volatile bool Speaking, Pairs = true, Closings = true, Fighting;
    internal static volatile Scene? Next;
    static volatile Scene? shown, refused;
    static long shownAt, gap = 45000;
    internal static int Stirs;
    internal static long Gap { get => Interlocked.Read(ref gap); set => Interlocked.Exchange(ref gap, value); }
    internal static readonly ConcurrentQueue<string> Notices = new();
    // The interface showed it. Only now does it count as told.
    internal static void Shown(Scene s) { Interlocked.Exchange(ref shownAt, Environment.TickCount64); shown = s; if (ReferenceEquals(Next, s)) Next = null; }
    // There was no clear view of them for a while. It is kept for later.
    internal static void Refuse(Scene s) { refused = s; if (ReferenceEquals(Next, s)) Next = null; }

    // Times are game seconds, about seventeen to a real one at normal speed.
    const float Earshot = 450, Together = 130;
    const long Fresh = 5400, Rest = 3 * 3600, Calm = 100, Hush = 1500;
    sealed record Wait(Person P, Topic Topic, string Detail, Person? About, int Limb, long Since, long Until);
    readonly List<Wait> pending = new();
    readonly Dictionary<ulong, long> spoke = new();
    readonly Dictionary<string, int> used = new();
    readonly HashSet<(ulong, long, Kind)> told = new();
    readonly Dictionary<ulong, int> asked = new();
    readonly List<(Person P, CharacterId Who, Vector3 At)> ours = new();
    readonly HashSet<ulong> answers = new();
    readonly Random dice = new();
    long fightFrom = -1, fightLast = -1, stirred = -Hush;
    int felled;
    bool struck;
    float harm;
    Vector3 fightAt;

    void Forget()
    {
        pending.Clear(); spoke.Clear(); told.Clear(); asked.Clear(); ours.Clear(); answers.Clear();
        // After a load what happens may be told at once, small talk only a little later.
        Interlocked.Exchange(ref shownAt, Environment.TickCount64 - Gap);
        (fightFrom, fightLast, stirred, felled, struck) = (-1, -1, -Hush, 0, false);
        Fighting = false;
        (Next, shown, refused) = (null, null, null);
    }

    void Expect(Person p, Topic topic, string detail = "", long after = 0, Person? about = null, int limb = -1)
    {
        if (!Speaking) return;
        if (pending.Count >= 64) pending.RemoveAt(0);
        pending.Add(new(p, topic, detail, about, limb, Book.Time + after, Book.Time + Fresh));
    }

    // Every new fact about somebody who is here.
    void Told(World world, Here h, Deed d)
    {
        var p = h.P;
        bool hurt = d.Kind is Kind.LimbLost or Kind.LimbCrushed or Kind.Died || d.Kind == Kind.Down && d.Open;
        if (hurt && fightFrom >= 0) { if (p.Mine) struck = true; else if (Hostile(world, h.Who) && Near(world, h)) felled++; }
        if (!Speaking) return;
        if (hurt && Near(world, h))
        {
            // Nobody makes small talk over someone who was just hurt.
            stirred = Book.Time;
            Interlocked.Increment(ref Stirs);
            if (Next is { Small: true }) Next = null;
        }
        switch (d.Kind)
        {
            case Kind.LimbLost when !d.What.StartsWith("artificial ") && d.How != How.Surgery: Expect(p, p.Mine ? Topic.LostOurs : Topic.Lost, d.What, 60, limb: Part(h, LimbState.Stump, d.What)); break;
            case Kind.LimbFitted: Expect(p, Topic.Metal, d.What, 60, limb: Part(h, LimbState.Replaced, d.What)); break;
            case Kind.Down when d.Open: if (p.Mine) Beside(world, h, Topic.DownOurs); break;
            case Kind.Down: Expect(p, p.Mine ? Topic.WokeOurs : Topic.Woke, "", 90); break;
            case Kind.Caged or Kind.Enslaved when !d.Open: Expect(p, Topic.Freed, "", 120); break;
            case Kind.Joined: Expect(p, Topic.Joined, "", 120); break;
            case Kind.Side: Expect(p, Topic.Turned, d.What, 120); break;
            case Kind.Carried when d.ByNamed: Expect(p, Topic.Carried, d.ByName, 600); break;
            case Kind.Died:
                if (Closings && (p.Mine || p.Pinned || p.Life.Count(x => x.Weight >= 2 && x.Kind != Kind.Begins) >= 5)) Expect(p, Topic.Closing, "", 120);
                else Beside(world, h, p.Mine ? Topic.FallenOurs : Topic.Fallen);
                break;
        }
    }
    static int Part(Here h, LimbState state, string name)
    {
        for (int i = 0; i < h.P.Limbs.Length && i < h.Body.Parts.Count; i++) if (h.P.Limbs[i] == (byte)state && name.EndsWith(Limb(h.Body.Parts[i]))) return i;
        return -1;
    }

    // Somebody known is back.
    void Reunited(Person p, List<Deed> limbs, bool freed, long left, long met)
    {
        if (p.Pinned) Notices.Enqueue($"{p.Name} is near. Last seen {Tell.Length(Book.Time - left)} ago{(p.Town.Length > 0 ? $", around {p.Town}" : "")}.");
        if (p.Mine || !p.Eventful && !p.Pinned) return;
        // Only what truly changed between the two meetings is spoken of as a change.
        var lost = limbs.FirstOrDefault(d => d.Kind == Kind.LimbLost);
        var metal = limbs.FirstOrDefault(d => d.Kind == Kind.LimbFitted && p.Life.Any(x => x.Kind == Kind.LimbLost && x.What == d.What && x.Time <= left));
        bool fell = p.Life.Any(d => d.Kind == Kind.Down && !d.Already && d.Since < 0 && d.Time >= met && d.Time <= left);
        if (lost != null) Expect(p, Topic.AgainLost, lost.What, 30);
        else if (metal != null) Expect(p, Topic.AgainMetal, metal.What, 30);
        else if (freed) Expect(p, Topic.AgainCage, "", 30);
        else if (fell) Expect(p, Topic.AgainDown, "", 30);
        else Expect(p, Topic.Again, "", 30);
    }

    // The nearest one on the same side who was there speaks about it.
    void Beside(World world, Here h, Topic topic)
    {
        if (world.Characters.Cold(h.Who.Slot) is not { } lost) return;
        var at = At(world, h.Who);
        (Person? P, float Far) best = (null, Earshot * Earshot);
        foreach (var q in live.Values)
        {
            if (q == h || !CanSpeak(world, q, out var cold, fighting: true) || cold.Faction != lost.Faction) continue;
            float far = Vector3.DistanceSquared(at, At(world, q.Who));
            if (far < best.Far) best = (q.P, far);
        }
        if (best.P != null) Expect(best.P, topic, h.P.Name, 60, h.P);
    }

    // The player's enemies may talk once they cannot do harm any more. Fogmen and cannibals never do; those who hunt cannibals are people like others.
    static readonly HashSet<string> Speechless = ["518-gamedata.base", "18893-rebirth.mod"];
    bool Hostile(World world, CharacterId who) => world.Characters.Cold(who.Slot) is { IsPlayer: false } c && realm?.Hostile(world, c.Faction) == true;
    bool CanSpeak(World world, Here h, out CharacterCold cold, bool fighting = false)
    {
        if (!Known(world, h.Who, out _, out cold)) return false;
        return cold.DiedTick < 0 && cold.Medical is { Unconscious: false } body && cold.CarriedBy.IsNone && cold.InSomething == HeldState.None && (fighting || !cold.InCombat) &&
            h.P.Name.Length > 0 && !CharacterFacts.Animal(cold) && !Speechless.Contains(h.P.SideId) && !(body.Standing && Hostile(world, h.Who));
    }

    // Is what they would say still so?
    bool Still(World world, Wait w)
    {
        if (w.Topic == Topic.Closing) return present.ContainsKey(w.P.Id);
        if (w.Limb >= 0 && w.Limb < w.P.Limbs.Length && w.P.Limbs[w.Limb] != (byte)(w.Topic == Topic.Metal ? LimbState.Replaced : LimbState.Stump)) return false;
        return w.Topic switch
        {
            Topic.DownOurs => w.About is { Dead: false } a && a.Open(Kind.Down) >= 0,
            Topic.Fallen or Topic.FallenOurs => w.About is { Dead: true },
            Topic.Freed or Topic.AgainCage => w.P.Open(Kind.Caged) < 0 && w.P.Open(Kind.Enslaved) < 0,
            Topic.Joined => w.P.Mine,
            Topic.Turned => w.P.Side == w.Detail,
            _ => true
        };
    }

    void Direct(World world)
    {
        ours.Clear();
        bool fighting = false, fleeing = false;
        float wounds = 0;
        foreach (var h in live.Values)
            if (h.P.Mine && !h.P.Dead && world.Characters.Cold(h.Who.Slot) is { DiedTick: < 0 } c)
            {
                ours.Add((h.P, h.Who, At(world, h.Who)));
                fighting |= c.InCombat;
                fleeing |= c.Fleeing;
                foreach (var part in h.Body.Parts) if (part.Limb is LimbState.Original) wounds += MathF.Max(0, part.MaxHp - part.Flesh);
            }
        // Who can be asked what they saw: near, able to talk and not in a fight.
        if (fighting) answers.Clear();
        Fight(world, fighting, fleeing, wounds);
        Settle();
        if (!Speaking) { Next = null; return; }
        pending.RemoveAll(w => w.Until < Book.Time || w.P.Dead && w.Topic != Topic.Closing || !Still(world, w));
        // What is waiting to be shown is looked at again: the world goes on until the camera is free.
        if (Next is { } next && (fightFrom >= 0 || next.Wait is Wait w0 && !pending.Contains(w0) || !Here0(world, next))) Next = null;
        if (fightFrom >= 0 || ours.Count == 0 || Next != null) return;
        long since = Environment.TickCount64 - Interlocked.Read(ref shownAt);
        if (since < Gap / 3) return;
        // What just happened comes first, newest first, and waits less. Someone the player follows comes before anybody else.
        foreach (var w in pending.AsEnumerable().Reverse().OrderByDescending(w => w.P.Pinned || w.Topic == Topic.Closing).ToArray())
        {
            if (w.Since > Book.Time) continue;
            if (w.Topic is Topic.Woke or Topic.Again or Topic.AgainDown && !w.P.Pinned && Rested(w.P) == false) { pending.Remove(w); continue; }
            if (!present.TryGetValue(w.P.Id, out var h)) continue;
            var scene = w.Topic == Topic.Closing ? Farewell(world, h, w) : CanSpeak(world, h, out _) && Near(world, h) ? One(world, h, w.Topic, w.Detail, "", "", w) : null;
            if (scene != null) { Next = scene; return; }
        }
        if (since < Gap * 4 / 3 || Book.Time - stirred < Hush) return;
        Next = Quiet(world);
    }
    bool Rested(Person p) => Book.Time - spoke.GetValueOrDefault(p.Id, -Rest) >= Rest;
    bool Here0(World world, Scene s) => present.TryGetValue(s.Speaker, out var h) && Near(world, h) && (s.Topic == Topic.Closing || CanSpeak(world, h, out _)) &&
        (s.Second == 0 || present.ContainsKey(s.Second));

    // What the interface did with the last one.
    void Settle()
    {
        if (shown is { } s)
        {
            shown = null;
            if (s.Wait is Wait w) pending.Remove(w);
            foreach (var id in new[] { s.Speaker, s.Second }) if (id != 0) spoke[id] = Book.Time;
            foreach (var line in s.Said) used[line] = used.GetValueOrDefault(line) + 1;
            if (s.Past is { } d) told.Add((s.Speaker, d.Time, d.Kind));
        }
        if (refused is { } r)
        {
            refused = null;
            if (r.Wait is Wait w && pending.Remove(w)) pending.Add(w with { Since = Book.Time + 300 });
            else spoke[r.Speaker] = Book.Time - Rest + 600;
        }
    }

    // How it went is only said when it is clear: beaten enemies and none left standing, or a squad that got away from some who are.
    void Fight(World world, bool fighting, bool fleeing, float wounds)
    {
        Fighting = fighting;
        if (fighting)
        {
            if (fightFrom < 0) { fightFrom = Book.Time; (felled, struck, harm) = (0, false, wounds); fightAt = ours.Count > 0 ? ours[0].At : default; }
            fightLast = Book.Time;
            return;
        }
        if (fightFrom < 0 || Book.Time - fightLast <= Calm) return;
        bool real = fightLast - fightFrom > Calm;
        fightFrom = -1;
        if (!real || ours.Count == 0) return;
        int left = live.Values.Count(h => !h.P.Dead && Hostile(world, h.Who) && world.Characters.Cold(h.Who.Slot) is { DiedTick: < 0, Medical.Standing: true, InSomething: HeldState.None } &&
            ours.Any(o => Vector3.DistanceSquared(o.At, At(world, h.Who)) < 700 * 700));
        var up = ours.Where(o => o.P.Open(Kind.Down) < 0 && o.P.Open(Kind.Caged) < 0).ToArray();
        if (up.Length == 0) return;
        bool away = Vector3.Distance(ours[0].At, fightAt) > 300;
        Topic? topic = felled > 0 && left == 0 && up.Length * 2 >= ours.Count ? struck || wounds - harm > 5 ? Topic.Hurt : Topic.Won : (left > 0 || felled == 0) && (fleeing || away) ? Topic.Escaped : null;
        if (topic is not { } t) return;
        var who = up[dice.Next(up.Length)].P;
        // Sometimes two of them, when nobody was beaten to the ground.
        if (Pairs && t != Topic.Escaped && up.Length > 1 && dice.Next(3) == 0) Expect(who, Topic.Talk, nameof(Lines.Pair.After));
        else Expect(who, t);
    }

    Scene? Quiet(World world)
    {
        var ready = live.Values.Where(h => Rested(h.P) && Near(world, h, false) && CanSpeak(world, h, out _)).ToArray();
        dice.Shuffle(ready);
        // Looking for a roof overhead is the slow part, so only for a few.
        ready = ready.OrderByDescending(h => h.P.Pinned || h.P.Mine).Take(12).Concat(ready.Where(h => !h.P.Mine).Take(24)).Distinct().Where(h => Near(world, h)).ToArray();
        if (ready.Length == 0) return null;
        dice.Shuffle(ready);
        // Those the player follows get their turn sooner.
        ready = ready.OrderByDescending(h => h.P.Pinned && dice.Next(2) == 0).ToArray();
        int roll = dice.Next(6);
        if (roll < 2 && Pairs) foreach (var h in ready) if (Two(world, h, ready) is { } two) return two;
        if (roll < 5) foreach (var h in ready) if ((h.P.Eventful || h.P.Bonds.Count > 0) && Past(world, h) is { } past) return past;
        // The squad and strangers take turns, however crowded the place is.
        bool squad = dice.Next(2) == 0;
        var one = ready.FirstOrDefault(h => h.P.Mine == squad) ?? ready[0];
        bool night = world.GameHours % 24 is < 6 or >= 20;
        return One(world, one, one.P.Mine ? night ? Topic.OursNight : Topic.OursDay : night ? Topic.StrangerNight : Topic.StrangerDay, "", "", "", null, small: true);
    }

    // The heaviest thing they have not told yet, at least an hour old and seen from beginning to end. Then the next, until all is told once.
    Scene? Past(World world, Here h)
    {
        var p = h.P;
        var able = new List<(Deed D, Topic T, string Detail, int Weight)>();
        foreach (var d in p.Life)
        {
            if (Book.Time - Math.Max(d.Time, d.Until) < 3600 || d.Open || d.Already) continue;
            bool gone = d.Kind == Kind.LimbLost && Part(h, LimbState.Stump, d.What) >= 0, metal = d.Kind == Kind.LimbFitted && Part(h, LimbState.Replaced, d.What) >= 0;
            (Topic, int)? t = d.Kind switch
            {
                Kind.LimbLost when gone && !d.What.StartsWith("artificial ") => (p.Mine ? Topic.OursLost : Topic.PastLost, 5), Kind.LimbFitted when metal => (p.Mine ? Topic.OursMetal : Topic.PastMetal, 5),
                Kind.Enslaved => (Topic.Slave, 4), Kind.Caged => (p.Mine ? Topic.OursCage : Topic.PastCage, 3), Kind.Side when !p.Mine && d.What == p.Side => (Topic.PastTurned, 3),
                Kind.Carried when d.ByNamed => (Topic.Carried, 2), Kind.Down when d.EndSince < 0 => (p.Mine ? Topic.OursDown : Topic.PastDown, 1), _ => null
            };
            if (t is { } x) able.Add((d, x.Item1, d.Kind == Kind.Carried ? d.ByName : d.Kind == Kind.Side ? d.What : d.What, x.Item2));
        }
        foreach (var t in p.Bonds)
            if (t.Bond == Bond.SawFall && !Common(t.Name) && Book.Time - t.Time >= 3600 && Book.People.TryGetValue(t.With, out var q) && !q.Dead) able.Add((new(Kind.Work, t.Time) { Place = t.Place }, Topic.Tie, t.Name, 4));
        if (able.Count == 0) return null;
        if (able.All(x => told.Contains((p.Id, x.D.Time, x.D.Kind)))) foreach (var x in able) told.Remove((p.Id, x.D.Time, x.D.Kind));
        foreach (var x in able.Where(x => !told.Contains((p.Id, x.D.Time, x.D.Kind))).OrderByDescending(x => x.Weight).ThenByDescending(x => x.D.Time))
            // A time is only given when it is known.
            if (One(world, h, x.T, x.Detail, x.D.Since >= 0 || x.D.EndSince >= 0 ? "" : Tell.Length(Math.Max(3600, Book.Time - Math.Max(x.D.Time, x.D.Until))), x.D.Place, null, small: true, past: x.D) is { } s) return s;
        return null;
    }

    Scene? One(World world, Here h, Topic topic, string detail, string ago, string place, Wait? w, bool small = false, Deed? past = null)
    {
        if (topic == Topic.Talk) return w != null && Partner(world, h, live.Values) is { } b ? Speak(h, b, Lines.Pair.After, "", w) : null;
        if (Pick(topic, h.P.Voice, detail, ago, place) is not { } line) return null;
        return new([new(h.Who, h.P.Name, Lines.Fill(line[1..], detail, ago, place))], topic, small) { Speaker = h.P.Id, Wait = w, Said = [line], Past = past };
    }
    // In their own voice, for life. Every line is used once before any comes back.
    string? Pick(Topic topic, byte voice, string detail, string ago, string place)
    {
        var able = Lines.All[topic].Where(l => Lines.Of(l) == (Voice)voice && Lines.Fits(l, detail, ago, place)).ToArray();
        if (able.Length == 0) return null;
        int least = able.Min(l => used.GetValueOrDefault(l));
        able = able.Where(l => used.GetValueOrDefault(l) == least).ToArray();
        return able[dice.Next(able.Length)];
    }

    // Somebody of the same side a few steps away, best of all someone they share a day with.
    Here? Partner(World world, Here a, IEnumerable<Here> among)
    {
        var at = At(world, a.Who);
        var house = world.Sight.BuildingOf(a.Who.Slot);
        int side = world.Characters.Cold(a.Who.Slot)?.Faction ?? -1;
        return among.Where(b => b != a && CanSpeak(world, b, out var c) && c.Faction == side && world.Sight.BuildingOf(b.Who.Slot) == house && Vector3.DistanceSquared(at, At(world, b.Who)) < Together * Together)
            .OrderByDescending(b => a.P.Bonds.Any(t => t.With == b.P.Id && t.Bond == Bond.SawFall)).ThenBy(b => Vector3.DistanceSquared(at, At(world, b.Who))).FirstOrDefault();
    }
    Scene? Two(World world, Here a, Here[] ready)
    {
        if (Partner(world, a, ready) is not { } b) return null;
        var day = a.P.Bonds.FirstOrDefault(t => t.With == b.P.Id && t.Bond == Bond.SawFall && Book.Time - t.Time >= 3600 && t.Through.Length > 0 && !Common(t.Through));
        bool night = world.GameHours % 24 is < 6 or >= 20;
        return Speak(a, b, day != null ? Lines.Pair.Shared : a.P.Mine ? night ? Lines.Pair.SquadNight : Lines.Pair.SquadDay : Lines.Pair.Strangers, day?.Through ?? "", null);
    }
    Scene Speak(Here a, Here b, Lines.Pair when, string name, Wait? w)
    {
        var able = Lines.Talks.Where(t => t.When == when).ToArray();
        int least = able.Min(t => used.GetValueOrDefault(t.First));
        able = able.Where(t => used.GetValueOrDefault(t.First) == least).ToArray();
        var talk = able[dice.Next(able.Length)];
        var shots = new List<Shot> { new(a.Who, a.P.Name, Lines.Fill(talk.First, name)), new(b.Who, b.P.Name, Lines.Fill(talk.Answer((Voice)b.P.Voice), name)) };
        if (talk.Last is { } last) shots.Add(new(a.Who, a.P.Name, Lines.Fill(last, name)));
        return new(shots.ToArray(), Topic.Talk, w == null) { Speaker = a.P.Id, Second = b.P.Id, Wait = w, Said = [talk.First] };
    }

    // The last page of a long life: from when to when, what it was made of, and a word from whoever is still there.
    Scene? Farewell(World world, Here h, Wait w)
    {
        if (!Near(world, h)) return null;
        var p = h.P;
        var end = p.Life[^1];
        var shots = new List<Shot> { new(h.Who, p.Name, $"First met on day {p.FirstAt / 86400}. {Tell.Say(end)}") };
        var most = p.Life.Where(d => d.Weight == 2 && d.Kind != Kind.Died && d.Since < 0).OrderBy(d => d.Kind is Kind.Joined ? 0 : d.Kind == Kind.LimbLost ? 1 : 2).ThenBy(d => d.Time).Take(3).OrderBy(d => d.Time).ToArray();
        if (most.Length > 0) shots.Add(new(h.Who, p.Name, string.Join(" ", most.Select(d => $"Day {d.Time / 86400}: {char.ToLowerInvariant(Tell.Say(d)[0])}{Tell.Say(d)[1..]}"))));
        int side = world.Characters.Cold(h.Who.Slot)?.Faction ?? -1;
        var at = At(world, h.Who);
        var said = new List<string>();
        var left = live.Values.Where(q => q != h && CanSpeak(world, q, out var c) && c.Faction == side && Vector3.DistanceSquared(at, At(world, q.Who)) < Earshot * Earshot)
            .OrderBy(q => Vector3.DistanceSquared(at, At(world, q.Who))).FirstOrDefault();
        if (left != null && Pick(p.Mine ? Topic.FallenOurs : Topic.Fallen, left.P.Voice, p.Name, "", "") is { } line) { shots.Add(new(left.Who, left.P.Name, Lines.Fill(line[1..], p.Name))); said.Add(line); }
        return new(shots.ToArray(), Topic.Closing, false) { Speaker = p.Id, Wait = w, Said = said.ToArray() };
    }

    // "What did you see?" Only what this one person saw with their own eyes. Asked again, the next thing. Null when busy, empty when there is nothing.
    internal Shot[]? Ask(ulong id)
    {
        if (!Monitor.TryEnter(Gate, 50)) return null;
        try
        {
            if (!answers.Contains(id) || !present.TryGetValue(id, out var h) || h.P.Dead || h.P.Saw.Count == 0) return [];
            int n = asked.GetValueOrDefault(id);
            asked[id] = n + 1;
            var a = h.P.Saw.OrderByDescending(x => x.Deed.Kind == Kind.Died).ThenByDescending(x => x.Deed.Time).ElementAt(n % h.P.Saw.Count);
            string From(string[] lines) { var own = lines.Where(l => Lines.Of(l) == (Voice)h.P.Voice).ToArray(); return own[n % own.Length][1..]; }
            return [new(h.Who, h.P.Name, From(Lines.Opens)), new(h.Who, h.P.Name, Tell.Saw(a, Book.Time)), new(h.Who, h.P.Name, From(Lines.Ends))];
        }
        finally { Monitor.Exit(Gate); }
    }

    bool Near(World world, Here h, bool roof = true)
    {
        var at = At(world, h.Who);
        bool close = false;
        foreach (var o in ours) if (Vector3.DistanceSquared(at, o.At) < Earshot * Earshot) { close = true; break; }
        if (!close) return false;
        // Someone indoors is only seen by those in there with them.
        var house = world.Sight.BuildingOf(h.Who.Slot);
        foreach (var o in ours) if ((house == null || Equals(house, world.Sight.BuildingOf(o.Who.Slot))) && Vector3.DistanceSquared(at, o.At) < Earshot * Earshot) return house != null || !roof || !Roofed(world, at);
        return false;
    }

    // A ruin or a canopy is no building to the game's sight, and the camera would show only its roof. The game's own collision ray, straight up.
    static readonly System.Reflection.MethodInfo? Ray = typeof(World).Assembly.GetType("Meitou.Simulation.Combat.SolidHits")?.GetMethods()
        .FirstOrDefault(m => m.Name == "Hit" && m.GetParameters() is { Length: 9 } a && a[6].Name == "ready" && a[7].Name == "roofs");
    static bool Roofed(World world, Vector3 at)
    {
        if (Ray == null || world.SystemOf<Meitou.Simulation.Combat.CombatSystem>()?.Buildings is not { } buildings) return false;
        foreach (bool roofs in new[] { false, true })
        {
            object?[] a = [world.Walkability, buildings, at + new Vector3(0, 12, 0), new Vector3(0, 150, 0), 20f, null, null, roofs, false];
            if ((float)Ray.Invoke(null, a)! >= 0 || a[6] is false) return true;
        }
        return false;
    }
}
