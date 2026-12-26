# Safe removal

Lets a save made with Attached Storage load cleanly after the mod is removed. It is compiled into a small second DLL, `TimberbornAttachedStorage.SafeRemoval.dll`, that ships with the mod. It needs no Harmony and no other mod.

## How it works

- **On save**, every building of the mod is moved, whole, into a singleton named after the DLL. The base game ignores
  singletons it does not know. In its place the save gets a base-game stand-in from `standins.txt`:
  - `Mod=Stock`: the closest building of the same type, with the same id, position, workers and settings, but empty and with no
    good selected. It may be smaller than the original.
  - `Mod=Stock?`: the same, but it needs parts of the cells that the original leaves free, so it is skipped when anything else
    (such as a path) shares those cells.
  - `;Stock*3x3` after either: one 1x1 building per tile, used instead when something stands on the building.
  - `Mod=`: nothing fits, so the place is left empty. Only the underground storages.
- **On load with the mod**, the stand-ins are dropped and the original buildings return with everything they had.
- **On load without the mod**, the stand-ins are ordinary base-game buildings. There is no "unknown type" message.

The running game is never changed; only the save data is.

## Limits

- Protection starts with the first save made with a version that has the DLL. Older saves behave as before.
- Saving again without the mod makes the removal final: the base game drops the stored buildings.
- Unfinished construction sites get no stand-in, unless something stands on them and the map has a carrier for them. They return with the mod.
- A stand-in can have fewer places than the building. Visitors beyond them stay outside or turn back, and then choose again. The
  log shows "Reserved slots (9) of ... are out of bounds (0 to 8)!" for those on their way. It is harmless and stops once they
  have arrived. Beavers keep their saved visit, so loading the save with the mod puts everyone back.
- Goods inside a replaced building do not move to the stand-in. Attached Storage keeps its goods in the host building, which
  keeps them. In both modes the host can then hold more than its normal limit. It keeps everything, but stops making a product
  that is over the limit until haulers or its workers have moved the excess to a storage with room for it.

## Build

`scripts/Build-Package.ps1` builds this DLL together with the mod and puts it in the package. The DLL's name must stay the same, because saves hold the buildings under it.

`standins.txt` has one line for each building and faction. Add a line when you add a building.

The code is shared by several mods, so parts of it, such as the ones for stacked buildings and ruins, are not used by Attached Storage.
