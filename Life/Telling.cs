using Meitou.Simulation;
using System.Globalization;
using System.Text;

namespace Nemora;

public sealed record StoryEvent(long Time, string Text)
{
    // The day and hour the game's own clock shows.
    public string When => string.Create(CultureInfo.InvariantCulture, $"Day {Time / 86400}, {Time / 3600 % 24:00}:{Time / 60 % 60:00}");
}
public sealed record Chapter(string Title, IReadOnlyList<StoryEvent> Events);
public sealed record Mention(ulong Id, string Name, string Why);
// Events: newest first. Chapters: the same events in the order they happened.
public sealed record Story(ulong Id, string Name, string Now, string About, bool Followed, bool CanAsk, long Untold, IReadOnlyList<StoryEvent> Events,
    IReadOnlyList<Chapter> Chapters, IReadOnlyList<Mention> Others);
public sealed record WorldEvent(ulong Id, string Name, StoryEvent Event);
public sealed record Someone(ulong Id, string Name, string Now, string Side, int Events, bool Here, bool Mine, bool Dead, bool Followed, long Last);

// Read-only access for other mods. Any thread, never waits for the simulation: null or empty while it is busy.
// The key is the engine's own LastingId value. Nothing here changes the world or a story.
public static class LifeStories
{
    public const int Version = 2;
    public static bool Available => Chronicle.Current is { Blocked: false };
    public static Story? Read(ulong lastingId) => Chronicle.Current?.TryRead(lastingId, out var story) == true ? story : null;
    public static IReadOnlyList<WorldEvent> Recent(int limit = 60) => Chronicle.Current?.TryRecent(Math.Clamp(limit, 1, 200), out var events) == true ? events : [];
    public static IReadOnlyList<Someone> People() => Chronicle.Current?.TryPeople(out var people) == true ? people : [];
}

internal static class Tell
{
    internal static string Upper(string s) => s.Length > 0 ? char.ToUpperInvariant(s[0]) + s[1..] : s;
    internal static string A(string name) => name.Length == 0 ? "" : ("aeiouAEIOU".Contains(name[0]) ? "an " : "a ") + name;
    static string Of(long n, string unit) => n == 1 ? $"1 {unit}" : $"{n} {unit}s";
    internal static string Length(long seconds)
    {
        long minutes = Math.Max(1, seconds / 60);
        return minutes < 60 ? Of(minutes, "minute") : minutes < 1440 ? Of(minutes / 60, "hour") : Of(minutes / 1440, "day");
    }
    static string Day(long time) => $"day {time / 86400}";
    internal static string Who(Deed d) => d.ByName.Length == 0 ? "" : d.ByNamed ? d.ByName : A(d.ByName);
    static string At(Deed d) => d.Place.Length > 0 ? " " + d.Place : "";

    // One event as a sentence. What nobody saw is said to be unseen, and a length nobody measured is never given.
    internal static string Say(Deed d)
    {
        string text = d.Kind switch
        {
            Kind.Begins => "First met" + At(d) + "." + (d.What.Length > 0 ? $" Already then: {d.What}." : ""),
            Kind.LimbLost => d.How switch
            {
                How.Eaten => $"Had the {d.What} eaten{At(d)}.", How.Rack => $"Lost the {d.What} on a rack{At(d)}.", How.Surgery => $"Had the {d.What} taken off{At(d)}.",
                How.Wound => $"Lost the {d.What} to an old wound{At(d)}.", _ => $"Lost the {d.What}{At(d)}."
            },
            Kind.LimbCrushed => $"Had the {d.What} crushed{At(d)}.",
            Kind.LimbFitted => $"Got an artificial {d.What}{At(d)}.",
            Kind.LimbHealed => $"The {d.What} healed.",
            Kind.Down => Long(d, "Knocked out", "Already out cold when first met", "back on their feet"),
            Kind.Caged => Long(d, "Imprisoned", "Already behind bars when first met", "free again"),
            Kind.Enslaved => Long(d, "Enslaved", "Already in chains when first met", "free again"),
            Kind.Side => $"Joined {d.What}.",
            Kind.Joined => "Joined your squad" + At(d) + ".",
            Kind.LeftSquad => d.What.Length > 0 ? $"Left your squad for {d.What}." : "Left your squad.",
            Kind.Carried => $"Was carried off the field{At(d)} by {Who(d)}.",
            Kind.Moved => $"Turned up {d.Place}. The last time it was {d.What}.".Replace($"up {d.Place}", $"up in {d.Place}"),
            Kind.Work => $"Became {d.What}.",
            Kind.Died => d.How switch
            {
                How.BloodLoss => $"Died of their wounds{At(d)}.", How.Starved => $"Starved to death{At(d)}.", How.Eaten => $"Was eaten alive{At(d)}.", How.Rack => $"Died on a rack{At(d)}.",
                How.Executed => $"Was put to death{At(d)}.", _ => $"Died{At(d)}."
            },
            _ => ""
        };
        if (d.ByName.Length > 0 && d.Kind is Kind.LimbLost or Kind.LimbCrushed or Kind.Down or Kind.Caged or Kind.Died) text += $" {Upper(Who(d))} did it.";
        return d.Since >= 0 && d.Kind != Kind.Begins ? $"Some time after {Day(d.Since)}, out of sight: {char.ToLowerInvariant(text[0])}{text[1..]}" : text;
    }
    static string Long(Deed d, string what, string already, string over)
    {
        string text = (d.Already ? already : what) + (d.Already ? "" : At(d));
        if (d.Until < 0) return text + ".";
        string end = d.End switch { How.Escaped => " Escaped.", How.Bought => " Bought free.", How.Bailed => " Bailed out.", How.Released => " Let go.", How.Freed => " Set free.", _ => "" };
        // Both ends watched: a length. Otherwise only what is certain.
        if (d.EndSince >= 0)
        {
            long sure = d.EndSince - d.Time;
            return $"{text}{(sure >= 60 ? $" for at least {Length(sure)}" : "")}. Nobody saw the end of it: {over} by {Day(d.Until)}.{end}";
        }
        return $"{text}{(d.Seen ? " for " : " for at least ")}{Length(d.Until - d.Time)}.{end}";
    }

