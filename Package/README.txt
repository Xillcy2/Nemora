NEMORA - LIFE STORIES - a code mod for Meitou (Kenshi)
======================================================

Everyone around you has a life. NEMORA writes it down, so you can read what happened to them.

The guard who lost an arm in the raid. The drifter who sat in a cage for three days. The recruit who belonged to someone
else before you. NEMORA follows up to 1,000 people, your own squad included, and keeps their stories in your save.


READING A STORY
---------------
- Hold the right mouse button on someone and choose Life story.
- Or select someone and click the Life story line under their stats (scroll the stats down to see it).
  The game has room for four such lines. If your other mods fill them, use the right-click menu or the key.
- Or bind a key: Esc > Settings > Controls > Life stories. It opens the story of the person you are looking at.

The window has two tabs. Story is one person, newest event first, with the day and hour. Latest is what happened to
anyone around you.


STORY MOMENTS
-------------
Now and then the camera glides to someone near you, they say one line about what they went through, and your view comes
back by itself: after a fight, a lost limb, a cage, a death, or just on a quiet afternoon. People you meet again may
remember you. No choices to make, and the game keeps running.
Never during a fight, and a fight ends one at once. Press Escape to go straight back, or move the camera and the view is yours.

DIALOGUE UNFRAMED IS BUILT IN
-----------------------------
All of Dialogue Unframed 2.3.0 comes with this mod: conversations without the box, the camera on whoever is speaking,
text near the bottom, a history, and its settings (they start with "Dialogue:" on NEMORA's settings page). You do not
need the separate mod. If it is enabled, NEMORA uses that one, with its own settings, and leaves the built-in one off.


WHAT IT RECORDS
---------------
Lost, crushed, replaced and healed limbs. Knockouts and how long they lasted. Imprisonment and how long it lasted.
Changing sides, and joining your squad. Death.

It only knows what happens near you, while people are in the loaded part of the world. It never guesses: if something
changed while nobody was watching, the story says that a part is missing.


WHAT IT DOES NOT DO
-------------------
NEMORA only watches, lets people talk and shows conversations its own way. It never changes anyone's behaviour, fights, relations or belongings. No internet, no AI
service.


SETTINGS (Esc > Settings > Mods > Nemora)
-----------------------------------------
  Follow people's lives                   On / Off. Restart the game after changing it. Off keeps the stories you have. (On)
  Show the line in the character panel    On / Off. (On)
  Show the row in the right-click menu    On / Off. (On)
  Story moments                           On / Off. (On)
  How often                               Very often (about 25 seconds apart), Often (1 minute), Sometimes (2 and a half
                                          minutes), Rarely (7 minutes). Sooner after something happened. (Often)
  Life stories                            Open: the window with the latest events.
  Start over                              Erase: only works when NEMORA says the stories in a save cannot be read.


GOOD TO KNOW
------------
- Works in new games and in saves you already have. Stories begin when you first meet someone with the mod on.
- Animals are not followed, except your own.
- Each person keeps their 32 newest events, and their injuries for longer.
- When all 1,000 places are taken, NEMORA makes room: first people who are gone from the world, then people nothing
  happened to, then the dead, then whoever has been quiet the longest. Never your own squad.
- Single player only. On a server it does nothing.
- If the stories in a save are damaged, NEMORA continues from the save before it and tells you. If it cannot, it leaves
  them untouched.
- Safe to remove at any time. The game goes on without the stories.


FOR MOD MAKERS
--------------
Nemora.LifeStories.Read(lastingId) and Recent(count) give the same stories to your code mod, read only, from any thread.
The id is the engine's own LastingId value. Null or empty means nothing known, or busy: ask again next frame.


REQUIREMENTS AND INSTALL
------------------------
The newest Meitou (built on 0.57.0, tested on 0.57.0 and 0.58.0). Subscribe, or put the Nemora folder in Kenshi\mods, and
enable Nemora in the Meitou launcher (code mods go last in the list). Meitou asks once whether to trust the code mod.
