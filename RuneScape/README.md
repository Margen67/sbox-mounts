# 2009Scape revision 530 mount

The mount reads local assets on demand through s&box's read-only Steam filesystem. Keep cache and server data outside the source checkout.

## Install

1. Build RuneScape.sbproj with ProjectBuild. Place package.local.runescape.dll in the installed sbox/mounts/RuneScape folder.
2. Run the following in PowerShell from this source directory. Supply `-Cache` or `-Configs` for other source locations.

```powershell
.\Connect-Cache.ps1 -Sbox 'C:\Program Files (x86)\Steam\steamapps\common\sbox'
```

The script creates these junctions under the installed RuneScape mount.

| Junction | Default target |
| --- | --- |
| Assets/2009scape/cache | %USERPROFILE%/2009scape/cache/runescape |
| Assets/2009scape/configs | Server/data/configs in the adjacent 2009scape checkout |

The mount uses `InitializeContext.GetFileSystem(590830)`. Windows tools can still write through the junctions. Update the DLL in place. Before cleaning the installation, unlink the junctions themselves without deleting their contents.

3. Restart s&box and enable 2009Scape. Use the mounted model browser for props and the NPC menu for actors. Example Sandbox console commands follow.

```
spawn mount:mount://2009scape/models/parts/000/25.vmdl
spawn mountprefab:mount://2009scape/entities/npcs/494.prefab
spawn mountprefab:mount://2009scape/entities/npcs/1769.prefab
spawn mountprefab:mount://2009scape/entities/object_npcs/2559.prefab
spawn mountprefab:mount://2009scape/entities/objects/0.prefab
spawn mountprefab:mount://2009scape/entities/weapons/1205.prefab
```

## Resource layout

Set `2009scape_scale 1.1` in the console to restore the default scale. The saved setting accepts 0.1 to 5. Restart s&box to refresh previously loaded models.

* NPC prefabs follow the other mounts' entities/npcs convention. Numeric filenames and ID-first titles keep the same sort key before and after loading. Lumbridge Goblin is 1769.
* The mount reads server configuration once and builds models on demand. It combines spawn movement data, animation availability, interactions and combat data to distinguish mobile NPCs, stationary actors and object NPCs. This classification is approximate. Only mobile allies can follow.
* Passive combatants retaliate against attacking players. Combat uses simplified melee with size-dependent reach. Damage, timing and sounds use server data where available. There are no accuracy rolls, special attacks, loot or quests.
* The engine interpolates animation poses at uniform intervals. Long terminal holds are trimmed from death clips. Compatible goblin rigs use a 13-body ragdoll. Other rigs use a single physics body. Missing sounds are skipped.
* Entities include static object NPCs and index 16 scenery. Unnamed objects use their IDs. Records with no visible geometry have no collider. The mount displays a single shape or variant per object.
* Weapons use the server weapon slot and index 19 model references. All share a test swing with 80 units of reach and 10 Sandbox damage, including ranged weapons.
* Index 7 props are grouped by hundreds. Empty meshes are excluded from the prop browser. Models use lit materials, smoothed normals and backface culling. Procedural texture layers are unsupported.