    internal static string Now(Person p, bool here)
    {
        if (p.Dead) return "Dead";
        if (p.Gone) return "Gone from the world";
        string state = p.Open(Kind.Down) >= 0 ? "out cold" : p.Open(Kind.Caged) >= 0 ? "behind bars" : p.Open(Kind.Enslaved) >= 0 ? "in chains" : "";
        return here ? state.Length > 0 ? Upper(state) : "Alive, nearby" : state.Length > 0 ? $"Not nearby. {Upper(state)} when last seen" : "Not nearby";
    }

    // Who this is, in two or three sentences.
    internal static string About(Person p, long time)
    {
        var s = new StringBuilder();
        if (p.Race.Length > 0) s.Append(Upper(p.Race)).Append(p.Mine || p.Side.Length == 0 ? p.Mine ? ", one of yours." : "." : $", with {p.Side}.");
        s.Append(s.Length > 0 ? " " : "").Append($"First met on {Day(p.FirstAt)}");
        if (p.Meetings > 0 && !p.Mine) s.Append(p.Meetings == 1 ? ", met once more since" : $", met {p.Meetings} times since");
        s.Append('.');
        int lost = p.Life.Count(d => d.Kind == Kind.LimbLost), caged = p.Life.Count(d => d.Kind == Kind.Caged), chained = p.Life.Count(d => d.Kind == Kind.Enslaved);
        var sums = new List<string>();
        if (lost > 0) sums.Add($"lost {Of(lost, "limb")}");
        if (p.Knockouts > 0) sums.Add(p.Knockouts == 1 ? "been knocked out once" : $"been knocked out {p.Knockouts} times");
        if (caged > 0) sums.Add(caged == 1 ? "been behind bars once" : $"been behind bars {caged} times");
        if (chained > 0) sums.Add("been a slave");
        if (sums.Count > 0) s.Append(p.Dead ? " Had " : " Has ").Append(sums.Count == 1 ? sums[0] : string.Join(", ", sums.SkipLast(1)) + " and " + sums[^1]).Append('.');
        if (!p.Dead && !p.Mine && p.SeenAt >= 0 && time - p.SeenAt >= 3600) s.Append($" Last seen {Length(time - p.SeenAt)} ago{(p.Town.Length > 0 ? $", around {p.Town}" : "")}.");
        return s.ToString();
    }

    internal static List<Chapter> Chapters(Person p)
    {
        var all = new List<Chapter>();
        var now = new List<StoryEvent>();
        string title = "How it began";
        void Turn(string next) { if (now.Count > 0) all.Add(new(title, now)); (title, now) = (next, new()); }
        foreach (var d in p.Life)
        {
            if (d.Kind == Kind.Joined) Turn("In your squad");
            else if (d.Kind is Kind.Side or Kind.LeftSquad) Turn(d.What.Length > 0 ? "With " + d.What : "On their own");
            else if (d.Kind == Kind.Enslaved) Turn("In chains");
            else if (d.Kind == Kind.Died) Turn("The end");
            else if (title == "In chains" && p.Life.Any(x => x.Kind == Kind.Enslaved && x.Until >= 0 && x.Until <= d.Time)) Turn("Free again");
            now.Add(new(d.Time, Say(d)));
        }
        Turn("");
        return all;
    }

