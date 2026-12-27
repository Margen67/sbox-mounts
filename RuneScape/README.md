# 2009Scape revision 530 mount

The mount reads the original cache through the read-only Steam filesystem. Keep both the cache and the server data outside the checkout.

## Install

From the RuneScape folder use the .NET 11 SDK. The build and inspection commands use the .NET libraries and shared mount source. They need no Python, PowerShell or external NuGet dependencies. Point `FACEPUNCH_ENGINE` or `--engine` at the engine folder for nonstandard Steam libraries.

For the initial setup, link the cache and server config folders under `mounts/RuneScape/Assets/2009scape` in the engine installation. Windows users can use the existing junction helper once.

```powershell
.\Connect-Cache.ps1 -Sbox "${env:ProgramFiles(x86)}\Steam\steamapps\common\sbox"
```

On Linux use directory symlinks with the same names. Building requires native ProjectBuild and ShaderCompiler tools or their runnable managed DLLs in `bin/managed`. Only Windows has been tested.

```sh
dotnet run --project Tools -- check
dotnet run --project Tools
dotnet run --project Tools -- --install
```

Close the editor before installing. The default build stages output under `build/RuneScape`. For validation or inspection on a machine without s&box pass `--cache /path/to/cache`.

| Junction | Default target |
| --- | --- |
| Assets/2009scape/cache | %USERPROFILE%/2009scape/cache/runescape |
| Assets/2009scape/configs | Server/data/configs in the adjacent 2009scape checkout |
| Assets/2009scape/music | Server/data/cache if available, configurable with `-MusicCache` |

The server files are npc_configs.json, npc_spawns.json, item_configs.json, door_configs.json, music_regions.json and xteas.json. Windows programs can write through junctions. Unlink them before cleaning the installation.

3. Restart s&box and enable 2009Scape. In Sandbox, open Lumbridge with this console command.

```
map mount://2009scape/maps/Lumbridge.scene
```

The origin is tile 3232,3232. Each region is 64 tiles square. The active window covers the current region plus its eight neighbors, with a surrounding data margin for shared heights and colors. The host includes the players' windows. Workers read region data, prepare terrain, place scenery triangles and decode textures. Workers also compute bounds and pack vertex and index buffers. Workers cook complete collision meshes. The scene thread attaches colliders, uploads buffers incrementally and spawns prefabs. Map groups are cached in FileSystem.Data under rs/maps. Reuse requires a byte-for-byte match with the packed input. A controller entering unfinished terrain returns to its last loaded position, including in noclip.

## Console

| Command | Purpose |
| --- | --- |
| `rs.teleport Varrock` | Travel to a named map |
| `rs.teleport 50 50` or `rs.teleport 12850` | Travel by region coordinates or packed region ID |
| `rs.teleport 3218 3283 2` | Travel to tile X Y and optional floor 0–3. The floor defaults to 0 |
| `rs.setspawn` | Save current position and view after death for this player and session. Accepts teleport destinations or `reset` |
| `rs.debug_ids textures_unmapped` | Show textures without global or applicable model rules. Excluded from all |
| `rs.getpos` | Print tile, nearest plane, region, packed ID, local tile, world position and camera pitch and yaw |
| `rs.debug_ids models,npcs` | Show a case-insensitive comma-separated selection of models, npcs, entities, objects and textures |
| `rs.debug_ids all` | Show all regular categories and missing interaction warnings |
| `rs.debug_ids off` | Clear the selection |
| `rs.friendlyfire false` | Protect allied NPCs from damage. Defaults to true. Follow is disabled on streamed RuneScape maps |
| `rs.debug_ids_distance 320` | Label distance in s&box units, 1 to 8192 |
| `rs.interpolate true` | Interpolate animation keys. Texture motion switches live between smooth playback and 50 Hz client ticks. Restart to rebuild cached model clips |
| `music_volume 0.25` | Set the built-in s&box music volume from 0 to 1 |
| `rs.ambient_volume 0.85` | Set area sound volume from 0 to 1 |

## Map selector and travel

