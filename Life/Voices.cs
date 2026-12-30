namespace Nemora;

internal enum Voice : byte { Grim, Dry, Proud, Soft, Wary }

internal static partial class Lines
{
    internal const int Voices = 5;
    const string Letters = "GDPSW";
    internal static Voice Of(string line) => (Voice)Letters.IndexOf(line[0]);

    // For life. The number is the person, the trade and the body tip the scale.
    internal static byte VoiceFor(ulong id, byte trade, bool robot)
    {
        //                 grim dry proud soft wary
        int[] w = robot ? [3, 4, 1, 1, 1] : (Meitou.Data.Gameplay.FundamentalType)trade switch
        {
            Meitou.Data.Gameplay.FundamentalType.LawEnforcement or Meitou.Data.Gameplay.FundamentalType.Military => [2, 2, 4, 1, 1],
            Meitou.Data.Gameplay.FundamentalType.Trader or Meitou.Data.Gameplay.FundamentalType.Diplomat => [1, 4, 1, 2, 2],
            Meitou.Data.Gameplay.FundamentalType.Slave => [3, 1, 1, 2, 3],
            Meitou.Data.Gameplay.FundamentalType.Bandit or Meitou.Data.Gameplay.FundamentalType.Slaver => [3, 2, 3, 0, 2],
            Meitou.Data.Gameplay.FundamentalType.Civilian => [1, 2, 1, 4, 2],
            _ => [2, 2, 2, 2, 2]
        };
        ulong x = id * 0x9E3779B97F4A7C15UL;
        int roll = (int)((x >> 33) % (ulong)w.Sum());
        for (byte v = 0; ; v++) if ((roll -= w[v]) < 0) return v;
    }

    internal static string Fill(string text, string detail = "", string ago = "", string place = "")
    {
        text = text.Replace("{limb}", detail).Replace("{name}", detail).Replace("{side}", detail).Replace("{ago}", ago).Replace("{place}", place);
        return text.Length > 0 ? char.ToUpperInvariant(text[0]) + text[1..] : text;
    }
    // A line that names something the record does not have cannot be said.
    internal static bool Fits(string line, string detail, string ago, string place) =>
        (detail.Length > 0 || !line.Contains("{limb}") && !line.Contains("{name}") && !line.Contains("{side}")) &&
        (ago.Length > 0 || !line.Contains("{ago}")) && (place.Length > 0 || !line.Contains("{place}"));

