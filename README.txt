HIDE HEADGEAR - a code mod for Meitou (Kenshi)
==============================================

See faces, not buckets.

Hats, helmets and (if you want) backpacks are not drawn on the people you choose. Nothing is taken off: the items stay
worn and keep their armour, stats and weight. Only the look changes, and the hair a hat covered comes back. Portraits,
the squad bar and the dialogue faces follow.

A Meitou port of two Kenshi mods that do not work in Meitou: "Invisible Headgear" (a data mod that blanked 44 vanilla
helmets for everyone) and "Hide your helmet" (an RE_Kenshi plugin with per-character switches). This one works on every
hat and helmet, vanilla or from any mod, and needs no data edits.


SETTINGS (Esc > Settings > Mods > HideHeadgear)
-----------------------------------------------
  Hide Headgear              On / Off for the whole mod.
  Hide headgear on           Whose hats and helmets are hidden:
                               Only the people you pick   nobody, except those you switch by hand
                               Your current squad         the squad picked on the squad bar
                               All your people            every one of your characters (default)
                               Everyone but your people   strangers only
                               Everyone                   every person in the world
  Show headgear in a fight   Hidden headgear comes back while its wearer fights (hand to hand, shooting or on a
                             turret), stays on while they are knocked out, and goes again about 10 game seconds
                             after the fight. (Off)
  Hair comes back            The hair and beard a hat covered show while it is hidden. (On)
  Hide eyewear too           Items worn in the eyes slot (goggles and masks some mods add) go with the headgear. (On)
  Hide backpacks on          The same choices for backpacks (default: only the people you pick). A lantern on a
                             hidden backpack still gives its light.
  Boxes in the inventory     Two small boxes in each of your people's inventory windows (see below). (On)
  The boxes and keys switch  This person (default) or This kind of gear (see below).
  Headgear key               Ctrl+H (or Ctrl+G, Ctrl+J, Off)
  Backpack key               Ctrl+B (or Ctrl+N, Ctrl+K, Off)
  Say what changed           A short line at the top of the screen when a box or a key switches gear. (On)

Changes take effect at once, also while paused.


THE BOXES AND THE KEYS
----------------------
Open a character's inventory: there is a small box left of the HEAD slot and one beside the BACKPACK slot (right
of the BACKPACK title). An X means that gear is hidden. Click a box to show or hide it.

  Ctrl+H        The same as the head box, for every selected person at once.
  Ctrl+B        The same for backpacks.
  Ctrl+Shift+H  Back to the rule above (Ctrl+Shift+B for backpacks).

What a box or a key switches is set by "The boxes and keys switch":

  This person         That person's own gear, whatever the rule says for them. Kept in your save, per person (by
                      name: renaming someone drops their choice).
  This kind of gear   The kind of item they wear: click the box of someone in an Iron Hat and every Iron Hat, on
                      everyone who wears it, is shown or hidden; the Straw Hats stay as they were. Keeps working when
                      people swap gear. Kept for all your games in
                      %LOCALAPPDATA%\Meitou\HideHeadgear\kinds.json (delete the file to forget them all).
                      A person you switched by hand keeps that choice.

So, to keep the iron hats and hide the rest: leave "Hide headgear on" at All your people, set "This kind of gear",
and click the head box of someone wearing an iron hat. To hide only the ugly ones: set "Hide headgear on" to Only the
people you pick, then click the head box of someone wearing one.

The boxes are only in your own people's windows, never on the screen otherwise. On 4:3 and 5:4 screens, where the
game's window is too narrow for them beside the slots, they sit in a corner inside the slot. "Boxes in the
inventory" Off removes them; the keys still work.


GOOD TO KNOW
------------
- Visual only. The simulation never sees the change, so saves, armour and fights are exactly as without the mod.
- The hatless look is made by the game's own look builder the moment it is needed (about 0.2 ms) and is drawn once it
  is ready, so nobody blinks out when you switch.
- "Everyone" (or a kind hidden on everyone) makes a second look for every person it changes that you see, which
  costs some video memory in big towns.
- Turn the mod off (or remove it) at any time: nothing of it is in the world.


REQUIREMENTS AND INSTALL
------------------------
Meitou 0.17.x or 0.18, or a 0.16.1 nightly from 2026-11-06 on. Put the HideHeadgear folder in Kenshi\mods and enable
HideHeadgear in the Meitou launcher (code mods go last). Works with every other mod.


CHANGES
-------
1.1.0  Boxes in the inventory window (left of the HEAD slot, beside the BACKPACK slot), as in the original Hide your
       helmet. New setting "The boxes and keys switch: This kind of gear": show or hide a kind of item (every Iron
       Hat) on everyone, kept for all your games. "Show headgear in a fight" now also counts shooting and turrets,
       and no longer pops the helmet off between foes: it stays on while knocked out and for about 10 game seconds
       after the fight.
1.0.0  First release.