Use quotes around multiword destinations, for example `rs.teleport "Grand Exchange"`. Numeric coordinates also accept commas and underscores, as in `rs.teleport 3218,3283,2` or `rs.teleport 50_50`. Compact aliases still work with this command. The selector uses the spell's landing tile and plane. Travel moves the player immediately and holds them while collision loads. It searches outward if the target is obstructed. Numeric region travel starts at the center. Previews read terrain and walls from the original world map in index 23 without label or icon layers. Paddewwa uses the surface above its dungeon.

| Source | Names |
| --- | --- |
| Modern and alternate | Lumbridge, Varrock, Grand Exchange, Falador, Camelot, Seers Village, Ardougne, Watchtower, Trollheim, Ape Atoll |
| Ancient | Edgeville, Paddewwa, Senntisten, Kharyrll, Lassar, Dareeyak, Carrallangar, Annakarl, Ghorrock |
| Lunar, including shared group destinations | Lunar Home, Moonclan, Ourania, Waterbirth, Barbarian Outpost, Port Khazard, Fishing Guild, Catherby, Ice Plateau |
| Player house exterior portals | Rimmington, Taverley, Pollnivneach, Rellekka, Brimhaven, Yanille |
| Additional jewellery destinations | Draynor, Al Kharid, Karamja |

Use nearby doors, gates, portals and climbable scenery with the use key. With the context cursor visible, point at scenery and right-click for its cache options. The mount opens its own menu. Batched scenery uses collision triangle ranges to look up the object. If the trace has no triangle, the nearest placement is an estimate. Examine is excluded.

Door replacements read door_configs.json. Standard paired doors, gates, automatic closing, the Wizard Guild portals, altar exits, Lumbridge Swamp, Isafdar and Trollweiss cave links, plane changes and special ladder endpoints have handlers. Unusual doors, cave entrances, conditional routes, locks, house instances and quest state are incomplete. Unsupported actions report diagnostics while ID display is enabled.

The server implements object interactions in Java and Kotlin. The client runs RuneScript separately. RuneScript.cs reads IF3 widgets and executes a bounded subset of index 12 on-load scripts, including local variables, branches, calls, arithmetic, visibility and text. Signposts and bank previews exercise this path. Missing opcodes are reported with the script and instruction when debugging. Inventory transactions and full interactive interfaces remain unsupported.

## Spawn commands

```
spawn mount:mount://2009scape/models/parts/00025.vmdl
spawn mountprefab:mount://2009scape/entities/npcs/npc_00000.prefab
spawn mountprefab:mount://2009scape/entities/npcs/npc_00100.prefab
spawn mountprefab:mount://2009scape/entities/npcs/npc_01769.prefab
spawn mountprefab:mount://2009scape/entities/object_npcs/npc_02559.prefab
spawn mountprefab:mount://2009scape/entities/weapons/weapon_01205.prefab
```

Set `rs.scale 1.1` to restore the default. The saved range is 0.1 to 5. Restart after changing scale to refresh loaded models and terrain together. Four-digit NPC IDs preserve numeric order in Sandbox’s text sort. Old unpadded paths still resolve.

## Source data and limits

