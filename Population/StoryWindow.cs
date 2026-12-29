using System.Text;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Modding;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("PopulationTests")]
namespace Nemora;

// Reads stories and shows them. Host thread only. Queues no commands and changes nothing in the world.
internal static class StoryWindow
{
    internal const string WindowId = "story";
    const string Screen = "mod:Nemora:" + WindowId, Root = "NemoraRoot", Tabs = "NemoraTabs", View = "View";
    internal const string One = "NemoraOne", All = "NemoraAll";
    const float Width = 560, Height = 520;
    const string TextSkin = "Kenshi_TextBoxEmptySkin";
    static readonly Dictionary<string, string> Look = new(StringComparer.Ordinal)
    {
        ["FontName"] = "Kenshi_StandardFont_Large", ["TextAlign"] = "Left Top", ["TextColour"] = "0.88 0.84 0.74",
        ["WordWrap"] = "true", ["MultiLine"] = "true"
    };

    static ModContext? context;
    static PopulationOptions options = new();
    static bool wanted;
    static int tab = -1;
    static ulong shown;
    static Population? source;
    static long read;
    static string one = "", all = "";
    // Whoever the character panel showed last: the key opens that story.
    static (ulong, long) panel;
    static ulong panelId => panel.Item1;
    static long panelAt => panel.Item2;
    // The panel and the menu ask every frame. One small answer per person is kept and refreshed twice a second.
    static (ulong Id, long At, UiCharacterLine? Line) line, other;

    internal static void Register(ModContext c, PopulationOptions o)
    {
        context = c;
        options = o;
        c.AddWindow(WindowId, MyGuiReader.ParseLayout(Layout()), Bind);
        c.AddFrame(Frame);
        c.AddUi(new Extension());
        c.AddKeyAction("stories", "Life stories", _ => { if (Environment.TickCount64 - panelAt < 1000) OpenPerson(panelId); else OpenRecent(); });
    }

    internal static void OpenRecent() => (tab, wanted, read) = (1, true, 0);
    static void OpenPerson(ulong id) => (shown, tab, wanted, read) = (id, 0, true, 0);

    static void Frame(ModFrame f)
    {
        // Another world: whatever was open belongs to the one before.
        if (!ReferenceEquals(Population.Current, source))
        {
            (shown, source, read, one, all, line, other, panel) = (0, Population.Current, 0, "", "", default, default, default);
            if (context is { } open && open.Interface.IsWindowOpen(WindowId)) open.Interface.CloseWindow(WindowId);
            wanted = false;
        }
        if (!wanted || context is not { } c || f.TitleOpen || f.ModalOpen) return;
        wanted = false;
        if (!c.Interface.IsWindowOpen(WindowId)) c.Interface.OpenWindow(WindowId);
    }

    static IEnumerable<UiCharacterLine> Lines(UiCharacterContext shownNow)
    {
        var person = shownNow.Character.LastingId;
        if (person.IsNone || Known(person.Value) is not { } known) return [];
        panel = (person.Value, Environment.TickCount64);
        return options.ShowLine ? [known] : [];
    }

    // Only in the menu a held right click opens. The selected character has no menu of its own, and must not get one.
    static IEnumerable<UiMenuVerb> Rows(UiMenuContext menu)
    {
        var person = menu.Target.LastingId;
        if (!options.ShowRow || person.IsNone || menu.Selected.Count == 0 || menu.Selected.Contains(menu.Target.Id) ||
            Known(person.Value) == null) return [];
        ulong id = person.Value;
        return [new UiMenuVerb("Life story", () => OpenPerson(id))];
    }

    static UiCharacterLine? Known(ulong id)
    {
        if (Population.Current is not { } people) return null;
        long now = Environment.TickCount64;
        int at = id == line.Id ? 0 : id == other.Id ? 1 : -1;
        var kept = at == 0 ? line : other;
        if (at >= 0 && now - kept.At <= 500) return kept.Line;
        if (!people.TryRead(id, out var story)) return at >= 0 ? kept.Line : null;
        var fresh = (id, now, story == null ? null : new UiCharacterLine("Life story", Count(story), Tooltip: Latest(story), Press: () => OpenPerson(id)));
        // Two people can be asked about in one frame: the one in the panel and the one under the pointer.
        if (at == 0) line = fresh; else if (at == 1) other = fresh; else (line, other) = (fresh, line);
        return fresh.Item3;
    }

    // The first entry only marks when the record began.
    static string Count(Story s)
    {
        long n = s.Untold + s.Events.Count(e => e.Text != Population.Beginning);
        return n <= 0 ? "Read" : n == 1 ? "1 event" : $"{n} events";
    }
    static string Latest(Story s) => s.Events.Count > 0 ? Row(s.Events[0]) : "Read this person's story.";
    static string Row(StoryEvent e) => e.When is { } when ? $"{when}   {e.Text}" : $"Earlier   {e.Text}";

    internal static string Page(Story? story, string? problem)
    {
        if (problem != null) return problem;
        if (story == null) return "Nobody chosen.\n\nSelect someone and click Life story under their stats.";
        var text = new StringBuilder(story.Name.Length > 0 ? story.Name : "Unknown").Append('\n').Append(story.Now).Append("\n\n");
        foreach (var e in story.Events) text.Append(Row(e)).Append('\n');
        if (story.Untold > 0) text.Append(story.Untold == 1 ? "\nOne older event is no longer listed." : $"\n{story.Untold} older events are no longer listed.");
        if (story.Incomplete) text.Append("\nSomething changed while nobody was watching, so part of this story is missing.");
        return text.ToString();
    }

