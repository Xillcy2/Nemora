using System.Reflection;
using Meitou.Modding;
using Meitou.Simulation;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("LifeTests")]
namespace Nemora;

public sealed class Options : DialogueUnframed.DialogueSettings
{
    [Setting("Follow people's lives", Hint = "Records what happens to the people around you and to your own squad: up to 1,000 of them. Restart the game after changing this. Off keeps the stories already recorded.")]
    public bool Track { get; set; } = true;

    [Setting("Show the line in the character panel", Hint = "The Life story line under a character's stats. Click it to read the story.")]
    public bool ShowLine { get; set; } = true;

    [Setting("Show the rows in the right-click menu", Hint = "Life story, Follow and What did you see? when you hold the right mouse button on someone.")]
    public bool ShowRow { get; set; } = true;

    [Setting("Story moments", Hint = "People near you say a line about what they went through, and the camera goes to them for it. Never during a fight. Escape or moving the camera ends one.")]
    public bool Moments { get; set; } = true;

    [Setting("How often", Options = ["Very often", "Often", "Sometimes", "Rarely"], VisibleWhen = "Moments", Hint = "The shortest time between two quiet moments: about 25 seconds, 1 minute, 2 and a half minutes or 7 minutes. After something happened it can be sooner.")]
    public string HowOften { get; set; } = "Often";

    [Setting("Scenes between two people", VisibleWhen = "Moments", Hint = "Two people who stand together sometimes talk to each other, and the view goes from one to the other.")]
    public bool Pairs { get; set; } = true;

    [Setting("Closing scenes", VisibleWhen = "Moments", Hint = "When someone with a long story dies near you, a short scene looks back on their life once the fight is over.")]
    public bool Closings { get; set; } = true;

    [Setting("Tell me when someone I follow is near", Hint = "A short notice when you cross paths again with someone you chose to follow.")]
    public bool Tellme { get; set; } = true;

    [Setting("Life stories", Button = "Open", Hint = "Opens the window with everyone you have met.")]
    public Action Open { get; } = StoryWindow.OpenPeople;

    [Setting("Start over", Button = "Erase", Hint = "Only works when NEMORA says the stories in this save cannot be read. Starts empty stories in the running game. Your save files change only when you save.")]
    public Action StartOver { get; } = () => Chronicle.Current?.RequestStartOver();
}

public sealed class Entry : IMod
{
    public void Initialize(ModContext context)
    {
        var options = new Options();
        context.AddSettings(options);
        bool on = options.Track;
        var data = context.Population;
        // Switched off, nothing listens to the game at all and the stories in the save stay as they are.
        context.AddSystem("chronicle", _ => on ? new Chronicle(context.Log, new Realm(data)) : new Record(context.Log), SystemAnchor.End);
        StoryWindow.Register(context, options);
        // The separate Dialogue Unframed wins when it is enabled, so there is never a second one.
        options.Unframed = !context.HasDependency("DialogueUnframed");
        if (options.Unframed) DialogueUnframed.Built.Start(context, options);
        else context.Log("Using the separate Dialogue Unframed.");
        Stage.Register(context, options);
    }
}

// The interface side: hands scenes to Dialogue Unframed when the player is free to look. The built-in copy, or the separate mod found by name.
internal static class Stage
{
    const int Patience = 12000;
    static Func<bool>? available, busy;
    static Func<CharacterId, string, string, float, bool>? show;
    static Func<CharacterId[], string[], string[], float[], bool>? scene;
    static Action? stop;
    static bool looked, mine, small;
    static int stirs, tried;
    static long again, last;
    static Scene? trying;
    static readonly Queue<Shot> rest = new();
    static (Shot[] Shots, long Until)? asked;
    static Options options = new();
    static Action<string>? log;

    internal static void Register(ModContext c, Options o)
    {
        (options, log) = (o, c.Log);
        if (o.Unframed)
        {
            looked = true;
            (available, busy) = (() => DialogueUnframed.Moments.Available, () => DialogueUnframed.Moments.Busy);
            (show, scene, stop) = (DialogueUnframed.Moments.Show, DialogueUnframed.Moments.ShowScene, () => DialogueUnframed.Moments.Stop());
        }
        c.AddFrame(Frame);
    }

