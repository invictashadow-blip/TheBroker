# The Broker 1.0.0 (SPT 5.0.x)

Adds a trader called The Broker with his own quests and a story chapter, and 27 rare pieces of contraband (red valuables) inspired by Delta Force and Arena Breakout.

**Install:** extract the zip into your SPT folder (the one with EscapeFromTarkov.exe), then restart the server and the game.
It adds two folders: `SPT_Runtime/user/mods/TheBroker` (the mod) and `BepInEx/plugins/TheBroker` (the F12 menu).
The server console should show `[The Broker] 27 contraband items added`.

**Before you install:** back up your profile (`SPT_Runtime/user/profiles`). The mod adds a trader and quests, which are saved in it.

**Uninstall:** sell or discard every piece of contraband, sealed crate and the Vault first, then delete both folders. If the game complains about missing quests or a missing trader afterwards, restore your backup.
To stop new spawns but keep the items you own, turn off "Contraband spawns" in the F12 menu instead.

## The Broker
A trader who only takes contraband.
- **Unlock:** at level 10 Skier offers the quest "Red Flag". Visit Skier in person, hear them out, hand over any one piece and build the Intelligence Center (level 1) in the Hideout. The Broker then gives you "Prove Your Worth" (any piece, 1 boss, 5 safes), which opens the store.
- **Trades:** 40 trades. 30 of them open step by step with his quests, 9 come with his loyalty levels, and one with part 6 of the story chapter. Levels 2, 3 and 4 need a reputation of 0.25, 0.5 and 1.0. The side quests and the story chapter both raise it, so doing both gets you there about twice as fast. Selling a piece to a trader is quick money, from around 600,000 to 5 million roubles, and the Secret Document sells for over 14 million (Therapist pays best). A barter gets you about twice that in flea value, and more for the Labs keycards and the two trades that ask only for the Secret Document.
- **Quests:** eight more quests (2 or 3 pieces each at first, 4 later) that together take one of every piece, plus looted safes and killed bosses on any map. They pay 45,000 to 320,000 EXP and raise the skills the game's own quests ask for (Attention, Health, Strength, Endurance, Vitality, Stress Resistance and Charisma). The last reward is the Vault, a 4x4 secure container.
- **Crates:** right-click a sealed crate and open it. Figurine packs hold a few random, found in raid figurines and a surprise (graphics card, LEDX or Blue Folders). Surely you have a use for the figurines, if you ever feel like a new beginning? Crate guns are fully built with loaded magazines and always have the best rare enhancement.
- Safes are counted by the plugin in `BepInEx/plugins/TheBroker`, once per safe and raid.
- Starting "Red Flag" also lets you visit Skier in person if the story has not opened that yet. The story itself is not changed.
- `BrokerEnabled` in `config.json` turns the trader and the quests off. Crates and the Vault stay valid.

