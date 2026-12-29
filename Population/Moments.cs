using System.Reflection;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Locks;
using Nemora.Core;
using Nemora.Social;

namespace Nemora;

// One line somebody says about their own life, and who says it.
internal sealed record Cue(ulong Id, CharacterId Who, string Name, string Text, Topic Topic, long Made);

internal enum Topic
{
    Lost, LostOurs, Metal, Woke, WokeOurs, DownOurs, Freed, Joined, Turned, Fallen, FallenOurs, Won, Hurt,
    PastLost, PastMetal, PastCage, PastDown, PastTurned, AgainLost, AgainMetal, AgainDown, AgainCage, OursLost, OursMetal, OursCage, OursDown,
    OursDay, OursNight, StrangerDay, StrangerNight
}

// Chooses who speaks and what they say, from what was recorded. Runs in the serial step, reads the world and changes nothing in it:
// nobody's plans, orders, relations or feelings depend on a line, on whether it was shown, or on who heard it.
public sealed partial class Population
{
    internal static volatile bool Speaking;          // the setting, and a mod that can show moments is there
    internal static volatile bool Fighting;          // someone of the player's is in a fight now
    internal static volatile Cue? NextCue;
    static long shownAt, gap = 45000;
    internal static int Stirs;                       // counts the times small talk had to stop
    internal static long Gap { get => Interlocked.Read(ref gap); set => Interlocked.Exchange(ref gap, value); }
    internal static void Shown() { Interlocked.Exchange(ref shownAt, Environment.TickCount64); NextCue = null; }

    // Units: ten to a metre. Times below are game seconds, about seventeen to a real one at normal speed.
    const float Earshot = 450;
    const long Fresh = 5400, OwnRest = 3 * 3600, RemarkRest = 3 * 3600, Away = 3 * 3600, Calm = 100, Hush = 1500;
    readonly record struct Expected(ulong Id, Topic Topic, string Detail, long Since, long Until);
    readonly List<Expected> pending = new();
    readonly Dictionary<ulong, long> spoke = new(), gone = new();
    readonly Dictionary<Topic, Queue<string>> bags = new();
    readonly List<(ulong Id, Person P, System.Numerics.Vector3 At)> ours = new();
    readonly Random dice = new();
    long fightFrom = -1, fightLast = -1, hurtAt = -1, stirred = -Hush;

    void Forget()
    {
        pending.Clear(); spoke.Clear(); gone.Clear(); ours.Clear();
        // After a load what happens may be told at once, a quiet remark only a little later.
        Interlocked.Exchange(ref shownAt, Environment.TickCount64 - Gap);
        (fightFrom, fightLast, hurtAt, stirred) = (-1, -1, -1, -Hush);
        Fighting = false;
        NextCue = null;
    }

    void Expect(ulong id, Topic topic, string detail = "", long wait = 0)
    {
        if (!Speaking) return;
        if (pending.Count >= 64) pending.RemoveAt(0);
        pending.Add(new(id, topic, detail, Time + wait, Time + Fresh));
    }

    // Called for every new fact about somebody who is present.
    void Notice(World world, ulong id, Person p, in Fact f)
    {
        if (!Speaking) return;
        if (p.Mine && f.Kind is LifeEvent.Injury or LifeEvent.Knockout or LifeEvent.Death) hurtAt = Time;
        // Nobody makes small talk over someone who was just hurt.
        if (f.Kind is LifeEvent.Injury or LifeEvent.Knockout or LifeEvent.Death && Near(world, p))
        {
            stirred = Time;
            Interlocked.Increment(ref Stirs);
            if (NextCue is { Topic: >= Topic.OursDay }) NextCue = null;
        }
        switch (f.Kind)
        {
            case LifeEvent.Injury when f.Injury!.Value.After == Limb.Stump && f.Injury.Value.Before != Limb.Replaced:
                Expect(id, p.Mine ? Topic.LostOurs : Topic.Lost, Part(f.Injury.Value), 60); break;
            case LifeEvent.Injury when f.Injury!.Value.After == Limb.Replaced: Expect(id, Topic.Metal, Part(f.Injury.Value), 60); break;
            case LifeEvent.Awoke: Expect(id, p.Mine ? Topic.WokeOurs : Topic.Woke, "", 90); break;
            case LifeEvent.Released: Expect(id, Topic.Freed, "", 120); break;
            case LifeEvent.Faction when f.Group == Yours: Expect(id, Topic.Joined, "", 120); break;
            case LifeEvent.Faction: Expect(id, Topic.Turned, Factions.GetValueOrDefault(f.Group, ""), 120); break;
            case LifeEvent.Death: Beside(world, id, p, p.Mine ? Topic.FallenOurs : Topic.Fallen); break;
            case LifeEvent.Knockout when p.Mine: Beside(world, id, p, Topic.DownOurs); break;
        }
    }

