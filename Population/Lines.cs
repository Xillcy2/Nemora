namespace Nemora;

// Everything said in a story moment. {limb} is "left arm", {ago} "2 days", {name} the one who died, {side} a faction.
// What happened, and when, comes from the record. A line never says who did it, because that is not recorded.
// Any race may say any line, so nothing here bleeds, sweats, was born or has a mother.
internal static class Lines
{
    internal static bool Needs(Topic t) => t is Topic.Lost or Topic.LostOurs or Topic.Metal or Topic.DownOurs or Topic.Fallen or Topic.FallenOurs or Topic.Turned or
        Topic.PastLost or Topic.PastMetal or Topic.PastTurned or Topic.AgainLost or Topic.AgainMetal or Topic.OursLost or Topic.OursMetal;

    internal static string Fill(string line, string detail, string ago)
    {
        line = line.Replace("{limb}", detail).Replace("{name}", detail).Replace("{side}", detail).Replace("{ago}", ago);
        return line.Length > 0 ? char.ToUpperInvariant(line[0]) + line[1..] : line;
    }

    internal static string[] Of(Topic t) => t switch
    {
        Topic.Lost =>
        [
            "My {limb}. Where is my {limb}?",
            "That was my {limb}. I was using that.",
            "Look at it. Just lying there like it belongs to someone else.",
            "One {limb} short. And the day isn't even over.",
            "Don't look at the {limb}. Look at me. I'm still here.",
            "I keep trying to move it. It isn't there, and I keep trying.",
            "So this is how it goes. A piece at a time.",
            "I came out here with everything I had. Now I'm leaving a {limb} behind.",
            "Somebody pick that up. No. Leave it. What would I do with it?",
            "Remember this face. The rest of me keeps changing.",
        ],
        Topic.LostOurs =>
        [
            "It's gone, isn't it. The {limb}. Tell me straight.",
            "I'm all right. I'm not all right. Give me a minute.",
            "Don't stop for me. I can carry what's left.",
            "Well. That's one less thing to armour.",
            "I had plans for that {limb}.",
            "If anyone makes a joke about it, I get to make the first one.",
            "Find me something metal. I don't care what it looks like.",
            "Write it down somewhere. The day I lost the {limb}.",
            "I looked away for one moment. One.",
            "Still standing. Mostly.",
        ],
        Topic.Metal =>
        [
            "It clicks when I move it. I suppose I'll get used to that.",
            "New {limb}. Never gets cold. Never gets tired. Never feels like mine.",
            "The old {limb} ached before a dust storm. This one just waits.",
            "They fitted it in an afternoon. I'd been missing it a lot longer than that.",
            "Go on, look. Everyone looks.",
            "It's stronger than the one I had. I keep telling myself that.",
            "Half the desert is walking on somebody's spare parts. Now I am too.",
            "I squeezed a cup with it this morning. I don't have a cup any more.",
            "They can take this one off as well. This time I'll just buy another.",
            "Whoever wore this {limb} before me, I hope they went quietly.",
        ],
        Topic.Woke =>
        [
            "Still here. Nobody finished it.",
            "Who left me lying there? Who just walks past?",
            "I dreamed it was raining. It was only sand.",
            "Check the pockets. Check the... yes. Of course.",
            "I've woken up in worse places. Not many.",
            "How long was I down? What day is it?",
            "That should have been the end of me. I don't know what to do with the extra time.",
            "Someone wanted me on the ground. They got that much.",
            "The sun moved. I didn't.",
            "Up. Come on. Nobody carries you out here.",
        ],
        Topic.WokeOurs =>
        [
            "Did we win? Somebody tell me we won.",
            "You stayed. I thought I'd wake up alone.",
            "I'm up. Stop staring, I'm up.",
            "Everything hurts in a very organised way.",
            "I saw it coming. That's the worst part.",
            "Next time I'm standing behind somebody bigger.",
            "How long? No, don't tell me. Just tell me everyone's still here.",
            "I had the strangest dream. We were all rich.",
            "Every time I go down, the ground feels a little more familiar.",
            "Help me find my feet. Both of them, if we're lucky.",
        ],
        Topic.Freed =>
        [
            "The door opened. I waited for the trick. There wasn't one.",
            "I'd counted the bars so often I gave them names.",
            "It's too big out here. Give me a moment.",
            "You forget how far away a horizon is.",
            "I kept thinking about walking in a straight line. Just that. A straight line.",
            "They never even told me what I did.",
            "I'll sleep in the open tonight. In the wide, cold open.",
            "Every lock I pass now, I listen for it.",
            "A cage teaches you patience. I didn't ask to learn.",
            "I still wake up when I think I hear keys.",
        ],
        Topic.Joined =>
        [
            "All right. Your road, then. Mine wasn't going anywhere.",
            "I've followed worse. I've followed much worse.",
            "Don't expect speeches. Expect me to be there.",
            "I had a life before this. We can talk about it when we're not walking.",
            "You don't know what you've picked up. Neither do I, some days.",
            "So these are the people I'll probably die with. Hello.",
            "New faces. I'll learn the names of the ones who last.",
            "One condition. If I fall, somebody says my name out loud.",
            "I kept my things in one bag. I always thought I'd be leaving.",
            "Let's see how long this one lasts.",
        ],
        Topic.Turned =>
        [
            "I'm with {side} now. Don't ask me what I was yesterday.",
            "New colours. Same boots.",
            "{side}. Say it enough times and it starts to sound like home.",
            "Everybody out here has worn another badge. Some just hide it better.",
            "Yesterday they'd have shot at me. Today they share the fire.",
            "You pick a side, or a side picks you up off the ground.",
            "I didn't change. The flag did.",
            "Someone will call me a traitor for this. They can get in line.",
        ],
        Topic.Fallen =>
        [
            "They were talking a moment ago. Just now. They were talking.",
            "One of ours is down. And they're not getting up from it.",
            "I owed them a drink. I suppose I still do.",
            "Take the boots. They'd have taken yours.",
            "There goes someone who knew all my bad stories.",
            "Nobody say a word. Just let me look a while.",
            "The desert keeps everybody in the end.",
            "We came out with more people than this.",
            "That could have been me. It was a step away from being me.",
            "By tomorrow the sand will have forgotten. I won't.",
        ],
        Topic.FallenOurs =>
        [
            "{name} is dead. I don't know how to say it any other way.",
            "{name}. Come on. Get up. Please.",
            "Remember how {name} used to walk ahead? I kept looking for them there.",
            "We don't leave {name} here. Not like this.",
            "I'll carry {name}'s share. Nobody asks me to put it down.",
            "Somebody ought to say something. {name} would have known what.",
            "I was going to tell {name} something. It'll keep, now.",
            "Say it. Somebody say it out loud. {name} was one of us.",
            "One place too many at the fire tonight.",
            "I thought {name} would bury all of us.",
        ],
        Topic.Won =>
        [
            "Everybody still got everything? Count again.",
            "That was close. That was a lot closer than it looked.",
            "Not a scratch on us. I don't trust it.",
            "My hands are only shaking now. Why is it always after?",
            "Quiet. Listen to that. I love that sound.",
            "They thought we were easy. We used to be.",
            "Breathe. It's over. You can put it down now.",
            "One day somebody will ask how we got this far. Tell them we were lucky.",
            "Another one behind us. I've stopped counting how many are ahead.",
            "Did you see their faces? I'd like to stop seeing their faces.",
        ],
        Topic.Hurt =>
        [
            "We're alive. Look around. That's what alive costs.",
            "Bandages first. Feelings later.",
            "We won, I think. It's hard to tell from down here.",
            "Who's hurt? No, don't all shout. Who's hurt the worst?",
            "I've had enough of being brave for one day.",
            "Next time we run. I mean it. Next time we run.",
            "Is this everyone? Is this all of us?",
            "We paid for this stretch of sand. I hope somebody wants it.",
            "I'll be fine. Go and see to the others.",
            "Let's not tell this one the way it happened.",
        ],
        Topic.PastLost =>
        [
            "You're looking at the {limb}. Or at where it was. {ago} ago, since you're wondering.",
            "I still reach for things with my {limb}. It's been {ago}.",
            "Lost the {limb} {ago} ago. Some mornings I still count, just to be sure.",
            "People see what's missing. They never ask what's left.",
            "Some nights the {limb} hurts. The one that isn't there.",
            "I used to be quick. Ask anyone who knew me {ago} ago.",
            "It takes me longer to do everything now. Except lose my temper.",
            "I had two of these once. I was very careless about it.",
            "You learn who your friends are when you need a boot tied.",
            "They told me I'd never manage out here without a {limb}. That was {ago} ago.",
        ],
        Topic.PastMetal =>
        [
            "The {limb}? Metal, {ago} now. The rest of me is just as stubborn.",
            "Sand gets into it. I spend my evenings picking out the desert.",
            "I don't remember which hurt more. Losing the {limb} or paying for the new one.",
            "People ask if it's heavy. Everything's heavy out here.",
            "It doesn't tremble. That's how I know it isn't mine.",
            "Knock on it. Go on. Everyone wants to.",
            "It'll outlive me. Someone will be wearing this {limb} long after I'm gone.",
            "{ago} with this thing, and it still wakes up before I do.",
        ],
        Topic.PastCage =>
        [
            "I was behind bars {ago} ago. You never quite walk out of there.",
            "Small rooms. I don't do small rooms any more.",
            "I know what the sky costs. I went without it for a while.",
            "They let me out {ago} ago. I still ask before I open a door.",
            "You can tell who's been in a cage. We sit where we can see the way out.",
            "I used to think guards slept. They don't. They just stop caring.",
            "Freedom's mostly walking. Nobody mentions that.",
            "I learned one good thing in there. Nobody's coming. So start walking.",
        ],
        Topic.PastDown =>
        [
            "I was face down in the dirt {ago} ago. The view's better from up here.",
            "Somebody left me for dead {ago} ago. They ought to have checked.",
            "This mark? I'd tell you a better story if I'd been awake for it.",
            "I've been knocked down by people who are dead now. I think about that.",
            "I've got a dent that wasn't there {ago} ago.",
            "Out here you get up or you get robbed. I've done both.",
            "I was left there breathing. I still can't decide if that was kindness or laziness.",
            "Everybody falls down out here. I make a point of getting it over with early.",
            "I walk softer these days. I've met the ground.",
        ],
        Topic.PastTurned =>
        [
            "I wasn't always with {side}. Nobody is always anything.",
            "{ago} with {side}, and I still answer to the old name now and then.",
            "People I used to eat with would kill me for wearing this.",
            "{side} took me in. I try not to ask why.",
            "You'd be surprised what a coat can make people forget.",
            "I've stood on both sides of the same wall. The view's no better from either.",
        ],
        Topic.AgainLost =>
        [
            "We've passed each other before. I had more limbs then.",
            "You again. I was carrying one more {limb} the last time.",
            "Same face, one {limb} less. You remember me now?",
            "Take your time. I know. It's the {limb}. It throws everyone off.",
            "Funny, who you keep meeting out here. And how much of them is left.",
            "I'm harder to recognise than I was. You aren't.",
            "The desert took a {limb} and gave me back. I'd call that a poor trade.",
            "I wondered if I'd see you again. I wondered if you'd see the difference.",
        ],
        Topic.AgainMetal =>
        [
            "You remember me missing a {limb}. Well. Look what I found.",
            "Last time there was a gap here. Now there's this.",
            "I went away and had myself repaired. You look the same.",
            "Go on, say it. I look better this way.",
            "The face you know. The {limb} is new.",
            "Every time we meet there's a little less of me to lose.",
            "They built the {limb} back. The rest I had to do myself.",
        ],
        Topic.AgainDown =>
        [
            "You again. I was lying down for most of the last time.",
            "I know you. I never forget a face I've looked up at.",
            "Still walking around, both of us. What are the odds?",
            "You probably thought I was dead. So did I, for a while.",
            "We do keep running into each other.",
            "I got up. In case you ever wondered. I got up.",
            "This is a big desert. It keeps getting smaller.",
            "I remember this. You, over there. Me, about here. Then nothing.",
        ],
        Topic.AgainCage =>
        [
            "Didn't expect to see me on this side of the bars, did you?",
            "I've been away. Not by choice.",
            "They kept me a while. They didn't keep me for good.",
            "You look well. I've been indoors.",
            "I had a lot of time to think. Your face came up.",
            "I missed a few sunsets. Otherwise I'm just the same.",
        ],
        Topic.OursLost =>
        [
            "{ago} without the {limb}. I've stopped counting the days. That was a lie. {ago}.",
            "I dreamed I had the {limb} back. I was just waving with it. That was the whole dream.",
            "Do you ever think about where it ended up? The {limb}, I mean.",
            "I don't regret it. I'd just like to be asked, next time.",
            "We should save up. There's a shop somewhere with my {limb} hanging on a hook.",
            "You all carry a bit more because of me. I see it. I don't say it, but I see it.",
            "I'm getting good at this. I dropped only half of breakfast.",
            "Before you say anything, yes, I can still fight.",
        ],
        Topic.OursMetal =>
        [
            "The {limb} squeaked all night. Tell me nobody heard it.",
            "I hit someone with it. By accident. They're fine. Mostly.",
            "{ago}, and I finally stopped looking at it every morning.",
            "I used to know every scar on the old one. This one's all scratches.",
            "If I go down, somebody sell the {limb} and buy a round. I mean that.",
            "It holds the cold. I sit nearer the fire on that side.",
            "Honestly? I'd trade another one. Don't tell the others.",
        ],
        Topic.OursCage =>
        [
            "I still count things. Bars, posts, people. It's a habit from inside.",
            "Leave the door open tonight. Please. Just tonight.",
            "{ago} since I got out. I haven't slept through a night of it.",
            "If they ever take me again, don't come. No. Come. Of course come.",
            "You know what I missed? Being asked where we're going next.",
            "There was someone in the next cage. We never said a word. I think about them.",
            "I was sure you'd forgotten me in there. I'm sorry I thought it.",
        ],
        Topic.OursDown =>
        [
            "I keep thinking about that fight. I went left. Why did I go left?",
            "I went down, {ago} ago, and you were all still there when I got up. Thank you.",
            "My head still rings when it's quiet. So keep talking.",
            "You ever notice we only talk about the fights we walked away from?",
            "I'm not afraid of being hit. I'm afraid of not getting up in time.",
            "I've been practising. You won't have to carry me again.",
            "What did I miss while I was out? Nobody ever tells me.",
            "When I go down I always think the same thing. Not here. Somewhere nicer.",
            "One of these days we'll have a quiet week. I won't know what to do with it.",
        ],
        Topic.DownOurs =>
        [
            "{name} went down hard. Somebody look after {name}.",
            "I saw {name} fall. I couldn't get there.",
            "Has anyone checked on {name}?",
            "{name} looks bad. Tell me I'm wrong.",
            "Don't step over {name}. We don't do that.",
            "Get {name} off the ground before something smells us.",
            "Come on, {name}. You still owe me.",
            "If {name} doesn't get up, I'm not explaining it to the others.",
        ],
        Topic.OursDay =>
        [
            "You ever wonder what this place looked like before it looked like this?",
            "I've been counting ruins. I stopped at a number I didn't like.",
            "We walk and we walk, and the horizon just walks with us.",
            "Whoever drew the map of this place never had to cross it.",
            "Somebody lived here once. You can always tell. Nobody ever says who.",
            "If we find a river, I'm lying down in it. Don't try to stop me.",
            "One day we'll have a door. A real one. That closes.",
            "I had a plan for my life. It had a lot less sand in it.",
            "Keep an eye on the ridge. No reason. Just keep an eye on it.",
            "What do we do when we've got enough? Has anyone asked that?",
            "The quiet's good. I'm just not used to it.",
            "I'd give a week's pay for one tree. A good one. With shade.",
            "We're not lost. We're just early for wherever this is.",
            "Do you think they'll remember us? Any of them?",
            "I like this. Nobody shooting, nobody shouting. Let's do more of this.",
            "The last people who came this way left their boots. Just their boots.",
            "Someone's going to tell stories about us. I hope they get my name right.",
            "Everything out here is either rusted or hungry.",
        ],
        Topic.OursNight =>
        [
            "Look up. That's the same sky they had. All of them, before.",
            "I'll take the first watch. I wasn't going to sleep anyway.",
            "Did you hear that? No? Good. Neither did I, then.",
            "At night I can almost believe there's nothing out there.",
            "Keep the fire low. Fires bring people.",
            "This is when I think about everyone we've passed. Where they ended up.",
            "It's always colder than you remember.",
            "You can see lights from here. I can't decide if that's better or worse.",
            "Talk to me a while. About anything. It's too quiet.",
            "I used to be afraid of the dark. Then I learned what comes in daylight.",
            "Somewhere out there someone's looking at our fire and wondering who we are.",
            "One more day done. I never take that for granted.",
        ],
        Topic.StrangerDay =>
        [
            "You've got the look of people who don't stay long.",
            "Don't mind me. I've been watching that road all day. You're the first thing on it.",
            "If you're heading out there, go with more than you think you need. More of everything.",
            "New faces. They come through, they go out. Some of them come back.",
            "I've seen a hundred like you walk past. I still look every time.",
            "You carry yourself like somebody's chasing you. Or like you're chasing somebody.",
            "I'm just trying to get through the day. That's the whole plan.",
            "Whatever you're looking for, it isn't here. It never is.",
            "People say it'll get better. People have been saying it a long time.",
            "Nice boots. I'd keep them on when you sleep.",
            "I had a brother in arms with a face like yours. They didn't last.",
            "You learn not to ask strangers their names. You only have to forget them.",
            "The wind's turning. It does that before things happen.",
            "You ever get the feeling someone's keeping count of all this?",
            "Another day, another handful of dust.",
            "Go easy out there. It doesn't care who you are.",
        ],
        Topic.StrangerNight =>
        [
            "You're out late. So am I. Let's not ask each other why.",
            "Nobody honest is awake at this hour. Present company included.",
            "The ones who walk at night either own the place or they're running from it.",
            "I don't sleep much. Too many people know where I do it.",
            "If you see a light out there that moves, don't follow it.",
            "Quiet, isn't it? It wasn't quiet here last week.",
            "I come out here to remember a few people. Don't let me stop you.",
            "Morning will come. It's about the only thing out here that keeps its word.",
            "Mind the dark. It's been here longer than either of us.",
            "You startled me. Not many do, these days.",
        ],
        _ => []
    };
}