    internal static string Page(IReadOnlyList<WorldEvent> events, string? problem)
    {
        if (problem != null) return problem;
        if (events.Count == 0) return "Nothing has happened to anyone around you yet.";
        var text = new StringBuilder();
        foreach (var e in events) text.Append(e.Event.When).Append("   ").Append(e.Name.Length > 0 ? e.Name : "Unknown").Append(": ").Append(e.Event.Text).Append('\n');
        return text.ToString();
    }

    internal static string? Problem(Population? people) => people switch
    {
        null => "Nobody is being followed. Turn on Follow people's lives in Settings > Mods and restart the game.",
        { Blocked: true } => "The stories in this save cannot be read. They are kept as they are, and nothing new is recorded.\n\nTo begin again with empty stories, use Start over in Settings > Mods.",
        { Suspended: true } => "Recording stopped because too much happened at once.\n\nTo begin again with empty stories, use Start over in Settings > Mods.",
        _ => null
    };

    static void Bind(UiWindowBind w)
    {
        var people = Population.Current;
        long now = Environment.TickCount64;
        if (now - read > 1000 || read == 0)
        {
            var problem = Problem(people);
            string note = people?.Recovered == true ? "\n\nThe newest part of this save's stories was damaged. They continue from the save before it." : "";
            Story? story = null;
            IReadOnlyList<WorldEvent> events = [];
            if (problem != null || people!.TryRead(shown, out story) && people.TryRecent(60, out events))
                (read, one, all) = (now, Page(story, problem) + note, Page(events, problem) + note);
        }
        var b = w.Bindings;
        float scale = MathF.Max(0.1f, w.UiScale);
        float width = MathF.Floor(MathF.Min(Width * scale, w.ScreenSize.X - 24)), height = MathF.Floor(MathF.Min(Height * scale, w.ScreenSize.Y - 24));
        b.Positions[Root] = new UiRect(MathF.Floor((w.ScreenSize.X - width) / 2), MathF.Floor((w.ScreenSize.Y - height) / 2), width, height);
        b.Text[Root] = "Life stories";
        Fill(One, one);
        Fill(All, all);
        if (tab >= 0) { w.SelectTab(Tabs, tab); tab = -1; }

        void Fill(string name, string page)
        {
            b.Text[name] = page;
            float wide = width * 0.95f - 22 * scale;
            float tall = b.TextHeight?.Invoke(new UiControl(name, "TextBox", new UiRect(0, 0, wide, 100), page, "", TextSkin, true, Look, default)) ?? 0;
            b.Canvas[name + View] = (0, MathF.Ceiling(tall + 12 * scale));
        }
    }

    static bool Key(UiKeyInput key)
    {
        if (!key.Cancel || context is not { } c || !c.Interface.IsWindowOpen(WindowId)) return false;
        if (key.OpenScreens.Count == 0 || key.OpenScreens[^1] != Screen) return false;
        c.Interface.CloseWindow(WindowId);
        return true;
    }

    internal static string Layout()
    {
        var x = new StringBuilder("<MyGUI type=\"Layout\" version=\"3.2.0\">\n");
        x.Append($"<Widget type=\"Window\" skin=\"Kenshi_WindowCX\" position=\"0 0 {Width} {Height}\" layer=\"Window\" name=\"{Root}\">\n");
        x.Append($"<Widget type=\"TabControl\" skin=\"Kenshi_TabControl\" position_real=\"0 0.012 1 0.982\" name=\"{Tabs}\">\n");
        foreach (var (caption, body) in new[] { ("Story", One), ("Latest", All) })
        {
            x.Append("<Widget type=\"TabItem\" skin=\"\" position_real=\"0.01 0.08 0.98 0.91\">\n");
            x.Append($"<Property key=\"Caption\" value=\"{caption}\"/>\n");
            x.Append($"<Widget type=\"ScrollView\" skin=\"Kenshi_ScrollViewEmpty\" position_real=\"0.015 0.012 0.98 0.976\" name=\"{body}{View}\">\n");
            x.Append("<Property key=\"CanvasAlign\" value=\"Left Top\"/>\n<Property key=\"VisibleHScroll\" value=\"false\"/>\n");
            x.Append($"<Widget type=\"TextBox\" skin=\"{TextSkin}\" position_real=\"0 0 1 1\" align=\"Stretch\" name=\"{body}\">\n");
            foreach (var (key, value) in Look) x.Append($"<Property key=\"{key}\" value=\"{value}\"/>\n");
            x.Append("</Widget>\n</Widget>\n</Widget>\n");
        }
        return x.Append("</Widget>\n</Widget>\n</MyGUI>\n").ToString();
    }

    sealed class Extension : IUiExtension
    {
        public string Id => "Nemora.stories";
        public void Register(UiRegistration registration)
        {
            registration.AddCharacterPanelLines(Lines);
            registration.AddCharacterMenuVerbs(Rows);
            registration.AddKeyInput(Key);
        }
    }
}