    // The nearest one of the same side who was there speaks about it.
    void Beside(World world, ulong dead, Person p, Topic topic)
    {
        if (p.Who.IsNone || world.Characters.Cold(p.Who.Slot) is not { } lost) return;
        var at = world.Characters.Next[p.Who.Slot].Position;
        (ulong Id, float Far) best = (0, Earshot * Earshot);
        foreach (var (who, id) in live)
        {
            if (id == dead || !People.TryGetValue(id, out var q) || !CanSpeak(world, id, q, out var cold, fighting: true) || cold.Faction != lost.Faction) continue;
            float far = System.Numerics.Vector3.DistanceSquared(at, world.Characters.Next[who.Slot].Position);
            if (far < best.Far) best = (id, far);
        }
        if (best.Id != 0) Expect(best.Id, topic, p.Name, 60);
    }

    bool CanSpeak(World world, ulong id, Person p, out CharacterCold cold, bool fighting = false) =>
        Resolve(world, id, p, out cold) && cold.DiedTick < 0 && cold.Medical is { Unconscious: false } && cold.CarriedBy.IsNone &&
        cold.InSomething == HeldState.None && (fighting || !cold.InCombat) && !CharacterFacts.Animal(cold) && p.Name.Length > 0 && !Wordless(cold);

    // Those who never talk in the game do not start here.
    bool Wordless(CharacterCold c) => faction?.Invoke(c.Faction) is { Name: { } name } &&
        (name.Contains("fog", StringComparison.OrdinalIgnoreCase) || name.Contains("cannibal", StringComparison.OrdinalIgnoreCase));

    void Direct(World world)
    {
        ours.Clear();
        bool fighting = false;
        foreach (var (who, id) in live)
            if (People.TryGetValue(id, out var p) && p.Mine && world.Characters.Cold(who.Slot) is { DiedTick: < 0 } c)
            {
                ours.Add((id, p, world.Characters.Next[who.Slot].Position));
                fighting |= c.InCombat;
            }
        if (fighting) { if (fightFrom < 0) fightFrom = Time; fightLast = Time; }
        Fighting = fighting;
        if (!Speaking) { NextCue = null; return; }
        if (!fighting && fightFrom >= 0 && Time - fightLast > Calm)
        {
            if (fightLast - fightFrom > Calm && ours.Count > 0)
                Expect(ours[dice.Next(ours.Count)].Id, hurtAt >= fightFrom - Calm ? Topic.Hurt : Topic.Won);
            fightFrom = -1;
        }
        pending.RemoveAll(x => x.Until < Time);
        if (fightFrom >= 0 || ours.Count == 0 || NextCue != null) return;
        long since = Environment.TickCount64 - Interlocked.Read(ref shownAt);
        if (since < Gap / 3) return;
        // What just happened comes first, newest first, and waits less. An old story fills a quiet stretch.
        for (int i = pending.Count - 1; i >= 0; i--)
        {
            var x = pending[i];
            if (x.Since > Time) continue;
            if (!People.TryGetValue(x.Id, out var p) || Time - spoke.GetValueOrDefault(x.Id, -OwnRest) < OwnRest && (x.Topic is Topic.Woke or Topic.AgainDown)) { pending.RemoveAt(i); continue; }
            if (!CanSpeak(world, x.Id, p, out _) || !Near(world, p)) continue;
            pending.RemoveAt(i);
            if (x.Topic is Topic.AgainDown ? Past(x.Id, p, again: true) is { } old && Speak(x.Id, p, old.Topic, old.Detail, old.Ago) : Speak(x.Id, p, x.Topic, x.Detail, "")) return;
        }
        if (since < Gap * 4 / 3 || Time - stirred < Hush) return;
        var ready = new List<(ulong Id, Person P)>();
        foreach (var id in live.Values)
            if (People.TryGetValue(id, out var p) && Time - spoke.GetValueOrDefault(id, -RemarkRest) >= RemarkRest &&
                CanSpeak(world, id, p, out _) && Near(world, p)) ready.Add((id, p));
        // Two times in three a story from the record, when anybody here has one. Otherwise the day itself.
        var told = ready.Where(x => x.P.Sequence > 1).ToArray();
        dice.Shuffle(told);
        if (dice.Next(3) > 0)
            foreach (var (id, p) in told)
                if (Past(id, p, again: false) is { } story && Speak(id, p, story.Topic, story.Detail, story.Ago)) return;
        if (ready.Count == 0) return;
        // The squad and strangers take turns, however crowded the place is.
        bool squad = dice.Next(2) == 0;
        var side = ready.Where(x => x.P.Mine == squad).ToArray();
        var (one, speaker) = side.Length > 0 ? side[dice.Next(side.Length)] : ready[dice.Next(ready.Count)];
        bool night = world.GameHours % 24 is < 6 or >= 20;
        Speak(one, speaker, speaker.Mine ? night ? Topic.OursNight : Topic.OursDay : night ? Topic.StrangerNight : Topic.StrangerDay, "", "");
    }

