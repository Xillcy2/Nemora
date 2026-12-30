NEMORA - LIFE STORIES - a code mod for Meitou (Kenshi)
======================================================

Everyone around you has a life. NEMORA writes it down, so you can read what happened to them.

The guard who lost an arm in the raid. The drifter who sat in a cage for three days. The recruit who belonged to someone
else before you. NEMORA follows up to 1,000 people, your own squad included, and keeps their stories in your save.

COMING FROM VERSION 1: your saves keep working, but stories start again from empty. Version 2 cannot read the old ones.


READING A STORY
---------------
- Hold the right mouse button on someone and choose Life story.
- Or select someone and click the Life story line under their stats (scroll the stats down to see it).
  The game has room for four such lines. If your other mods fill them, use the right-click menu or the key.
- Or bind a key: Esc > Settings > Controls > Life stories. It opens the story of the person you are looking at.

The window has three tabs.
  People   Everyone you have met. Search by name or faction, or show only those nearby, your squad, the followed or the dead.
  Story    One person: portrait (while they are near), chapters with day and hour, and the other people in it. Click one to go on.
  Latest   What happened to anyone around you.

FOLLOWING: choose Follow their story in the menu or the window (up to 24 people). You get a notice and a short scene when your
paths cross again, and their story is never dropped.

ASKING: hold the right mouse button on someone who saw something and choose What did you see? They only know what they saw
themselves. Only those who stood close can say who did it.


STORY MOMENTS
-------------
Now and then the camera glides to someone near you, they say what they went through, and your view comes back by itself: after
a fight, a lost limb, a cage, a death, or just on a quiet afternoon. Sometimes two people talk to each other. When someone with
a long story dies near you, a closing scene looks back on it. No choices to make, and the game keeps running.
Never during a fight, and a fight ends one at once. Press Escape to go straight back, or move the camera and the view is yours.


DIALOGUE UNFRAMED IS BUILT IN
-----------------------------
All of Dialogue Unframed comes with this mod: conversations without the box, the camera on whoever is speaking, text near the
bottom, a history, and its settings (they start with "Dialogue:" on NEMORA's settings page). You do not need the separate mod.
If it is enabled, NEMORA uses that one, with its own settings, and leaves the built-in one off. With version 2.3.0 of the
separate mod, the view returns to you for a moment between two speakers.


WHAT IT RECORDS
---------------
Lost, crushed, replaced and healed limbs. Knockouts, prison and slavery. Changing sides, joining and leaving your squad. New
trades and towns. Being carried off the field. Death. With the day, the place, and who did it when that was seen.

It only knows what happens near you, while people are in the loaded part of the world. It never guesses: what changed out of
your sight is written down as exactly that, and a length is only given when both ends were seen.

NEMORA never changes anyone's behaviour, fights, relations or belongings. No internet, no AI service.


SETTINGS (Esc > Settings > Mods > Nemora)
-----------------------------------------
  Follow people's lives                   On / Off. Restart the game after changing it. Off keeps the stories you have. (On)
  Show the line in the character panel    On / Off. (On)
  Show the rows in the right-click menu   On / Off. (On)
  Story moments                           On / Off. (On)
  How often                               Very often (about 25 seconds apart), Often (1 minute), Sometimes (2 and a half
                                          minutes), Rarely (7 minutes). Sooner after something happened. (Often)
  Scenes between two people               On / Off. (On)
  Closing scenes                          On / Off. (On)
  Tell me when someone I follow is near   On / Off. (On)
  Life stories                            Open: the window with everyone you have met.
  Start over                              Erase: only works when NEMORA says the stories in a save cannot be read.


GOOD TO KNOW
------------
- Works in new games and in saves you already have. Stories begin when you first meet someone with the mod on.
- Animals are not followed, except your own.
- Each person keeps about 60 events. Small ones like knockouts make room first and are still counted.
- When all 1,000 places are taken, NEMORA makes room: first people who are gone from the world, then people nothing
  happened to, then the dead, then whoever has been quiet the longest. Never your own squad or anyone you follow.
- Single player only. On a server it does nothing.
- If the stories in a save are damaged, NEMORA continues from the save before it. If it cannot, it leaves them untouched.
- Safe to remove at any time. The game goes on without the stories.


FOR MOD MAKERS
--------------
Nemora.LifeStories.Read(lastingId), Recent(count) and People() give the same stories to your code mod, read only, from any
thread. The id is the engine's own LastingId value. Null or empty means nothing known, or busy: ask again next frame.


REQUIREMENTS AND INSTALL
------------------------
The newest Meitou (built on 0.57.0, tested on 0.57.0 and 0.58.0). Subscribe, or put the Nemora folder in Kenshi\mods, and enable Nemora in the Meitou
launcher (code mods go last in the list). Meitou asks once whether to trust the code mod.
