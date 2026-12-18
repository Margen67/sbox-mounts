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
| Assets/rs530/cache | %USERPROFILE%/2009scape/cache/runescape |
| Assets/rs530/configs | Server/data/configs in the adjacent 2009scape checkout |

The mount uses `InitializeContext.GetFileSystem(590830)`. Windows tools can still write through the junctions. Update the DLL in place. Before cleaning the installation, unlink the junctions themselves without deleting their contents.

3. Restart s&box and enable 2009Scape. Use the mounted model browser for props and the NPC menu for actors. Example Sandbox console commands follow.

```
spawn mount:mount://rs530/models/parts/000/25.vmdl
spawn mountprefab:mount://rs530/entities/npcs/494.prefab
spawn mountprefab:mount://rs530/entities/npcs/lumbridge_goblin.prefab
```

## Resource layout

* Index 7 models are grouped by hundreds. Model 24455 lives under `models/parts/244/24455.vmdl`. Props use a bounding box for collision. The 32 empty or fully transparent revision 530 records are excluded.
* Index 18 NPCs are joined to npc_configs.json by ID once per mount. Meshes and animations are built lazily. Only definitions with a visible body are listed. Conditional forms with no body of their own are represented by their individual variants.
* NPCs with no Attack option join the ally faction. Press Use to toggle the engine's FollowSchedule. On maps without navigation data an ally can walk directly toward a visible leader.
* Attackable NPCs use simplified melee. HP, strength, strength bonus, attack interval and combat sequences come from the server rows where present. Missing fields use defaults. One server tick is 0.6 seconds. The melee maximum uses the strength formula in MeleeSwingHandler.kt. There are no accuracy rolls, special attacks, loot or quest logic.
* The standard lit material uses face colors and smooths neighboring normals across shared vertices up to a 60 degree crease. Flat faces stay flat. Backface culling is enabled. Procedural texture layers are not decoded.
* AnimationBuilder interpolates original key poses at a uniform rate per sequence. Total duration is preserved, but unequal key intervals become evenly spaced. A final 300-tick despawn pose is excluded from death clips.
* NPC 1769 keeps its original spawn path, three cache-synthesized sounds and 13-body ragdoll. Other NPCs use a single physics body and no custom combat audio. Their appearance and motion depend on the available skin groups and animations.