    bool Near(World world, Person p)
    {
        // Someone indoors is only seen by those in there with them.
        var house = world.Sight.BuildingOf(p.Who.Slot);
        var at = world.Characters.Next[p.Who.Slot].Position;
        foreach (var o in ours) if ((house == null || Equals(house, world.Sight.BuildingOf(o.P.Who.Slot))) && System.Numerics.Vector3.DistanceSquared(at, o.At) < Earshot * Earshot)
            return house != null || !Roofed(world, at);
        return false;
    }

    // A ruin or a canopy is no building to the game's sight, and the camera would show only its roof. The game's own collision ray, straight up.
    static readonly System.Reflection.MethodInfo? Ray = typeof(World).Assembly.GetType("Meitou.Simulation.Combat.SolidHits")?.GetMethods()
        .FirstOrDefault(m => m.Name == "Hit" && m.GetParameters() is { Length: 9 } a && a[6].Name == "ready" && a[7].Name == "roofs");
    internal static bool Roofed(World world, System.Numerics.Vector3 at)
    {
        if (Ray == null || world.SystemOf<Meitou.Simulation.Combat.CombatSystem>()?.Buildings is not { } buildings) return false;
        foreach (bool roofs in new[] { false, true })
        {
            object?[] a = [world.Walkability, buildings, at + new System.Numerics.Vector3(0, 12, 0), new System.Numerics.Vector3(0, 150, 0), 20f, null, null, roofs, false];
            if ((float)Ray.Invoke(null, a)! >= 0 || a[6] is false) return true;
        }
        return false;
    }

    // The heaviest thing on record about them, at least an hour old: a limb, a cage, a change of side, being beaten.
    (Topic Topic, string Detail, string Ago)? Past(ulong id, Person p, bool again)
    {
        if (State.Journal.World.Read(id) is not { } life) return null;
        (Topic, string, string)? Told(Topic own, Topic other, Topic back, Fact f, string detail = "") =>
            (p.Mine ? own : again ? back : other, detail, Length(Math.Max(3600, Time - f.Time)));
        var old = life.Recent.Where(f => Time - f.Time >= 3600).Reverse().ToArray();
        foreach (var f in old)
            if (f.Injury is { After: Limb.Stump or Limb.Replaced } c)
                return c.After == Limb.Stump ? Told(Topic.OursLost, Topic.PastLost, Topic.AgainLost, f, Part(c)) : Told(Topic.OursMetal, Topic.PastMetal, Topic.AgainMetal, f, Part(c));
        foreach (var f in old)
        {
            if (f.Kind == LifeEvent.Released) return Told(Topic.OursCage, Topic.PastCage, Topic.AgainCage, f);
            if (f.Kind == LifeEvent.Faction && f.Group != Yours && !p.Mine && Factions.TryGetValue(f.Group, out var side)) return Told(Topic.PastTurned, Topic.PastTurned, Topic.PastTurned, f, side);
            if (f.Kind == LifeEvent.Awoke) return Told(Topic.OursDown, Topic.PastDown, Topic.AgainDown, f);
        }
        return null;
    }

