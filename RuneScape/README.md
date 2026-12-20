# 2009Scape revision 530 mount

The mount reads the original cache through the read-only Steam filesystem. Keep both the cache and the server data outside the checkout.

## Install

1. Build RuneScape.sbproj with ProjectBuild. Place package.local.runescape.dll in the installed sbox/mounts/RuneScape folder.
2. From this directory, install the shaders and create the junctions. Supply `-Cache` and `-Configs` to override the default sources.

```powershell
$sbox = 'C:\Program Files (x86)\Steam\steamapps\common\sbox'
$assets = Join-Path $sbox 'mounts\RuneScape\Assets'
$shaders = New-Item -Force -Type Directory "$assets\shaders\2009scape"
Copy-Item .\Assets\shaders\2009scape\*.shader $shaders.FullName
& "$sbox\bin\managed\ShaderCompiler.exe" -slang -assets $assets
.\Connect-Cache.ps1 -Sbox $sbox
```

| Junction | Default target |
| --- | --- |
| Assets/2009scape/cache | %USERPROFILE%/2009scape/cache/runescape |
| Assets/2009scape/configs | Server/data/configs in the adjacent 2009scape checkout |
| Assets/2009scape/music | Server/data/cache if available, configurable with `-MusicCache` |

The server files are npc_configs.json, npc_spawns.json, item_configs.json, music_regions.json and xteas.json. Windows programs can write through junctions. Unlink them before cleaning the installation.

3. Restart s&box and enable 2009Scape. In Sandbox, open Lumbridge with this console command.

```
map mount://2009scape/maps/Lumbridge.scene
```

The origin is tile 3232,3232. Each region is 64 tiles square. The active window covers the current region plus its eight neighbors, with a surrounding data margin for shared heights and colors. The host includes the players' windows. Workers read region data, prepare terrain, place scenery triangles and decode textures. s&box model uploads, collision cooking and prefab creation still run on the main thread. A controller entering unfinished terrain returns to its last loaded position, including in noclip.

## Console

| Command | Purpose |
| --- | --- |
| `rs.teleport Varrock` | Travel to a named map |
| `rs.teleport 50 50` or `rs.teleport 12850` | Travel by region coordinates or packed region ID |
| `rs.debug` | Toggle labels with no arguments on a loaded 2009Scape map. Shows object (O), NPC (N) and model (M) labels |
| `rs.debug_distance 320` | Set label range in s&box units |
| `music_volume 0.25` | Set the built-in s&box music volume from 0 to 1 |
| `rs.ambient_volume 0.85` | Set area sound volume from 0 to 1 |

Named starts include Lumbridge, Varrock, Falador, Draynor, AlKharid, Edgeville, Camelot, Ardougne and Yanille. Travel waits for collision and searches for a clear ground-level landing near the requested tile. The use key swings openable doors and gates. Wizard Guild portals and runecrafting altar exits use their server destinations. Other scripted travel and quest checks are incomplete.

## Spawn commands

```
spawn mount:mount://2009scape/models/parts/000/25.vmdl
spawn mountprefab:mount://2009scape/entities/npcs/0000.prefab
spawn mountprefab:mount://2009scape/entities/npcs/0100.prefab
spawn mountprefab:mount://2009scape/entities/npcs/1769.prefab
spawn mountprefab:mount://2009scape/entities/object_npcs/2559.prefab
spawn mountprefab:mount://2009scape/entities/weapons/1205.prefab
```

Set `rs.scale 1.1` to restore the default. The saved range is 0.1 to 5. Restart after changing scale to refresh loaded models and terrain together. Four-digit NPC IDs preserve numeric order in Sandbox’s text sort. Old unpadded paths still resolve.

## Source data and limits

* The [RT4 client](https://gitlab.com/2009scape/rt4-client/-/tree/61b952d/client/src/main/java/rt4) supplies SceneGraph tile outlines, PerlinNoise heights, FluType and FloType floors, texture operations, Environment and FogManager defaults, light cycles and ridged water noise. Cache indexes 5, 8, 9 and 26 supply regions, sprites, material graphs and texture metadata. Native HD mode preserves textures explicitly flagged for 64-pixel sampling.
* The mount translates lighting to s&box ambient, directional and point lights. The directional light casts dynamic shadows. The sky uses RT4's atmospheric clear color. Water uses the underwater terrain, overlay color and opacity, and animated noise. These shaders approximate the client’s fixed-function rendering. Custom light presets, full underwater camera effects and exact overlay transitions are incomplete.
* Index 16 scenery is batched by region. Models use the placement shape where available. Conditional object variants use the first visible form. Scripts, seasonal overrides and quest state are outside this implementation.
* The [server](https://gitlab.com/2009scape/2009scape/-/tree/0fdbf323d/Server) supplies NPC placements, facing and walk flags. NPC.java supplies the default home radius and random timing. Native NPCs use s&box physics and obstruction tests for roaming. Scripted routes, special movement types, exact pathfinding, respawn timers and full server combat are incomplete. Friendly NPCs take damage and use 3 HP when their source health is absent or zero.
* Non-weapon items are models under models/items. The weapon tab uses equipment slot 3. Test swings require a melee interface, attack speed and attack animation in the server data. Eligible weapons use a shared 80-unit melee trace with 10 Sandbox damage. Other equipment can be held without firing. The hands use a static s&box pose.
* Human skeletons are matched by anatomical skin groups across animation sets, including alternate waist and robe anchors. Compatible human and goblin skeletons use 13-body ragdolls. Other skeletons use a single body. Missing sounds are skipped. Object NPC classification is inferred from interactions, stats and movement.
* HD model mapping includes cylindrical, planar and spherical projections. Mixed underlays use a single four-texture pass. [Garryscape](https://github.com/Margen67/Garryscape) supplies reference model and floor IDs for native s&box surfaces, non-solid parts and narrow visual seam repairs. The overrides cover selected models. Door hinges use mesh bounds. Animated scenery uses cache skin groups and static collision. Timing uses a uniform rate per sequence.
* Water uses tagged trigger strips with native buoyancy and swimming. Shorelines and waterfowl movement use tile coverage. Combat checks direct routes and floor support. Ragdolls start from the live pose.
* Music uses region assignments, index 6 songs, index 15 patches and the original index 14 Vorbis or index 4 synthesized samples. A partially populated client cache can lack songs and instruments. The optional server cache supplies them. Playback is a mono mix with pitch, looping, sustain and volume envelopes. Pitch bends, vibrato, tile-specific changes and some controller events are incomplete. Unavailable patches are skipped.