* The [RT4 client](https://gitlab.com/2009scape/rt4-client/-/tree/61b952d/client/src/main/java/rt4) supplies SceneGraph tile outlines, PerlinNoise heights, FluType and FloType floors, texture operations, Environment and FogManager defaults, light cycles and ridged water noise. Cache indexes 5, 8, 9 and 26 supply regions, sprites, material graphs and texture metadata. Native HD mode preserves textures explicitly flagged for 64-pixel sampling.
* The mount translates lighting to s&box ambient, directional and point lights. The directional light casts dynamic shadows. The sky uses RT4's atmospheric clear color. Water uses the underwater terrain, overlay color and opacity, and animated noise. These shaders approximate the client’s fixed-function rendering. Custom light presets, full underwater camera effects and exact overlay transitions are incomplete.
* Index 16 scenery is batched by region. Models use the placement shape where available. Conditional object variants use the first visible form. Seasonal overrides and quest state are unavailable.
* The [server](https://gitlab.com/2009scape/2009scape/-/tree/0fdbf323d/Server) supplies NPC placements, facing and walk flags. NPC.java supplies the default home radius and random timing. Native NPCs use s&box physics and obstruction tests for roaming. Scripted routes, special movement types, exact pathfinding, respawn timers and full server combat are incomplete. Friendly NPCs take damage and use 3 HP when their source health is absent or zero.
* Non-weapon items are models under models/items. The weapon tab uses equipment slot 3. Test swings require a melee interface, attack speed and attack animation in the server data. Eligible weapons use a shared 80-unit melee trace with 10 Sandbox damage. Bows, crossbows and thrown weapons use server equipment data and the accurate ranged damage formula at level 99 with no additional ammunition bonus. Combat spells appear individually under Weapons, using a shared staff. SpellType and server spell handlers provide base maxima. AttackMotion samples both upper arms and forearms, preserving the target rig’s limb lengths. Worn weapons attach to hold_R using the native bind-space hand socket. Projectiles use a trace. Runes, ammunition consumption, debuffs, teleblocking, area effects, accuracy and equipment requirements are incomplete.
* Human skeletons are matched by anatomical skin groups across animation sets, including alternate waist and robe anchors. Compatible human and goblin skeletons use 13-body ragdolls. Other skeletons use a single body. Missing sounds are skipped. Object NPC classification is inferred from interactions, stats and movement.
* HD model mapping includes cylindrical, planar and spherical projections. Mixed underlays use an opaque base and additional ordered passes with corner alpha. [Garryscape](https://github.com/Margen67/Garryscape) supplies reference model and floor IDs for native s&box surfaces, non-solid parts, texture-specific collision, seam strips and visual caps. Seam strips and caps inherit collision from the selected model and texture. Static placement meshes preserve the original triangles. Repairs are selective. Open, concave or nonplanar boundaries may remain visible. Source collision simplification is omitted. Animated scenery uses cache skin groups and static collision. Animation keys use the client’s 50 Hz clock.
* Water uses tagged trigger strips with native buoyancy and swimming. Shorelines and waterfowl movement use tile coverage. Water fog uses a per-tile surface, bed and color field to shade submerged geometry. Combat uses hull sweeps, floor checks, bounded local routing and a progress timeout. Ragdolls start from the live pose.
* Music uses region assignments, index 6 songs, index 15 patches and the original index 14 Vorbis or index 4 synthesized samples. A partially populated client cache can lack songs and instruments. The optional server cache supplies them. Song530 decodes the packed event streams and mixes the original sample loops at 22,050 Hz. It uses 100 Hz patch envelopes, vibrato, sustain, expression, volume and pitch bend from the client. Stereo pan, portamento, some controllers and exclusive note groups remain incomplete. The final mono stream is peak normalized.

## Maintenance and checks

Edit [overrides.rules](Code/Revision530/overrides.rules). The generator validates the rules against cache models before compiling a fresh staged SurfaceRules.g.cs. Surface names resolve in the engine.

```text
61
  texture
    damage
      type FireDamage
      amount 5
1570 // Example tree
  model
    surface wood
    solid true
    textures
      solid false
      8
        surface grass
    colors
      #804020
        solid true
      #0000
        damage false
    patchSeams
      boundaries false
      twoSidedTextures 8
```

Use two spaces per level, a single space between tokens and one property per line. Omit tabs, blank lines, trailing spaces and the final newline. Use `// text` after one space or at the preceding line's indentation. Block comments use `/* text */`. Use explicit booleans, integers or decimals like `.5` without redundant zeros. The default damage interval is .6 seconds. Use the shortest lossless RGB or RGBA hex spelling. Group identical blocks with ascending space-separated IDs or inclusive ranges like `1641-1645 1650`. Keep all expanded IDs in ascending order across groups. Split a group if another entry falls between its IDs. Each expanded ID must be unique. Texture lists follow the same rules. A single value needs no brackets.

Use `dotnet run --project Tools -- inspect` to write `build/inspection/models.jsonc` and `textures.jsonc`. Optional `--model 14821` and `--texture 30` filters narrow the reports. Each model has base triangle counts by texture and RGBA plus per-object recolors and retextures. The reverse index also includes object substitutions. Reports describe source triangles before seam repair and animation.

Each property resolves in order from face color, specific model texture, textured defaults, model, global texture and native behavior. Colors are pre-lighting palette RGB and inverse transparency on the original face. Global textures may disable collision. Only model rules can force it or set `"passableToPlayers"`. Damage intervals use seconds and contacts share a cooldown for identical rules per victim. FireDamage uses the engine fire and burn tags. RuneNpc actors are excluded.

Use `patchSeams true` for eligible boundaries or an indented block for more control. Set `boundaries false` to restrict repairs to explicit options. An undersideExtension continues a bottom strip across a recessed tile joint in native units. Openings can share a corner. The generated faces also contribute to collision. An object may set width, baseHeight and undersideWidth in native units. Set boundaries to false for edge-only repairs. Boundary constraints accept minHeight and minAbsNormalZ as exclusive lower bounds, maxHeight and maxAbsNormalZ as inclusive upper bounds, minHeightPercent and maxHeightPercent from 0 through 100, minArea, maxArea and maxWidth. A comment has no runtime cost.

[Regression instructions](Regression/README.md) cover the RT4 audio comparisons, camera alignment, s&box captures, doors, labels and weapon checks.

Use the s&box profiler to inspect `RS streaming` on the scene thread and `RS prepare` and `RS collision` on worker threads. A five-second Lumbridge capture in RuneScape Preview with warm disk data had a 1.56 ms median and 25.59 ms p95 for streaming, with one 188 ms spike. This includes scene integration and spawning. It does not measure the whole frame or guarantee a frame rate.

The texture browser uses `mount://2009scape/textures/00000.vtex` and other five-digit IDs. Each batch groups triangles by render mode. The shader reads the resident texture by bindless index. Vertex colours use gamma-encoded RGBA8 with linear alpha. Static upload vertices omit skin weights and indices. Neither layout needs tangents. The mount uses standard s&box lighting. Interpolation uses the sequence durations in 20 ms units and holds the final pose of non-looping clips.

The static scene uses triangle meshes, including seam repairs. The generated surface table selects a material per face. The `rs_passable` tag suppresses player movement collision and leaves weapon traces intact. Dynamic sandbox props keep simulatable shapes because ModelBuilder triangle meshes cannot be physically simulated. Mass uses a bulk estimate of 0.004 kg per cubic inch of model bounds, clamped to 0.05–10,000 kg. Ragdolls distribute this total across their bodies.

To reproduce the streaming benchmark, load Lumbridge in a fresh isolated editor scene, place a camera at (0,0,170), and measure 330 calls to Scene.GameTick at 1/60 second. Wait 16 ms between calls outside the timer. At tick 190 move the camera 3200 units along Vector3.Left. Compare the maximum time before and after the move, total tick time, number of ticks above 33 ms and number of loaded regions. This measures scene ticks, not GPU frames. Cache warmth, hardware and other editor activity affect the result.

For a smoke test, check the Grand Exchange clerks 6528–6531, kill NPCs 1, 180 and 1918 on a level surface, inspect the hands and knees, and spawn object NPC 233 to check the fishing animation. Check that door 36846 closes on its original tile and portal 2465 returns to tile 2983,3292. Use `rs.getpos` when reporting a bad tile or interaction.

### Shoreline regression checks

Run `Regression/compare.py` with the editor and capture arguments plus `--views 22 34 35 45`. Each view produces three images separated by one client yaw step. Check for checkerboard gaps, a visible whirlpool, white cracks along the bank and rectangular sand edges respectively. The runner restores the previous interpolation and ID filters after each editor probe. The projection comparison checks camera alignment. Inspect the images separately for material and geometry changes.

The underwater mesh uses the wet tile footprint for unpainted beds. Adjacent full edges split only where a raised shoreline midpoint requires a matching vertex. The rendered bed and its collision share those triangles.
