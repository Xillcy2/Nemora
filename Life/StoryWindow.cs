using System.Globalization;
using System.Text;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Modding;
using Meitou.Simulation;

namespace Nemora;

// Reads stories and shows them. Interface thread only. Queues no commands and changes nothing in the world.
internal static class StoryWindow
{
    internal const string WindowId = "story";
    const string Screen = "mod:Nemora:" + WindowId, Root = "NemoraRoot", Tabs = "NemoraTabs", View = "View";
    internal const string Search = "NemoraSearch", Folk = "NemoraPeople", Total = "NemoraTotal", Face = "NemoraFace", Title = "NemoraName", About = "NemoraAbout",
        FollowIt = "NemoraFollow", AskIt = "NemoraAsk", Life = "NemoraLife", Others = "NemoraOthers", OthersHead = "NemoraOthersHead", News = "NemoraNews", NewsEmpty = "NemoraNewsEmpty";
    internal static readonly string[] Filters = ["All", "Nearby", "Your squad", "Followed", "Dead"];
    const float Width = 820, Height = 600;
    const string TextSkin = "Kenshi_TextBoxEmptySkin", Gold = "#D8B25E", Plain = "#E0D6BD", Grey = "#A39C8C",
        // Lists are drawn on paper: dark ink reads there, and pale grey does not.
        Bright = "#FFE09A", Ink = "#241F1A";
    static readonly Dictionary<string, string> Look = new(StringComparer.Ordinal)
    {
        ["FontName"] = "Kenshi_StandardFont_Large", ["TextAlign"] = "Left Top", ["TextColour"] = "0.88 0.84 0.74",
        ["WordWrap"] = "true", ["MultiLine"] = "true"
    };

    static ModContext? context;
    static Options options = new();
    static bool wanted;
    static int tab = -1, filter;
    static ulong shown;
    static Chronicle? source;
    static long read;
    static string search = "", life = "", problem = "";
    static Story? story;
    static CharacterId? face;
    static List<UiListItem> folk = [], news = [], others = [];
    static int total;
    // Whoever the character panel showed last: the key opens that story.
    static (ulong Id, long At) panel;
    // The panel and the menu ask every frame. One small answer per person is kept and refreshed twice a second.
    static (ulong Id, long At, Story? Story) line, other;

    internal static void Register(ModContext c, Options o)
    {
        (context, options) = (c, o);
        c.AddWindow(WindowId, MyGuiReader.ParseLayout(Layout()), Bind, Act);
        c.AddFrame(Frame);
        c.AddUi(new Extension());
        c.AddKeyAction("stories", "Life stories", _ => { if (Environment.TickCount64 - panel.At < 1000) OpenPerson(panel.Id); else OpenPeople(); });
    }

    internal static void OpenPeople() => (tab, wanted, read) = (0, true, 0);
    static void OpenPerson(ulong id) => (shown, tab, wanted, read) = (id, 1, true, 0);

    static void Frame(ModFrame f)
    {
        // Another world: whatever was open belongs to the one before.
        if (!ReferenceEquals(Chronicle.Current, source))
        {
            (shown, source, read, life, problem, search, filter, story, face, line, other, panel) = (0, Chronicle.Current, 0, "", "", "", 0, null, null, default, default, default);
            (folk, news, others) = ([], [], []);
            if (context is { } open && open.Interface.IsWindowOpen(WindowId)) open.Interface.CloseWindow(WindowId);
            wanted = false;
        }
        if (!wanted || context is not { } c || f.TitleOpen || f.ModalOpen) return;
        wanted = false;
        if (!c.Interface.IsWindowOpen(WindowId)) c.Interface.OpenWindow(WindowId);
    }

    static IEnumerable<UiCharacterLine> PanelLines(UiCharacterContext now)
    {
        var person = now.Character.LastingId;
        if (person.IsNone || Known(person.Value) is not { } s) return [];
        panel = (person.Value, Environment.TickCount64);
        ulong id = person.Value;
        return options.ShowLine ? [new UiCharacterLine("Life story", Count(s), Tooltip: s.Events.Count > 0 ? Row(s.Events[0]) : "Read this person's story.", Press: () => OpenPerson(id))] : [];
    }

