using System.Globalization;
using Nemora.Core;

namespace Nemora;

public sealed record StoryEvent(long Time, string Text)
{
    // The same day and hour the game's own clock shows. Null when only the order is known.
    public string? When => Time < 0 ? null : string.Create(CultureInfo.InvariantCulture, $"Day {Time / 86400}, {Time / 3600 % 24:00}:{Time / 60 % 60:00}");
}
public sealed record Story(ulong Id, string Name, string Now, bool Incomplete, long Untold, IReadOnlyList<StoryEvent> Events);
public sealed record WorldEvent(ulong Id, string Name, StoryEvent Event);

// Read-only access for other mods. Any thread, never blocks: null or empty while the simulation is busy.
// The key is the engine's own LastingId value. Nothing here changes the world or a story.
public static class LifeStories
{
    public const int Version = 1;
    public static bool Available => Population.Current is { Blocked: false };
    public static Story? Read(ulong lastingId) => Population.Current?.TryRead(lastingId, out var story) == true ? story : null;
    public static IReadOnlyList<WorldEvent> Recent(int limit = 60) =>
        Population.Current?.TryRecent(Math.Clamp(limit, 1, 200), out var events) == true ? events : [];
}

public sealed partial class Population
{
    internal const string Beginning = "The story begins";
    static volatile Population? current;
    public static Population? Current { get => current; private set => current = value; }

    // True when the answer is known, including "nobody by that id".
    public bool TryRead(ulong id, out Story? story)
    {
        story = null;
        if (!Monitor.TryEnter(Gate)) return false;
        try
        {
            if (archive == null || Blocked || !People.TryGetValue(id, out var p) || State.Journal.World.Read(id) is not { } life) return true;
            var medical = Codec.Decode(life.Medical);
            story = new(id, p.Name, Now(p, life.Current), medical.Incomplete, Math.Max(0, life.ThroughEviction.Sequence - 1 - Early(life, medical)), Tell(life, medical));
            return true;
        }
        finally { Monitor.Exit(Gate); }
    }

    public bool TryRecent(int limit, out IReadOnlyList<WorldEvent> events)
    {
        events = [];
        if (!Monitor.TryEnter(Gate)) return false;
        try
        {
            if (archive == null || Blocked) return true;
            // A person's last change bounds everything older, so most people are never opened.
            var found = new List<(ulong Id, string Name, Fact Fact)>();
            long oldest = -1;
            foreach (var (id, p) in People.Where(x => x.Value.Sequence > 1).OrderByDescending(x => x.Value.Last))
            {
                if (found.Count >= limit && p.Last < oldest) break;
                if (State.Journal.World.Read(id) is not { } life) continue;
                foreach (var f in life.Recent)
                    if (f.Kind is not (LifeEvent.Seen or LifeEvent.Knockout or LifeEvent.Awoke)) found.Add((id, p.Name, f));
                if (found.Count < limit) continue;
                found = found.OrderByDescending(x => x.Fact.Time).ThenByDescending(x => x.Fact.Sequence).ThenBy(x => x.Id).Take(limit).ToList();
                oldest = found[^1].Fact.Time;
            }
            events = found.OrderByDescending(x => x.Fact.Time).ThenByDescending(x => x.Fact.Sequence).ThenBy(x => x.Id).Take(limit)
                .Select(x => new WorldEvent(x.Id, x.Name, new(x.Fact.Time, Say(x.Fact)))).ToArray();
            return true;
        }
        finally { Monitor.Exit(Gate); }
    }

    static string Now(Person p, LifeState s) => s.Presence == Presence.Dead ? "Dead" : p.Retired ? "Gone from the world" :
        p.Who.IsNone ? "Not nearby" : s.Held == true ? "Imprisoned" : s.Unconscious == true ? "Unconscious" : "Alive";

    static int Early(Biography life, History medical) => Math.Max(0, medical.Events.Count - life.Recent.Count(f => f.Kind == LifeEvent.Injury));

    // Newest first. A knockout or a sentence reads as one event with its length, not two.
    List<StoryEvent> Tell(Biography life, History medical)
    {
        var told = new List<StoryEvent>();
        // Injuries outlast the recent window. Their exact time does not.
        foreach (var c in medical.Events.Take(Early(life, medical))) told.Add(new(-1, Say(c)));
        int down = -1, held = -1;
        foreach (var f in life.Recent)
        {
            if (f.Kind == LifeEvent.Awoke && down >= 0) { Lasted(ref down, "Knocked out for", f); continue; }
            if (f.Kind == LifeEvent.Released && held >= 0) { Lasted(ref held, "Imprisoned for", f); continue; }
            if (f.Kind == LifeEvent.Knockout) down = told.Count;
            if (f.Kind == LifeEvent.Held) held = told.Count;
            told.Add(new(f.Time, Say(f)));
        }
        void Lasted(ref int at, string text, Fact until)
        {
            told[at] = told[at] with { Text = $"{text} {Length(until.Time - told[at].Time)}" };
            at = -1;
        }
        told.Reverse();
        return told;
    }

    internal static string Length(long seconds)
    {
        long minutes = Math.Max(1, seconds / 60);
        static string Of(long n, string unit) => n == 1 ? $"1 {unit}" : $"{n} {unit}s";
        return minutes < 60 ? Of(minutes, "minute") : minutes < 1440 ? Of(minutes / 60, "hour") : Of(minutes / 1440, "day");
    }

    string Say(Fact f) => f.Kind switch
    {
        LifeEvent.Seen => Beginning,
        LifeEvent.Injury => Say(f.Injury!.Value),
        LifeEvent.Knockout => "Knocked out",
        LifeEvent.Awoke => "Came round",
        LifeEvent.Held => "Imprisoned",
        LifeEvent.Released => "Set free",
        LifeEvent.Death => "Died",
        LifeEvent.Faction when f.Group == Yours => "Joined your squad",
        LifeEvent.Faction => Factions.TryGetValue(f.Group, out var name) ? $"Joined {name}" : "Changed sides",
        _ => f.Kind.ToString()
    };

    static string Say(Change c)
    {
        string part = c.Name.Trim().ToLowerInvariant();
        return (c.Before, c.After) switch
        {
            (Limb.Replaced, Limb.Stump) => $"Lost an artificial limb ({part})",
            (_, Limb.Stump) => $"Lost a limb ({part})",
            (_, Limb.Replaced) => $"Fitted with an artificial limb ({part})",
            (_, Limb.Crushed) => $"Had a limb crushed ({part})",
            _ => $"Limb healed ({part})"
        };
    }
}
