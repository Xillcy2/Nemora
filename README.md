# NEMORA - Life Stories

*Every nemesis starts out as a nobody.*

That bandit you left in the dirt. A few days later someone walks up on a new leg, wearing other colours. Same face, same person? You could never be sure. Now you can look it up.

NEMORA gives everyone around you a life story: up to 1,000 people, your own squad included, kept in your save. And now and then somebody stops, the camera goes to them, and they tell you a piece of it. It never tells anyone to hold a grudge. It just makes sure you know who would have a reason to.

## Story moments

The camera glides to someone near you, they say one line about what they went through, and your view comes back by itself. No menus, no choices, the game keeps running.

- Your squad after a fight, won or barely survived
- Someone who just lost a limb, got a metal one, came round, or walked out of a cage
- Whoever stood next to the one who died
- A recruit on their first day, or a stranger in new colours
- A passer-by with an old wound, on a quiet afternoon
- And the ones you meet again: *You again. I was carrying one more left arm the last time.*

Close to 300 lines, picked by what is on that person's record. Never during a fight, and a fight ends one at once. Press Escape to go straight back, or move the camera and the view is yours. Esc > Settings > Mods sets how often, from about every 25 seconds to every 7 minutes, or turns them off.

## Dialogue Unframed is built in

You get all of [Dialogue Unframed](https://steamcommunity.com/sharedfiles/filedetails/?id=3842473463) with this mod: conversations without the box, the camera on whoever is speaking, text near the bottom, a history, and its settings. You do not need to subscribe to it. If you already have it, keep it: NEMORA then uses that one and leaves its own switched off.

## Reading a story

- Hold the right mouse button on someone and choose **Life story**.
- Or select someone and click the **Life story** line under their stats (scroll the stats down to see it).
- Or bind a key: Esc > Settings > Controls > Life stories.

The window has two tabs. **Story** is one person, newest event first, with the day and hour. **Latest** is what happened to anyone around you.

## What it records

- Lost, crushed, replaced and healed limbs
- Knockouts and imprisonment, and how long they lasted
- Changing sides, and joining your squad
- Death

It writes down what happened and when, not who did it. It only knows what happens near you, in the loaded part of the world. It never guesses: if something changed while nobody was watching, the story says that a part is missing.

## NEMORA or The Wasteland Remembers?

[The Wasteland Remembers](https://steamcommunity.com/sharedfiles/filedetails/?id=3839368189) makes the world react to your squad. NEMORA keeps the life stories of the people in it. They do different jobs and load together, so you can have both.

|  | NEMORA | The Wasteland Remembers |
|---|---|---|
| **Whose story** | Anyone near you, strangers too, and your squad | Your squad first, and the outlaws and rivals it meets |
| **What it keeps** | Lost and replaced limbs, knockouts, prison, changes of side, death, with day and hour | Kills, titles, limbs taken and lost, last stands, the Fallen, keepsakes and more |
| **Where you read it** | Right on the person: hold right-click | Squad record window, notices and a page for your browser |
| **Rivals who come back for you** | No. It shows you what they went through | Yes, renamed and stronger each time |
| **New lines, outlaws, recruits, jobs** | Close to 300 lines, one person and one camera shot at a time. No outlaws, recruits or jobs | Thousands of lines, 40 outlaws, 12 recruits, jobs |
| **Changes how the world behaves** | Never | Yes, and nearly all of it can be switched off |
| **Multiplayer** | No | Yes, for groups sharing one faction |

Their column is from their own page on 29 December 2026.

## What it does not do

NEMORA only watches, lets people talk and shows conversations its own way. It never changes anyone's behaviour, fights, relations or belongings. No internet, no AI service.

## Good to know

- Works in new games and in saves you already have. Stories begin when you first meet someone with the mod on.
- Animals are not followed, except your own.
- Each person keeps their 32 newest events, and their injuries for longer. When all 1,000 places are taken, people who are gone or had nothing happen make room first. Never your own squad.
- Single player only. On a server it does nothing.
- If the stories in a save are damaged, NEMORA continues from the save before it and tells you.
- Safe to remove at any time.

## For mod makers

Your code mod can read the same stories with **Nemora.LifeStories**. Read only.

## Requirements

Needs the newest Meitou (built on 0.57.0, tested on 0.57.0 and 0.58.0). Code mods go last in the mod list; Meitou asks once whether to trust it.


## Building

Needs the .NET 11 SDK and an installed Meitou 0.57.0 or newer (set `NEMORA_GAME_DIR` to its folder if it is not 0.57.0).

    dotnet build Population -c Release
    dotnet run --project PopulationTests -c Release

`Population/` is the mod. `Dialogue/` is the source of [Dialogue Unframed](https://github.com/Xillcy2/DialogueUnframed), copied by `sync-dialogue.py`. `Core/` keeps the histories and `Scale/` the save archive. `Social/`, `Autonomy/`, `Communities/` and `Presentation/` are simulations that share the archive's format. The game never runs them.