    // Two people: what the first one says, and the answer of each voice.
    internal enum Pair { SquadDay, SquadNight, After, Strangers, Shared }
    internal sealed record Talk(Pair When, string First, string Grim, string Dry, string Proud, string Soft, string Wary, string? Last = null)
    {
        internal string Answer(Voice v) => v switch { Voice.Grim => Grim, Voice.Dry => Dry, Voice.Proud => Proud, Voice.Soft => Soft, _ => Wary };
    }
    internal static readonly Talk[] Talks =
    [
        new(Pair.SquadDay, "If we could stop anywhere, where would you stop?",
            "Somewhere with a wall at my back and nobody left to bury.", "Anywhere with a chair. I'm not greedy.", "I wouldn't stop. That's how they catch you getting old.",
            "Somewhere green. I'd like to see something grow on purpose.", "Nowhere with only one door."),
        new(Pair.SquadDay, "Do you think anybody knows our names yet?",
            "Names go on graves. I'm in no hurry.", "The people we owe money do.", "They will.",
            "I know yours. That's a start.", "I hope not. I sleep better as nobody."),
        new(Pair.SquadDay, "What did you do before all this?",
            "Lost things. I still do. The scenery is better.", "Mostly this, but alone and with worse food.", "Waited for something worth doing.",
            "I honestly can't remember it hurting to laugh.", "Why? Who's asking?", "Just making talk. It's a long road."),
        new(Pair.SquadDay, "You're walking slower today.",
            "The ground's asking for me. I'm letting it wait.", "I'm letting the danger find you first.", "I'm setting a pace the rest of you can keep.",
            "I was looking at the light. You should look at the light.", "I'm listening. You all walk like a falling shelf."),
        new(Pair.SquadNight, "You awake?",
            "I'm always awake. It's the days I'm not sure about.", "No.", "Somebody has to be.",
            "Yes. Sit down. It's easier with two.", "I was awake before you moved."),
        new(Pair.SquadNight, "What do you think about, on watch?",
            "The ones who used to have this watch.", "Breakfast. Then second breakfast. Then whether we have breakfast.", "Tomorrow. I've got no use for the rest.",
            "Whether you're all warm enough.", "That rock. It wasn't there yesterday."),
        new(Pair.SquadNight, "Promise me something. If I don't make it, don't leave me out here.",
            "Everyone ends up out here. But I'll dig.", "I'd have to carry you. So make it.", "You'll make it. I've decided.",
            "I promise. And you promise me the same.", "Don't talk like that at night. Things listen.", "All right. All right. Go to sleep."),
        new(Pair.After, "Are you hurt?",
            "Not anywhere it shows.", "Only my opinion of us.", "They'd have to do better than that.",
            "I'm all right. Let me look at you first.", "Ask me when we've got a wall behind us."),
        new(Pair.After, "I thought that was it. I really thought that was it.",
            "One day you'll be right.", "So did I. I'd already picked out who gets my boots.", "It's not it until I say so.",
            "Me too. Hold on to something. It passes.", "It could still be. Keep your voice down."),
        new(Pair.After, "We should have seen them coming.",
            "We never do. Nobody does. That's what coming means.", "I did. I just hoped they were somebody else's.", "They should have seen us.",
            "We're standing here. Leave it at that for today.", "I said so. I said so an hour ago."),
        new(Pair.Strangers, "Quiet today.",
            "It was quiet before the last time, too.", "Don't. You'll wake it up.", "They know better than to try it while I'm here.",
            "Let's enjoy it. Come, sit.", "Too quiet. Who's that over there?"),
        new(Pair.Strangers, "Did you eat?",
            "I'm saving my hunger. It's all I own.", "I looked at some bread. We parted as friends.", "I eat when the work is done.",
            "Half. The other half's yours, if you want it.", "Why? What was wrong with it?"),
        new(Pair.Strangers, "Those ones there. New?",
            "New today. Gone tomorrow. Don't learn the names.", "New, or lost. It's the same walk.", "Let them look. We were here first.",
            "They look tired. Everyone looks tired when they get here.", "I've been counting them since they came in.", "Don't stare. They're staring back."),
        new(Pair.Strangers, "Do you ever think about leaving?",
            "Leaving's easy. It's arriving that kills people.", "Every morning. Then I remember walking.", "And let somebody else have this spot?",
            "Sometimes. Then I think of who I'd have to say goodbye to.", "Not so loud."),
        new(Pair.Shared, "I still think about {name}.",
            "So do I. It doesn't bring anybody back.", "{name} still owes me. I've stopped asking.", "{name} went down facing them. Remember that part.",
            "I know. I say the name sometimes. Just so somebody has.", "Not here. Not out loud.", "We were lucky. That's all it was."),
        new(Pair.Shared, "You never talk about that day. When {name} died.",
            "There's nothing in it to talk about.", "You were there. You'd correct me.", "We stood. That's all anyone needs to know.",
            "I'm afraid that if I start, I won't stop.", "I talk about it every night. You're asleep."),
        new(Pair.Shared, "If you hadn't been there, I'd have run. When it was {name}.",
            "Maybe you should have. Maybe we all should.", "I was behind you. I thought you were being brave.", "You didn't run. That's the only part that counts.",
            "I held on because you did. I never told you that.", "I had already picked the way out. For both of us."),
    ];

    // An eyewitness: how they start and how they stop. The middle comes from what they saw.
    internal static readonly string[] Opens =
    [
        "GI saw it. I'd rather not have.", "GYou want to know? Nobody ever wants to know after.", "DI was there. Front row. Nobody charged me for it.", "DI'll tell you once. The second time I start adding things.",
        "PI don't look away. So yes, I saw.", "PI was there, and I'll tell it the way it was.", "SI keep seeing it. Maybe it helps to say it.", "SI wish I'd done something. I only stood there.",
        "WKeep your voice down. Yes. I saw.", "WWho wants to know? All right. All right.",
    ];
    internal static readonly string[] Ends =
    [
        "GThat's all. It's always less than you'd think.", "GThen it was quiet, the way it gets.", "DThat's the whole of it. I left out the smell.", "DAnd then I went on with my day. What else is there?",
        "PThat's the truth. Tell anyone who says different to come to me.", "PRemember it properly, if you're going to remember it.", "SSomebody ought to know. Now you do.", "SI hope someone told their people.",
        "WYou didn't hear it from me.", "WThat's all I saw. That's all I'm going to have seen.",
    ];
}