## Story chapter: The Hunting Party
After "Prove Your Worth" The Broker sends a message and calls the laptop in the Intelligence Center of your Hideout. Answer him there, and the chapter starts and shows up with the other story chapters. It has seven parts.
- **The calls:** he calls again after each finished part and tells you what comes next. After a part where you hand something over or leave something behind (parts 2 to 4) he needs one more raid before he calls: play any raid, as PMC or Scav, however it ends. The next part only starts once you have heard him out, so look for his message and sit down at the laptop.
- His lines have a voice and subtitles. The picture is a looped video, `broker_idle.webm` and `broker_talk.webm` in `BepInEx/plugins/TheBroker`.
- **Hunters:** The Broker's old unit. From part 3 on, a squad of 3 or 4 (2 on Factory) can be there from the start (20%) when contraband is on the map or on a boss. If they are not, they may come (35%) up to a few minutes after you find your first piece of the raid, no matter where, also on a boss. They come once per raid at most. While a story task needs them they always come. The kill list calls them Hunter, and so does the Field Tablet mod if you have it, with a marker of their own. They wear black clothes without any patch or logo, one in each squad with heavier armour, and all have the same black balaclava with a skull and blue lines. They carry four-lens goggles and a Hunter's tag, and have a small chance to carry contraband themselves. Every second hunter carries a key to a safe or storage room, mostly for the map you are on, or a Labs keycard. They walk towards you across the map and leave you alone until you carry contraband or shoot at them. Once they have reached you they check you for half a minute. If you carry nothing they walk to an exit and leave the raid, but contraband brings them back as long as they are still on the map. Somebody with contraband is chased at a run, but not shot from afar: they come within about 30 metres, one of them calls out that they have found your contraband, and 5 seconds later they attack. If you shoot first, they do not wait, and neither do those that a story task sends to fight you. They see less far and aim a little worse than the Black Division they are made from; Talbot does not. Their voices are made with Kokoro as well.
- **The later parts (spoilers):** part 4 sends you to a room on Reserve and one in The Lab, and walking in is not enough: there is something to find. Hunters guard both rooms from the start of the raid and attack on sight, and the ledger you need is on the one who leads the guard of the second room. If he gets away, they bring it along on any map until you have it. In part 5 they are sure to come to Customs, and in part 6 to The Lab. In both of these they attack on sight too. Part 6 needs a keycard for The Lab, and The Broker gives you one. In part 5 they only come once you have stashed the piece, and then run to it. A blue "Hunters incoming" timer on screen shows how long to hold out: the time they need to get there, plus a minute. Nothing is lost when it runs out or you leave, you still need the two kills. One of the hunters has an encrypted flash drive: take it, and decode it in the Intelligence Center (30 minutes, the generator has to run). The Broker calls as soon as you have collected the messages, and takes them at the start of the call. If you lose the drive, hunters on any map bring another. If you fail, the piece stays stashed and they are there from the start on your next raid on Customs.
- **Talbot** leads the squad in part 6, where the lights of The Lab go out and the hunters come for you one after the other, with him last: a dark red armoured mask with glowing lenses (class 3), black goggles with red lenses, a voice and lines of his own, and more health than the others. He always carries the same black SIG Spear, with a foregrip, a light and the best rounds, and wears full armour, all with the golden bonus a workbench can give. The kill list and the Field Tablet call him a boss. His goggles can be yours: each time you switch them on in a raid, a message tells you whether any contraband spawned on the map or is carried by a bot. If you leave the tag he carries behind, another hunter in The Lab has it in your next raid. Once you have finished the story there is a 20% chance that he is back whenever hunters come to The Lab. Like them he then only attacks for contraband.
- **Rewards:** part 6 opens a new trade, the Hunter's Crate, and the last part gives you The Broker's mask, cracked black armour with glowing red lenses that exists only here, protects the face at class 6 without narrowing your view, and also fits the Hall of Fame, together with a Heart of Norvinsk and The Hunting Party poster for a wall in your Hideout. Parts 1 and 2 pay with the two watches that the side quest Opening Bid asks for.
- **Finishing the chapter** gives you an achievement, a second one for what you decide about the ledger (there are three), and makes the picture of the chapter your main menu background. The Broker, who has given his mask away, shows his face in his picture from then on. You can change it in the game's own settings, under Game, where it is called "The Hunting Party". It also unlocks the hunters' own black clothes for your PMC, BEAR or USEC: a light and a heavy jacket and the trousers for each, chosen where you change your clothes on the character screen (Hunter Light Jacket, Hunter Heavy Jacket, Hunter Light Trousers, Hunter Heavy Trousers). A message in the main menu tells you once that you have them. Their vests are not part of it. If you finished the chapter before 1.1.0, they are there after the update.
- They do not come to Labyrinth, Icebreaker, Terminal or Ground Zero below level 21.
- With the hunters turned off, Raiders count for the story instead and carry the tags and the ledger.

## F12 menu
The mod is listed there as `invictashadow-TheBroker`.
Click a section to open or close it. Changes apply from the next raid you load into. No restart is needed.
- **Difficulty:** one choice that sets several of the options below at once. If you change one of them yourself, it shows Custom. Choosing a preset replaces your own values for these options. Map modifiers, key prices, sounds and everything else stay as you set them.

  | | Relaxed | Standard | Hardcore |
  |---|---|---|---|
  | Safes | 3% | 2% | 1.25% |
  | Open safes on Factory | 0.4% | 0.25% | 0.15% |
  | Bank safes, large bank safes | 4.5% | 3% | 2% |
  | Labyrinth supply crates | 1.5% | 1% | 0.65% |
  | Marked rooms | 15% | 10% | 6.5% |
  | High-value key rooms | 4.5% | 3% | 2% |
  | Bosses | 7.5% | 5% | 3.25% |
  | Most contraband per raid | 4 | 3 | 2 |
  | Bad luck protection | on | off | off |
  | Hunters there from the start | 10% | 20% | 40% |
  | Hunters come for a find | 20% | 35% | 60% |
  | Most hunters in a squad | 3 | 4 | 4 |
  | Warning before they attack | 10 s | 5 s | 2 s |
  | Hunters' softer aim | on | on | off |
  | Safe keys left in raids | 75% | 50% | 35% |

- **General:** contraband on or off, the most contraband per raid, and the bad luck protection (off by default). With it on, all chances go up by a quarter of the normal ones for every raid without a find after the first 5 in a row, up to three times as much. A find sets them back to normal. Only raids in which you opened a safe or killed a boss count; the open safes on Factory do not.
- **Chance per place:** safes, open safes on Factory (much lower, because they need no key), bank safes, large bank safes, Labyrinth supply crates, marked rooms, high-value key rooms, bosses. Key rooms on maps with many of them get a part of the set chance each, and those behind an expensive key more. On The Lab the rooms behind the coloured keycards get more: about 18% for the Black office and 15% for Red, and all of them together about 50%.
- **Chance per map modifier:** one per map. 0 means none on that map, 1 is normal, 2 is twice as often.
- **Laptop voice:** The Broker's voice on the hideout laptop, on or off, and volume. The game's own volume settings apply on top.
- **Find sound:** on or off, and volume. It plays for every piece you find, when a search reveals it or you pick it up. Moving it afterwards is silent.

