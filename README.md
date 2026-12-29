# Attached Storage

Attached Storage is a Timberborn mod with storage that adds room only to the building it touches. Put a tank, crate or rack against a workshop or leisure building and it becomes that building's own extra storage.

[Steam Workshop page](https://steamcommunity.com/sharedfiles/filedetails/?id=3860053034) · [mod.io page](https://mod.io/g/timberborn/m/attached-storage) · [All my Timberborn mods](https://github.com/IsaacMujica/timberborn-mods)

![All 37 storage buildings](screens/01-all-storage-buildings.png)

## What it does for players

- 37 storage buildings for Folktails and Iron Teeth that sit beside, under or on top of a building.
- Base game tanks, warehouses and piles can attach too.
- Storage can hold what a building takes or what it makes.
- The building's window shows how much each attached storage holds.
- A storage that touches several buildings shares its room between them.

## Requirements

- Timberborn 1.1.2.9 or newer
- [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=3284904751) 2.4.1 or newer
- Decor and Leisure is optional. If you use it, use 0.30 or newer.
- Better Toolbar is optional. If you use it, use 0.6.8 or newer.
- Remove the older Attached Supply mod first. This mod replaces it and keeps its per-storage choices for sharing with haulers.

**Removing the mod:** save once with 0.3.6 or newer, then remove the mod, and the save still loads.

- Each finished storage becomes the closest base game tank, warehouse or pile, empty. The four underground storages have no match and disappear.
- Goods in an attached storage stay with its building. Empty any storage that isn't attached to a building first, because its goods don't show while the mod is off.
- To get the storages and their goods back, turn the mod on again and load a save made with it.
- A save made while the mod is off, autosaves included, keeps the replacements for good. Goods left in unattached storages are gone from it.

## How it works

### Attaching

- The mod's own storages can only be placed touching a building that takes a good they hold. On a side they need a wall, and only their flat back, the side opposite the entrance, attaches to it. Under a building they need one with no part below ground, so not a pump or a pool. A storage that is already there keeps working. On top they need a roof.
- Haulers don't use their own entrance. They fill them through the building's entrance, and they count as connected when the building is.
- They have their own group in the toolbar. With Better Toolbar installed they stay in the base game Storage group, where Better Toolbar sorts them.
- Base game storage attaches when **Attach to touching building** is ticked in its window, or when its entrance faces the building. It can still be unticked. It adds room for one good: the one picked in the storage, or the only one that both can hold. While the building doesn't use that good, it stays normal storage. While attached it counts as connected through the building, follows the building's **Prioritized by haulers** choice, and its model shows the goods the building holds in its added room.
- Storage never feeds other storage, and only finished buildings are fed. Several storages can attach to one building.
- A storage that touches several buildings shares its room between them. Each may fill what the others don't use, and goods on their way count too. A building that runs short of its own room's goods gets them from the shared storage (input mode). In a save from before 0.4.8.0, where each building could fill the whole room, nothing is lost: the extra goods are used up first.
- Each storage attaches while a save loads, or on the first game tick after it is finished. It checks again every 25 ticks, and searches its neighbours only when one of them changed, plus every 250 ticks to be safe ("Fast neighbour check" off: every 25 ticks). Base game storage with nothing to feed does no work in between.
- A storage can be placed against a building that is still a construction site. It attaches when both are finished.

### Shared room

- The goods live in the building's own inventory. The mod raises that inventory's limit by the storage's capacity for one good: the one picked in it, or the only one both can hold. If several fit and none is picked, it adds no room, and its window asks you to pick a good. Goods already inside the storage are handed to the building.
- The building fills first, then the storages in order. Each storage's window shows its own share of the stock.
- Removing the storage or the building gives the extra room back. Haulers then carry away what is above the building's own limit.
- With **Empty goods to other warehouses**, the storage gives its goods no room until you pick another option. Haulers take what is above the building's own limit to other storage; what the building's own room holds stays. This can take days while other stores can still fill the same place.
- **Supply goods to other warehouses** does nothing on an attached storage, and its window says so. **Obtain** fills it as usual.
- The storage's good list shows only goods the building takes. This also works while either of the two is a construction site. The list is empty when the building uses none of the goods the storage can hold, and the window says so. When there is only one good, it is picked automatically once the storage is attached.
- **Prioritized by haulers** stays in sync between the storage and its building.

### Output mode

With **Holds the building's products (output)** ticked, the storage raises the limit for a good the building makes instead of one it takes. The building keeps working past its own output room, and haulers collect the products through its entrance. When the option is unticked or the storage is removed, products already made stay in the building until haulers take them. The choice is saved per storage; saves from before 0.4 load in input mode.

After a workshop switches recipe, a storage keeps the good the player picked, and its window says when the building isn't using that good.

### Changes to the game

Small Harmony patches in three places: the storage good list, the recipe stock limit of workshops, and the amount shown in the window of an attached storage, base game storage included. Some private inventory members are set by reflection. If a game update renames them, the mod turns attaching off and writes an error to `Player.log`.

## Settings

The **Attached Storage settings** button in a storage window opens them.

| Setting | Default | What it does |
|---|---|---|
| Attach storage to touching buildings | off | Default for base game storage |
| Haulers can take goods from attached storage | off | Default for base game storage; when off, goods stay for the building |
| Fast neighbour check | on | Storages look again only when a building next to them changes, and base game storage with nothing to feed rests in between |
| Spread attached storage checks over ticks | on | Storages don't all check at the same moment; applies from the next load |
| Building window: retry a missing row at most once a second | on | Less work while a building window is open |

A storage's own checkboxes override the first two and are saved with the game.

## For mod authors

Any stockpile blueprint can become attached storage without a change to this mod:

```json
"AttachedStorageSpec": { "Faces": ["Side", "Top", "Under"], "Modes": ["Input", "Output"] }
```

Capacity and good type come from the stockpile itself. Empty `Faces` means all three. Empty `Modes` means Input only.

A building can limit what attaches to it:

```json
"AttachedStorageHostSpec": { "MaxAttachments": 4, "AllowedFaces": ["Side", "Top"], "OutputAllowed": true }
```

A building without this spec accepts every face and output, with no limit. With it, output needs `"OutputAllowed": true`, a `MaxAttachments` of 0 means no limit, and empty `AllowedFaces` means all faces.

A storage that attaches to nothing on its first check logs why, once: `[AttachedStorage] <name> at <coords> attaches to nothing: ...`.

## Works with other mods

- These buildings used to be part of Decor and Leisure. Use Decor and Leisure 0.30 or newer with this mod. Existing buildings in your saves keep working.

## Known limitations

- Picking another good in an attached base game storage while the game is paused shows the previous good's number until the game runs. Only the shown number is old; no goods move.
- Emptying a storage that holds a building's products wasn't tried in the game.

## Build it yourself

You need PowerShell 7, the .NET SDK, your own copy of Timberborn and the Harmony mod. The game's files are not included here. The build runs offline and writes to `staging/`, never to the Mods folder.

```powershell
pwsh -File scripts/Build-Package.ps1 -GamePath "<your Timberborn folder>"
```

If Harmony is not in the same Steam library as the game, add `-HarmonyPath "<folder>"`.

The script also builds a second DLL from `removal/`. It makes saves load after the mod is removed. [How safe removal works](removal/README.md).

## Report a problem

Post in the Discussions tab of the [Workshop page](https://steamcommunity.com/sharedfiles/filedetails/?id=3860053034) and attach your full log:

1. Close the game right after the problem happens, because the log is replaced each time the game starts.
2. Press Win+R, paste `%USERPROFILE%\AppData\LocalLow\Mechanistry\Timberborn` and press Enter.
3. Take `Player.log`, or `Player-prev.log` if you already restarted the game.
4. If the game showed an error window, also take the newest zip from `Documents\Timberborn\Error reports`.
5. Upload the files to a file host and paste the link in your post, with what you were doing and your mod list.

## About

- Version described: 0.4.9.5. The version history is in the Workshop page's Change Notes.
- Made with the help of AI: AI tools were used to write, test and document this mod.
- Licence: [MIT](LICENSE). You may reuse and change this code if you keep the copyright notice. It covers this repository only, not the game or other mods.
- This is a fan-made mod. It is not made or endorsed by Mechanistry.