    // Only in the menu a held right click opens. The selected character has no menu of its own, and must not get one.
    static IEnumerable<UiMenuVerb> MenuRows(UiMenuContext menu)
    {
        var person = menu.Target.LastingId;
        if (!options.ShowRow || person.IsNone || menu.Selected.Count == 0 || menu.Selected.Contains(menu.Target.Id) || Known(person.Value) is not { } s) return [];
        ulong id = person.Value;
        var rows = new List<UiMenuVerb> { new("Life story", () => OpenPerson(id)), new(s.Followed ? "Unfollow story" : "Follow their story", () => Follow(id, !s.Followed)) };
        if (s.CanAsk) rows.Add(new("What did you see?", () => Ask(id)));
        return rows;
    }

    static void Follow(ulong id, bool on)
    {
        if (Chronicle.Current?.Follow(id, on) == false && on) Chronicle.Notices.Enqueue($"You already follow {Book.Pins} people.");
        (line, other, read) = (default, default, 0);
    }
    static void Ask(ulong id)
    {
        if (Chronicle.Current?.Ask(id) is not { Length: > 0 } said) return;
        if (context is { } c && c.Interface.IsWindowOpen(WindowId)) c.Interface.CloseWindow(WindowId);
        Stage.Answer(said);
    }

    static Story? Known(ulong id)
    {
        if (Chronicle.Current is not { } people) return null;
        long now = Environment.TickCount64;
        int at = id == line.Id ? 0 : id == other.Id ? 1 : -1;
        var kept = at == 0 ? line : other;
        if (at >= 0 && now - kept.At <= 500) return kept.Story;
        if (!people.TryRead(id, out var s)) return at >= 0 ? kept.Story : null;
        // Two people can be asked about in one frame: the one in the panel and the one under the pointer.
        if (at == 0) line = (id, now, s); else if (at == 1) other = (id, now, s); else (line, other) = ((id, now, s), line);
        return s;
    }

    static string Number(long n) => n == 1 ? "1 event" : $"{n} events";
    // The first entry only marks when the record began.
    static string Count(Story s) => s.Untold + s.Events.Count - 1 is > 0 and var n ? Number(n) : "Read";
    static string Row(StoryEvent e) => $"{e.When}   {e.Text}";

    internal static string Page(Story s)
    {
        var text = new StringBuilder();
        foreach (var c in s.Chapters)
        {
            text.Append(text.Length > 0 ? "\n" : "").Append(Gold).Append(c.Title).Append('\n');
            foreach (var e in c.Events) text.Append(Grey).Append(e.When).Append(' ').Append(Plain).Append(e.Text).Append('\n');
        }
        if (s.Untold > 0) text.Append('\n').Append(Grey).Append(s.Untold == 1 ? "One small event is left out." : $"{s.Untold} small events are left out.");
        return text.ToString();
    }

    internal static string Trouble(Chronicle? people) => people switch
    {
        null => "Nobody is being followed. Turn on Follow people's lives in Settings > Mods and restart the game.",
        { Blocked: true } => "The stories in this save cannot be read. They are kept as they are, and nothing new is recorded. To begin again with empty stories, use Start over in Settings > Mods.",
        _ => ""
    };