- **Hunters:** on or off, how often they are there from the start, how often they come for a find, how many come at most (2 to 4), how often they carry contraband or keys, whether they track you, whether they only attack for contraband, how long they wait between their warning and the first shot, whether they aim worse than Black Division, how often Talbot returns after the story, and their voices.
- **Safe keys:** the keys to safes, marked rooms and other rooms that can hold contraband (116 of them, `safekeys.json`) cost more on the flea market and are rarer in raids. Price: 3 times the usual one by default. Very cheap keys go up twice as much, those that cost millions already by a quarter, and those over about 10 million hardly or not at all. The coloured Labs keycards have a price of their own: Yellow 4, Blue 6, Violet 8, Green 10, Red 20 and Black 25 million, and the dearest are also the rarest. A new one never costs less than 300,000 roubles, used ones are cheaper. For rooms with better odds the lowest price is 500,000, for marked rooms 4 million. It works on top of live flea price mods and only affects new offers. Rarity: 50% of them are left on the map and on ordinary bots. Bosses, hunters and keys placed for a quest are not touched. Trader prices and barters stay as they are.
- **Testing:** "Always spawn contraband", list spawns in the server console, and "Hunters always come", which ignores the story and the contraband.

To use your own sound, replace `BepInEx/plugins/TheBroker/red_found.wav` with another 16-bit PCM wav of the same name.

"Always spawn contraband" puts a piece in every listed safe, high-value room and boss, with every item equally likely. Turn it off when you are done.

The F12 values replace the matching ones in `config.json` when the game starts. If you restart only the server, restart the game too, or change any setting, so that it gets the values again.

## config.json (restart the server after a change)
- `Containers`, `MarkedRoomChance`, `HighValueRoomChance`, `BossChance`: chance in percent. A container with `Maps` uses that chance on those maps only.
- `HuntersEnabled`, `HuntersChance`, `HuntersMost`, `HuntersContraband`, `HuntersKeys`, `SafeKeyPrice`, `SafeKeyLowest`, `SafeKeysFound`, `HuntersAlways`, `HuntersOnlyContraband`: the same as in the F12 menu.
- `ShortQuests`: for testing. Set it to `true` and every side quest asks for one safe and one boss at most.
- `MapMultipliers`: multiplies those chances per map. Maps not listed use 1.
- `ExcludedMaps`: maps that never get any. Terminal is listed, because you do not keep its loot.
- `MaxPerRaid`: most pieces on the map in one raid. Items on bosses are not counted.
- `BadLuckProtection`: the same as in the F12 menu.
- `ValueMultiplier`: scales every price. `SellableOnFlea`: lets you list contraband on the flea.
- `LogSpawns`: prints each spawn to the server console. Good for testing, spoils the raid.

`items.json` holds names, descriptions, prices, weights and the vanilla item whose model is used. Do not change an `Id`.
`story.json` holds the story chapter and the hunters' names, gear and maps. Do not change an id.
`rooms.json` holds the high-value rooms as map coordinates or exact boxes. `Share` is the part of the set chance a room gets.

`UseCustomModels`: set to `false` if a custom model is invisible or broken in game. Those items then use a vanilla model.

## Credits
- Both portraits of The Broker, the picture used for his calls and the chapter picture: made by the author of the mod with Microsoft Copilot.
- Skier speaks with lines already recorded in the game. None of them are in this mod.
- Amber Heart of Heaven model: "Real-time Refraction Demo: Mosquito in Amber" by Sketchfab (model by Loïc Norgeot), https://sketchfab.com/3d-models/real-time-refraction-demo-mosquito-in-amber-37233d6ed84844fea1ebe88069ea58d1, licensed CC BY 4.0 (http://creativecommons.org/licenses/by/4.0/). Changed: outer stone only, resized, textures reduced and repacked for Tarkov.
- The Broker's voice: computer generated with Kokoro-82M by hexgrad, https://huggingface.co/hexgrad/Kokoro-82M, licensed Apache 2.0 (https://www.apache.org/licenses/LICENSE-2.0), then deepened and distorted. No real person speaks these lines.
- All other custom models (18 of the 27 items have one, plus the Vault and most of the sealed crates; the medic crate, LEDX crate and Marked Key Box use models of the game itself), the quest pictures and the find sound: made for this mod.
- Gold Lion Statue: Tarkov's own lion figurine with new textures made for this mod.
- The Broker's and Talbot's masks: a model made for this mod, worn like Tarkov's own Death Shadow mask.
- The hunters' mask: Tarkov's own skull balaclava with its lines painted blue for this mod.
- The Hunting Party poster: one of Tarkov's own posters with the picture of the menu background.

## Licence
The code and everything made for this mod are under the MIT License. `LICENSE.txt` has the text and lists what it does not cover: the parts of Tarkov inside some of the bundles, which belong to Battlestate Games, and the Amber Heart model (CC BY 4.0).
