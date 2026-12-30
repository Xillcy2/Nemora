# NEMORA - Life Stories

*Every nemesis starts out as a nobody.*

![Two people talking](store/01-two-people.gif)

That bandit you left in the dirt. A few days later someone walks up on a new leg, wearing other colours. Same face, same person? You could never be sure. Now you can look it up.

NEMORA gives everyone around you a life story: up to 1,000 people, your own squad included, kept in your save. And now and then somebody stops, the camera goes to them, and they tell you a piece of it. It never tells anyone to hold a grudge. It just makes sure you know who would have a reason to.

## New in 2.0

- **A life you can read:** a portrait, chapters and whole sentences: *Lost the left arm in Squin. A Dust Bandit did it.*
- **Everyone you have met,** in one list with a search box. Click a name to go to that person's story, and on to the people in it.
- **Follow a stranger.** You get a notice and a short scene when your paths cross again.
- **Two people talking to each other,** with the view going from one to the other.
- **One voice each, for life:** grim, dry, proud, gentle or wary.
- **“What did you see?”** Ask someone who was there. They only know what they saw, and only those who stood close know who did it.
- **People who came through the same day** remember each other.
- **A closing scene** when someone with a long story dies near you.
- **Everyday life too:** new trades, new towns, slavery and escape.

And stories you can trust: no made-up lengths, nothing lost to pausing or saving, no victory speech after running away.

## Story moments

The camera glides to someone near you, they say what they went through, and your view comes back by itself. No menus, no choices, the game keeps running.

- Your squad after a fight: won, survived or got away
- Someone who just lost a limb, got a metal one, came round, or walked out of a cage
- Whoever stood next to the one who died
- A recruit on their first day, or a stranger in new colours
- Two old friends on night watch
- And the ones you meet again: *You again. I was carrying one more left arm the last time.*

Close to 500 lines, picked by what is on that person's record. Never during a fight, and a fight ends one at once. Press Escape to go straight back, or move the camera and the view is yours. Esc > Settings > Mods sets how often, from about every 25 seconds to every 7 minutes, or turns them off.

## Dialogue Unframed is built in

You get all of [Dialogue Unframed](https://steamcommunity.com/sharedfiles/filedetails/?id=3842473463) with this mod: conversations without the box, the camera on whoever is speaking, and its settings. You do not need to subscribe to it. If you already have it, NEMORA uses that one and leaves its own switched off.

## Reading a story

- Hold the right mouse button on someone and choose **Life story**. **Follow their story** and **What did you see?** are there too.
- Or select someone and click the **Life story** line under their stats (scroll the stats down to see it).
- Or bind a key: Esc > Settings > Controls > Life stories.

## What it records

Lost, crushed, replaced and healed limbs. Knockouts, prison and slavery. Changing sides, joining and leaving your squad. New trades and towns. Being carried off the field. Death. With the day, the place, and who did it when that was seen.

It only knows what happens near you, in the loaded part of the world. It never guesses: what changed out of your sight is written down as exactly that.

## NEMORA or The Wasteland Remembers?

[The Wasteland Remembers](https://steamcommunity.com/sharedfiles/filedetails/?id=3839368189) makes the world react to your squad. NEMORA keeps the life stories of the people in it. They do different jobs, so you can have both.

|  | NEMORA | The Wasteland Remembers |
|---|---|---|
| **Whose story** | Anyone near you, strangers too, and your squad | Your squad first, and the outlaws and rivals it meets |
| **Where you read it** | Right on the person, or in a list of everyone you met | Squad record window, notices and a page for your browser |
| **Rivals who come back for you** | No. It shows you what they went through | Yes, renamed and stronger each time |
| **Outlaws, recruits, jobs** | None. Short scenes about people's own lives | 40 outlaws, 12 recruits, jobs |
| **Changes how the world behaves** | Never | Yes, and nearly all of it can be switched off |
| **Multiplayer** | No | Yes, for groups sharing one faction |

Their column is from their own page on 29 December 2026.

## Good to know

- **Coming from version 1?** Your saves keep working, but stories start again from empty. Version 2 cannot read the old ones.
- NEMORA never changes anyone's behaviour, fights, relations or belongings. No internet, no AI service.
- Works in new games and in saves you already have. Stories begin when you first meet someone with the mod on.
- Animals are not followed, except your own.
- Each person keeps about 60 events. Small ones like knockouts make room first and are still counted. When all 1,000 places are taken, people who are gone or had nothing happen make room. Never your own squad, or anyone you follow (up to 24).
- Single player only. On a server it does nothing.
- If the stories in a save are damaged, NEMORA continues from the save before it.
- Safe to remove at any time.

## For mod makers

Your code mod can read the same stories with **Nemora.LifeStories**. Read only.

## Requirements

Needs the newest Meitou (built on 0.57.0, tested on 0.57.0 and 0.58.0). Code mods go last in the mod list; Meitou asks once whether to trust it.

## Building

Needs the .NET 11 SDK and an installed Meitou 0.57.0 or newer (set `NEMORA_GAME_DIR` to its folder if it is not 0.57.0).

    dotnet build Life -c Release
    dotnet run --project LifeTests -c Release

`Life/` is the mod: `Book.cs` keeps the lives and the save entry, `Chronicle.cs` watches, `Director.cs` chooses who speaks, `Telling.cs` turns events into sentences, `StoryWindow.cs` and `Entry.cs` are the interface. `Dialogue/` is the source of [Dialogue Unframed](https://github.com/Xillcy2/DialogueUnframed), copied by `sync-dialogue.py`. Version 1 is in the history of this repository.