    internal static List<UiListItem> Rows(IReadOnlyList<Someone> all, int filter, string search, out int matching)
    {
        var words = search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var found = all.Where(p => filter switch { 1 => p.Here, 2 => p.Mine, 3 => p.Followed, 4 => p.Dead, _ => true } &&
                words.All(w => p.Name.Contains(w, StringComparison.OrdinalIgnoreCase) || p.Side.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(p => p.Followed).ThenByDescending(p => p.Mine).ThenByDescending(p => p.Events > 0).ThenByDescending(p => p.Last).ThenBy(p => p.Id).ToArray();
        matching = found.Length;
        return found.Take(400).Select(p => new UiListItem(p.Id.ToString(CultureInfo.InvariantCulture),
            $"{(p.Followed ? Bright : p.Dead ? Ink : "#FFFFFF")}{(p.Name.Length > 0 ? p.Name : "Unknown")}{Ink}{(p.Side.Length > 0 ? $"  {p.Side}" : "")}  {p.Now}{(p.Events > 0 ? $"  {Number(p.Events)}" : "")}")).ToList();
    }

    static void Refresh()
    {
        var people = Chronicle.Current;
        problem = Trouble(people);
        if (people == null || problem.Length > 0) { read = Environment.TickCount64; (folk, news, others, story, life) = ([], [], [], null, ""); return; }
        if (!people.TryPeople(out var all) || !people.TryRead(shown, out var s) || !people.TryRecent(80, out var events)) return;
        read = Environment.TickCount64;
        folk = Rows(all, filter, search, out total);
        news = events.Select((e, i) => new UiListItem($"{e.Id}:{i}", $"{Ink}{e.Event.When}  {Bright}{(e.Name.Length > 0 ? e.Name : "Unknown")}#FFFFFF  {e.Event.Text}")).ToList();
        (story, life) = (s, s == null ? "" : Page(s));
        others = s?.Others.Select(o => new UiListItem(o.Id.ToString(CultureInfo.InvariantCulture), $"{Bright}{o.Name}{Ink}  {o.Why}")).ToList() ?? [];
        face = s == null ? null : people.TryWho(shown);
    }

    static void Act(MyGuiEvent e)
    {
        switch (e.Widget, e.Action)
        {
            case (Search, "text"): (search, read) = (e.Text ?? "", 0); break;
            case (Folk or Others or News, "select" or "accept"):
                if (ulong.TryParse((e.Text ?? "").Split(':')[0], out ulong id)) { (shown, tab, read, unpick) = (id, 1, 0, e.Widget); }
                break;
            case (FollowIt, "click"): if (story is { } s) Follow(s.Id, !s.Followed); break;
            case (AskIt, "click"): if (story is { CanAsk: true } a) Ask(a.Id); break;
            case (_, "click"): if (e.Widget?.StartsWith("NemoraFilter") == true && int.TryParse(e.Widget[12..], out int n)) (filter, read) = (n, 0); break;
        }
    }
    static string? unpick;

    static void Bind(UiWindowBind w)
    {
        if (Environment.TickCount64 - read > 1000 || read == 0) Refresh();
        var b = w.Bindings;
        float scale = MathF.Max(0.1f, w.UiScale);
        float width = MathF.Floor(MathF.Min(Width * scale, w.ScreenSize.X - 24)), height = MathF.Floor(MathF.Min(Height * scale, w.ScreenSize.Y - 24));
        b.Positions[Root] = new UiRect(MathF.Floor((w.ScreenSize.X - width) / 2), MathF.Floor((w.ScreenSize.Y - height) / 2), width, height);
        b.Text[Root] = "Life stories";
        b.Lists[Folk] = folk;
        b.Lists[News] = news;
        b.Lists[Others] = others;
        for (int i = 0; i < Filters.Length; i++) b.Text["NemoraFilter" + i] = (i == filter ? Gold : Plain) + Filters[i];
        b.Text[Total] = problem.Length > 0 ? problem : folk.Count > 0 ? total > folk.Count ? $"The first {folk.Count} of {total}. Search to find others." : total == 1 ? "1 person" : $"{total} people"
            : search.Length > 0 || filter > 0 ? "Nobody here matches that." : "You have not met anybody yet.";
        b.Text[NewsEmpty] = problem.Length > 0 ? problem : news.Count > 0 ? "" : "Nothing has happened to anyone around you yet.";
        bool any = story != null;
        b.Text[Title] = any ? $"{Gold}{(story!.Name.Length > 0 ? story.Name : "Unknown")}{Plain}\n{story.Now}" : problem.Length > 0 ? problem : "Nobody chosen. Pick someone in the People list, or click Life story under a character's stats.";
        b.Text[About] = any ? story!.About : "";
        b.Text[OthersHead] = others.Count > 0 ? "In this story" : "";
        b.Text[FollowIt] = Plain + (story?.Followed == true ? "Stop following" : "Follow");
        b.Text[AskIt] = Plain + "What did you see?";
        if (!any) b.Hidden.Add(FollowIt);
        if (others.Count == 0) b.Hidden.Add(Others);
        if (story?.CanAsk != true) b.Hidden.Add(AskIt);
        if (face is { } who) b.Properties[Face] = new Dictionary<string, string> { ["PortraitOf"] = who.ToString() };
        else b.Hidden.Add(Face);
        b.Text[Life] = life;
        float wide = width * 0.98f * 0.565f - 30 * scale;
        float tall = b.TextHeight?.Invoke(new UiControl(Life, "TextBox", new UiRect(0, 0, wide, 100), life, "", TextSkin, true, Look, default)) ?? 0;
        b.Canvas[Life + View] = (0, MathF.Ceiling(tall + 12 * scale));
        // A row is only a way to a story. Clicking the same one again works too.
        if (unpick is { } list) { w.SelectItem(list, -1); unpick = null; }
        if (tab >= 0) { w.SelectTab(Tabs, tab); tab = -1; }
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
        void W(string type, string skin, string at, string name, string inside = "") => x.Append($"<Widget type=\"{type}\" skin=\"{skin}\" position_real=\"{at}\" name=\"{name}\">\n{inside}</Widget>\n");
        static string P(string key, string value) => $"<Property key=\"{key}\" value=\"{value}\"/>\n";
        string text = string.Concat(Look.Select(p => P(p.Key, p.Value))), small = string.Concat(Look.Select(p => P(p.Key, p.Key == "FontName" ? "Kenshi_StandardFont_Medium" : p.Value)));
        void Tab(string caption) => x.Append($"<Widget type=\"TabItem\" skin=\"\" position_real=\"0.01 0.075 0.98 0.915\">\n{P("Caption", caption)}");
        x.Append($"<Widget type=\"Window\" skin=\"Kenshi_WindowCX\" position=\"0 0 {Width} {Height}\" layer=\"Window\" name=\"{Root}\">\n");
        x.Append($"<Widget type=\"TabControl\" skin=\"Kenshi_TabControl\" position_real=\"0 0.012 1 0.982\" name=\"{Tabs}\">\n");
        Tab("People");
        W("EditBox", "Kenshi_EditBox", "0.015 0.015 0.27 0.06", Search, P("MaxTextLength", "40") + P("TextAlign", "Left VCenter"));
        for (int i = 0; i < Filters.Length; i++) W("Button", "Kenshi_Button1", FormattableString.Invariant($"{0.3 + i * 0.138:0.###} 0.015 0.132 0.06"), "NemoraFilter" + i, P("Caption", Filters[i]));
        W("ListBox", "Kenshi_ListBoxEmpty", "0.015 0.095 0.97 0.82", Folk);
        W("TextBox", TextSkin, "0.02 0.925 0.96 0.07", Total, small);
        x.Append("</Widget>\n");
        Tab("Story");
        W("ImageBox", "ImageBox", "0.015 0.015 0.15 0.215", Face);
        W("TextBox", TextSkin, "0.18 0.015 0.5 0.09", Title, text);
        W("TextBox", TextSkin, "0.18 0.11 0.5 0.13", About, small);
        W("Button", "Kenshi_Button1", "0.7 0.015 0.285 0.06", FollowIt);
        W("Button", "Kenshi_Button1", "0.7 0.085 0.285 0.06", AskIt);
        x.Append($"<Widget type=\"ScrollView\" skin=\"Kenshi_ScrollViewEmpty\" position_real=\"0.015 0.25 0.565 0.74\" name=\"{Life}{View}\">\n{P("CanvasAlign", "Left Top")}{P("VisibleHScroll", "false")}");
        x.Append($"<Widget type=\"TextBox\" skin=\"{TextSkin}\" position_real=\"0 0 1 1\" align=\"Stretch\" name=\"{Life}\">\n{text}</Widget>\n</Widget>\n");
        W("TextBox", TextSkin, "0.595 0.19 0.39 0.05", OthersHead, text);
        W("ListBox", "Kenshi_ListBoxEmpty", "0.595 0.25 0.39 0.74", Others);
        x.Append("</Widget>\n");
        Tab("Latest");
        W("ListBox", "Kenshi_ListBoxEmpty", "0.015 0.015 0.97 0.9", News);
        W("TextBox", TextSkin, "0.02 0.925 0.96 0.07", NewsEmpty, small);
        x.Append("</Widget>\n");
        return x.Append("</Widget>\n</Widget>\n</MyGUI>\n").ToString();
    }

    sealed class Extension : IUiExtension
    {
        public string Id => "Nemora.stories";
        public void Register(UiRegistration registration)
        {
            registration.AddCharacterPanelLines(PanelLines);
            registration.AddCharacterMenuVerbs(MenuRows);
            registration.AddKeyInput(Key);
        }
    }
}