    static void Look()
    {
        looked = true;
        foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (a.GetName().Name != "DialogueUnframed" || a.GetType("DialogueUnframed.Moments") is not { } t) continue;
            const BindingFlags f = BindingFlags.Public | BindingFlags.Static;
            if (t.GetProperty("Available", f)?.GetMethod is not { } on || t.GetProperty("Busy", f)?.GetMethod is not { } b ||
                t.GetMethod("Show", f, [typeof(CharacterId), typeof(string), typeof(string), typeof(float)]) is not { } s || t.GetMethod("Stop", f, []) is not { } end) return;
            (available, busy) = (on.CreateDelegate<Func<bool>>(), b.CreateDelegate<Func<bool>>());
            (show, stop) = (s.CreateDelegate<Func<CharacterId, string, string, float, bool>>(), end.CreateDelegate<Action>());
            // Version 2.4 and later go straight from one speaker to the next. Before that the lines follow each other one by one.
            scene = t.GetMethod("ShowScene", f, [typeof(CharacterId[]), typeof(string[]), typeof(string[]), typeof(float[])])?.CreateDelegate<Func<CharacterId[], string[], string[], float[], bool>>();
        }
    }

    // Asked for by the player: it comes at once, or as a notice when the view cannot go there.
    internal static void Answer(Shot[] shots) => asked = (shots, Environment.TickCount64 + 4000);

    static float Seconds(string text) => 2.6f + .06f * text.Length;
    static bool Play(Shot[] s)
    {
        if (scene != null) return scene(s.Select(x => x.Who).ToArray(), s.Select(x => x.Name).ToArray(), s.Select(x => x.Text).ToArray(), s.Select(x => Seconds(x.Text)).ToArray());
        if (!show!(s[0].Who, s[0].Name, s[0].Text, Seconds(s[0].Text))) return false;
        foreach (var x in s[1..]) rest.Enqueue(x);
        return true;
    }

    static void Frame(ModFrame f)
    {
        if (f.TitleOpen) return;
        if (!looked) Look();
        while (Chronicle.Notices.TryDequeue(out var notice)) if (options.Tellme) f.Notify(notice);
        if (Chronicle.Asked.TryDequeue(out var square))
            Chronicle.Regions[square] = f.RegionNameAt(new((square.Item1 + .5f) * Chronicle.Square, 0, (square.Item2 + .5f) * Chronicle.Square)) ?? "";
        Chronicle.Gap = options.HowOften switch { "Very often" => 20000, "Sometimes" => 120000, "Rarely" => 300000, _ => 45000 };
        bool able = show != null && available!();
        (Chronicle.Speaking, Chronicle.Pairs, Chronicle.Closings) = (options.Moments && able, options.Pairs, options.Closings);
        long now = Environment.TickCount64;
        int step = (int)Math.Clamp(now - last, 0, 250);
        last = now;
        bool Closed() => f.ModalOpen || f.DialogueOpen || f.BuildModeActive || f.ContextMenuOpen || f.Steering || f.PhotoModeActive || f.TextInputFocused || !f.UiVisible;

        if (mine && !busy!()) mine = rest.Count > 0;
        // Nothing may hold the view while the player's people are in danger.
        if (mine && (Chronicle.Fighting || small && Volatile.Read(ref Chronicle.Stirs) != stirs)) { stop!(); mine = false; rest.Clear(); }
        if (rest.Count > 0 && !busy!())
        {
            var next = rest.Dequeue();
            if (!Closed()) show!(next.Who, next.Name, next.Text, Seconds(next.Text));
            return;
        }
        if (asked is { } a)
        {
            if (able && !Closed() && !busy!() && Play(a.Shots)) { (asked, mine, small, stirs) = (null, true, false, Chronicle.Stirs); Logged(Topic.Asked, a.Shots); }
            else if (now > a.Until || !able) { asked = null; f.Notify($"{a.Shots[0].Name}: {string.Join(" ", a.Shots.Select(s => s.Text))}"); }
            return;
        }
        if (Chronicle.Next is not { } waiting) { trying = null; return; }
        if (!ReferenceEquals(trying, waiting)) (trying, tried) = (waiting, 0);
        // A paused game or an open window costs a scene nothing: it is still there after.
        if (f.Paused || Chronicle.Fighting || Closed() || busy!()) return;
        tried += step;
        if (tried > Patience) { Chronicle.Refuse(waiting); return; }
        // Nobody in a clear view just now: once a second, since both they and the view move.
        if (now < again) return;
        again = now + 1000;
        if (!Play(waiting.Shots)) return;
        (mine, small, stirs) = (true, waiting.Small, Volatile.Read(ref Chronicle.Stirs));
        Logged(waiting.Topic, waiting.Shots);
        Chronicle.Shown(waiting);
    }
    static void Logged(Topic topic, Shot[] shots) => log?.Invoke($"Story moment, {topic}: {string.Join(" / ", shots.Select(s => $"{s.Name}: {s.Text}"))}");
}