    // What a witness says about it. From far away nobody can tell who did it, and nobody claims to.
    internal static string Saw(Account a, long time)
    {
        var d = a.Deed;
        string who = a.Name.Length > 0 ? a.Name : "Somebody", by = Who(d), when = Length(time - d.Time);
        string what = d.Kind switch
        {
            Kind.Died => d.How == How.Executed ? $"{who} was put to death{At(d)}" : d.How == How.Eaten ? $"{who} was eaten{At(d)}" : $"{who} died{At(d)}",
            Kind.LimbLost => $"{who} lost the {d.What}{At(d)}",
            Kind.Caged => $"{who} was locked up{At(d)}",
            Kind.Enslaved => $"they put {who} in chains{At(d)}",
            _ => $"something happened to {who}{At(d)}"
        };
        string blame = a.Near ? by.Length > 0 ? $"It was {by}. I was close enough to be sure." : "I was right there, and I couldn't tell you who did it." : "I was too far off to see who did it.";
        return $"{Upper(what)}, {when} ago. {blame}";
    }
}

public sealed partial class Chronicle
{
    // True when the answer is known, including "nobody by that id".
    public bool TryRead(ulong id, out Story? story)
    {
        story = null;
        if (!Monitor.TryEnter(Gate)) return false;
        try
        {
            if (Blocked || !Book.People.TryGetValue(id, out var p)) return true;
            var events = p.Life.Select(d => new StoryEvent(d.Time, Tell.Say(d))).Reverse().ToArray();
            // Everybody this story names, so the reader can go on to them.
            var others = new Dictionary<ulong, Mention>();
            void Add(ulong who, string name, string why) { if (who != 0 && who != id && Book.People.ContainsKey(who)) others.TryAdd(who, new(who, name, why)); }
            foreach (var t in p.Bonds) Add(t.With, t.Name, t.Bond == Bond.Carried ? "carried them" : "was there too");
            foreach (var d in p.Life.AsEnumerable().Reverse()) Add(d.By, d.ByName, d.Kind switch { Kind.Died => "killed them", Kind.LimbLost or Kind.LimbCrushed => $"took the {d.What}", Kind.Down => "knocked them out", Kind.Caged => "locked them up", _ => "in this story" });
            foreach (var a in p.Saw.AsEnumerable().Reverse()) Add(a.About, a.Name, a.Deed.Kind == Kind.Died ? "saw them die" : "saw what happened");
            bool here = present.ContainsKey(id);
            story = new(id, p.Name, Tell.Now(p, here), Tell.About(p, Book.Time), p.Pinned, answers.Contains(id), p.Folded, events, Tell.Chapters(p), others.Values.ToArray());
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
            if (Blocked) return true;
            var found = new PriorityQueue<(Person P, Deed D), (long, ulong)>();
            foreach (var p in Book.People.Values)
            {
                if (!p.Eventful) continue;
                for (int i = p.Life.Count - 1; i > 0; i--)
                {
                    var d = p.Life[i];
                    if (found.Count >= limit && found.TryPeek(out _, out var least) && d.Time < least.Item1) break;
                    if (d.Kind is Kind.Begins or Kind.Down || d.Already) continue;
                    found.Enqueue((p, d), (d.Time, p.Id));
                    if (found.Count > limit) found.Dequeue();
                }
            }
            var list = new List<WorldEvent>();
            while (found.TryDequeue(out var x, out _)) list.Add(new(x.P.Id, x.P.Name, new(x.D.Time, Tell.Say(x.D))));
            list.Reverse();
            events = list;
            return true;
        }
        finally { Monitor.Exit(Gate); }
    }

    public bool TryPeople(out IReadOnlyList<Someone> people)
    {
        people = [];
        if (!Monitor.TryEnter(Gate)) return false;
        try
        {
            if (Blocked) return true;
            people = Book.People.Values.Select(p => new Someone(p.Id, p.Name, Tell.Now(p, present.ContainsKey(p.Id)), p.Mine ? "your squad" : p.Side, p.Life.Count - 1 + p.Folded,
                present.ContainsKey(p.Id), p.Mine, p.Dead, p.Pinned, p.Last)).ToArray();
            return true;
        }
        finally { Monitor.Exit(Gate); }
    }

    // Who somebody is in this session, when they are here.
    internal CharacterId? TryWho(ulong id)
    {
        if (!Monitor.TryEnter(Gate)) return null;
        try { return present.TryGetValue(id, out var h) ? h.Who : null; }
        finally { Monitor.Exit(Gate); }
    }

    // Following somebody only changes what this mod keeps and tells. Null when busy.
    public bool? Follow(ulong id, bool on)
    {
        if (!Monitor.TryEnter(Gate, 50)) return null;
        try
        {
            if (Blocked || !Book.People.TryGetValue(id, out var p) || on && !p.Pinned && Book.People.Values.Count(x => x.Pinned) >= Book.Pins) return false;
            p.Pinned = on;
            return true;
        }
        finally { Monitor.Exit(Gate); }
    }
}