    static string Part(in Change c) => c.Name.Trim().ToLowerInvariant();

    bool Speak(ulong id, Person p, Topic topic, string detail, string ago)
    {
        if (detail.Length == 0 && Lines.Needs(topic)) return false;
        // Every line of a topic is used once before any comes back.
        if (!bags.TryGetValue(topic, out var bag) || bag.Count == 0)
        {
            var all = Lines.Of(topic).ToArray();
            dice.Shuffle(all);
            bags[topic] = bag = new(all);
        }
        spoke[id] = Time;
        NextCue = new(id, p.Who, p.Name, Lines.Fill(bag.Dequeue(), detail, ago), topic, Environment.TickCount64);
        return true;
    }
}

// The host side: hands a line to Dialogue Unframed when the player is free to look. The built-in copy, or the separate mod found by name.
internal static class Stage
{
    const string Type = "DialogueUnframed.Moments";
    static Func<bool>? available, busy;
    static Func<CharacterId, string, string, float, bool>? show;
    static Action? stop;
    static bool looked, mine, small;
    static int stirs;
    static long again;
    static PopulationOptions options = new();
    static Action<string>? log;

    internal static void Register(ModContext c, PopulationOptions o)
    {
        (options, log) = (o, c.Log);
        if (o.Unframed)
        {
            looked = true;
            (available, busy) = (() => DialogueUnframed.Moments.Available, () => DialogueUnframed.Moments.Busy);
            (show, stop) = (DialogueUnframed.Moments.Show, DialogueUnframed.Moments.Stop);
        }
        c.AddFrame(Frame);
    }

    static void Look()
    {
        looked = true;
        foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (a.GetName().Name != "DialogueUnframed" || a.GetType(Type) is not { } t) continue;
            const BindingFlags f = BindingFlags.Public | BindingFlags.Static;
            if (t.GetProperty("Available", f)?.GetMethod is not { } on || t.GetProperty("Busy", f)?.GetMethod is not { } b ||
                t.GetMethod("Show", f, [typeof(CharacterId), typeof(string), typeof(string), typeof(float)]) is not { } s || t.GetMethod("Stop", f, []) is not { } end) return;
            (available, busy) = (on.CreateDelegate<Func<bool>>(), b.CreateDelegate<Func<bool>>());
            (show, stop) = (s.CreateDelegate<Func<CharacterId, string, string, float, bool>>(), end.CreateDelegate<Action>());
        }
    }

    internal static bool Found { get { if (!looked) Look(); return show != null; } }

    static void Frame(ModFrame f)
    {
        if (f.TitleOpen) return;
        if (!looked) Look();
        Population.Gap = options.HowOften switch { "Very often" => 20000, "Sometimes" => 120000, "Rarely" => 300000, _ => 45000 };
        Population.Speaking = options.Moments && show != null && available!();
        if (mine && !busy!()) mine = false;
        // Nothing may hold the view while the player's people are in danger.
        if (mine && (Population.Fighting || small && Population.Stirs != stirs)) { stop!(); mine = false; }
        if (Population.NextCue is not { } cue) return;
        if (Environment.TickCount64 - cue.Made > 12000 || Population.Fighting) { Population.NextCue = null; return; }
        if (f.Paused || f.ModalOpen || f.DialogueOpen || f.BuildModeActive || f.ContextMenuOpen || f.Steering || f.PhotoModeActive || f.TextInputFocused ||
            !f.UiVisible || busy!()) return;
        // Nobody in a clear view just now: once a second, since both they and the view move.
        if (Environment.TickCount64 < again) return;
        again = Environment.TickCount64 + 1000;
        if (!show!(cue.Who, cue.Name, cue.Text, 2.6f + .06f * cue.Text.Length)) return;
        (mine, small, stirs) = (true, cue.Topic >= Topic.OursDay, Population.Stirs);
        log?.Invoke($"Story moment, {cue.Topic}: {cue.Name}: {cue.Text}");
        Population.Shown();
    }
}
