# RuneScape mount for s&box

Explore 2009Scape maps, browse models and textures, and spawn NPCs and weapons from the revision 530 cache.

[Install](#install) · [Console](#console) · [Travel](#travel) · [Overrides](#overrides) · [patchSeams](#patchseams) · [Development](#development)

## Install

Use the **.NET 11 SDK** and run the commands below from the `RuneScape` directory. Keep the original cache and server data outside the checkout.

Close s&box and its editor, then run

```sh
dotnet build Tools -t:Install
```

The installer creates missing Windows junctions or Linux directory symlinks under `mounts/RuneScape/Assets/2009scape`. It reuses valid directories and never replaces existing data or links.

| Client | Default cache directory |
| --- | --- |
| Windows | `%USERPROFILE%/2009scape/cache/runescape` or `%APPDATA%/2009scape/cache/runescape` |
| Linux | `$XDG_DATA_HOME/2009scape/cache/runescape` (defaults to `~/.local/share/2009scape/cache/runescape`) |
| Linux Flatpak | `~/.var/app/org._2009scape.Launcher/data/2009scape/cache/runescape` |

To specify a different cache, point `CachePath` at the directory containing `main_file_cache.dat2`.

```sh
dotnet build Tools -t:Install -p:CachePath="/path/to/cache/runescape"
```

The installer looks for `configs` in `Server/data/configs` in the adjacent `2009scape` checkout. It links `Server/data/cache` as `music` if that directory contains `main_file_cache.idx14`. To switch sources, unlink the corresponding link first. Leave the source files intact.

Set `FACEPUNCH_ENGINE` for a custom Steam library. The build needs ProjectBuild and ShaderCompiler or their runnable managed DLLs in `bin/managed`.

Restart s&box, enable **2009Scape**, then select a destination or run this in the Sandbox console.

```text
map mount://2009scape/maps/Lumbridge.scene
```

The editor streams scenery and lighting in Edit mode. To walk around in Play mode, your project needs a camera and player controller.

## Console

Square brackets mark optional arguments. For coordinates, use spaces, commas or underscores.

| Command | Arguments | Description |
| --- | --- | --- |
| `rs.teleport` | `Varrock` or `"Grand Exchange"` | Go to a named destination. Quote names containing spaces. |
| `rs.teleport` | `50 50` or `12850` | Go to a region center by coordinates or packed ID. |
| `rs.teleport` | `3218 3283 [floor]` | Go to a tile. Floors range from 0 to 3 and default to 0. |
| `rs.setspawn` | `[destination]` or `reset` | Set your respawn point for this session. Omit the destination to save your current position and view. |
| `rs.pnpc` | NPC ID or `off` | Change your local appearance without changing player physics. Humanoids follow the s&box skeleton. Other creatures use their own idle and walk sequences when available. |
| `rs.getpos` | — | Print tile, plane, region, local coordinates, player and camera positions, pitch and yaw. |
| `rs.debug_ids` | `models,npcs` | Show any comma-separated combination of models, NPCs, entities, objects and textures. Case-insensitive. |
| `rs.debug_ids` | `colors` or `vertex_colors` | Show distinct pre-lighting triangle colors as `#RRGGBBAA` after recoloring. Each debug row starts with `M` and the model ID. |
| `rs.debug_ids` | `all` or `off` | Show all regular categories and missing interaction warnings, or clear the display. |
| `rs.debug_ids_surface` | `wood`, `default` or `off` | Restrict ID labels to faces matching a surface name. Use `default` for faces without an assigned surface and `off` to clear the filter. |
| `rs.debug_ids_distance` | `1–8192` | Set the label range in s&box units. Default 320. |
| `rs.friendlyfire` | `true` or `false` | Allow damage to friendly NPCs. Default true. |
| `rs.interpolate` | `true` or `false` | Smooth animation keys. Texture motion updates immediately. Restart to refresh cached model clips. |
| `music_volume` | `0–1` | Adjust s&box music volume. |
| `rs.ambient_volume` | `0–1` | Adjust area sounds. |

To find textures without a surface assignment, run `rs.debug_ids textures` followed by `rs.debug_ids_surface default`. The filter ignores case and checks each face after color, model and texture overrides. A collision or damage setting alone does not assign a surface.

## Travel

Named maps use their landing tile and floor. Travel moves you immediately, holds you while collision loads, and searches nearby if the destination is blocked. Unloaded regions block movement even in noclip.

| Source | Names |
| --- | --- |
| Modern and alternate | Lumbridge, Varrock, Grand Exchange, Falador, Camelot, Seers Village, Ardougne, Watchtower, Trollheim, Ape Atoll |
| Ancient | Edgeville, Paddewwa, Senntisten, Kharyrll, Lassar, Dareeyak, Carrallangar, Annakarl, Ghorrock |
| Lunar, including shared group destinations | Lunar Home, Moonclan, Ourania, Waterbirth, Barbarian Outpost, Port Khazard, Fishing Guild, Catherby, Ice Plateau |
| Player house exterior portals | Rimmington, Taverley, Pollnivneach, Rellekka, Brimhaven, Yanille |
| Additional jewellery destinations | Draynor, Al Kharid, Karamja |

Press **Use** near doors, gates, portals or ladders. With the context cursor visible, right-click scenery for more actions. Some locks, quest routes and interfaces are incomplete. Use `rs.debug_ids all` for diagnostics and `rs.getpos` when reporting a location.

## Browse and spawn assets

Search for `2009scape` in the Asset Browser. Mounted paths use five-digit IDs, including textures such as `mount://2009scape/textures/00000.vtex`.

```text
spawn mount:mount://2009scape/models/parts/00025.vmdl
spawn mountprefab:mount://2009scape/entities/npcs/npc_00100.prefab
spawn mountprefab:mount://2009scape/entities/object_npcs/npc_02559.prefab
spawn mountprefab:mount://2009scape/entities/weapons/weapon_01205.prefab
```

## Overrides

Edit [overrides.rules](Code/Revision530/overrides.rules), run `dotnet run --project Tools -- check`, then rebuild and install. The build generates `SurfaceRules.g.cs` from the rules. Surface names resolve in s&box.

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
			#281810
				solid true
			#000
				damage false
```

Each top-level ID can contain a global `texture` rule, a `model` rule, or both. Each property inherits independently. The first matching value wins in the following order.

1. Model face color, before lighting, with alpha derived from face transparency.
2. A numbered texture under the model's `textures` block.
3. The model's `textures` defaults for all textured faces.
4. The model's defaults.
5. The global texture rule, then native behavior.

Use `solid false` to disable collision. Repeating an inherited `solid true` or assigning the same surface as the fallback is an error. A more specific rule can restore collision after `false` or `passableToPlayers`. Model rules also accept `solid true` to force collision or `solid passableToPlayers` to allow walking through while keeping weapon hits. Damage intervals are in seconds and default to `.6`. Identical damage rules share a cooldown per victim. RuneScape NPCs are exempt.

### Inherit rules

Use `inherit texture ID` or `inherit model ID` to reuse an existing block. References can point forward. The generator copies all properties at build time and applies local changes last, including nested settings. Inherited texture IDs must exist on the receiving model.

```text
638
	texture
		surface water
		solid false
1667
	model
		textures
			80
				inherit texture 638
				solid true
```

In this example, texture 80 on model 1667 keeps the water surface but forces collision. For whole models, use `inherit model 1565` directly under `model`. Only properties valid at the destination can be inherited.

Write single properties directly. For shared blocks with multiple properties, use the lowest matching ID as the source. If model 1570 only inherits model 1565, reference 1565 directly. A chain is valid when the intermediate rule changes a property. Missing references, cycles and redundant chains are errors.

Every color must occur on the source model or one of its object recolors, including the alpha channel. Grouped and inherited rules are checked on each model. Use `dotnet run --project Tools -- inspect --model 1570` to find valid colors.

### File format

- Indent with one tab per level. The included [EditorConfig](Code/Revision530/.editorconfig) sets the tab width to two columns. Use one space between tokens. Omit blank lines, trailing whitespace and the final newline.
- Keep IDs unique and ascending across groups. Use `12 13` or inclusive ranges like `12-15` for shared rules. Merge neighboring groups with identical rules, even across gaps. Write `77 78 80` with one shared block. If 79 has a different rule, keep it between `77 78` and `80`.
- Write `.5` instead of `0.50`. Use the shortest lossless hex color, such as `#abc`, `#abcd`, `#804020` or `#80402080`.
- Put one space before an inline `// comment`. Standalone comments follow the preceding line's indentation. Block comments use `/* text */`.

## patchSeams

Use `patchSeams` under **model** with the source model ID. Use `rs.debug_ids models,textures` to identify it. A missing face, a narrow crack and a one-sided surface need different repairs.

### Fill an opening

```text
1089
	model
		patchSeams true
```

The builder follows unmatched edges around an opening and fills eligible loops with triangles. Each new triangle takes its material and collision rule from the closest boundary edge. The patch uses boundary colors and projects UVs across the opening. The builder tests sightlines from each new triangle toward the outside of the mesh. It drops hidden patches before building collision. Irregular or incomplete loops can remain open.

A block enables the same repair with optional filters. For example, model 5356 only fills openings whose average rim height is at most one unit above the model bottom.

```text
5356
	model
		patchSeams
			maxHeight 1
```

### Close the bottom of a railing

```text
36536 // Bridge railing, bottom only
	model
		patchSeams
			boundaries false
			undersideWidth 25
			undersideExtension 3
```

This disables general filling, selects a narrow bottom strip and extends its outer edge three units to meet the bridge support. The top and sides keep their original faces.

### Show the back of selected faces

```text
1570
	model
		patchSeams
			boundaries false
			twoSided
				textures
					8
				colors
					#000
```

This adds a reverse face to triangles using texture 8 **or** opaque black. A triangle matching both gets one reverse face. Both sides follow the same surface and collision rules, including `solid false` and player passability. Backface culling stays enabled. Omit either list to select by texture or color alone.

- `twoSided true` includes all faces, even untextured ones.
- `twoSided false` clears inherited selections without changing the other seam repairs.
- `textures true` selects every textured face. `colors true` selects every untextured face. An explicit color list can match either kind.
- `textures false` or `colors false` clears that selector. The other selector stays in effect, even when inherited from `twoSided true`.
- Use spaces or separate lines for multiple values. Texture IDs must be unique and ascending. Colors use the same pre-lighting RGBA format as collision rules. Each model must have the requested textures and colors.

### Combine repairs

```text
14821
	model
		patchSeams
			minAbsNormalZ .1
			undersideWidth 8
```

This skips vertical and nearly vertical openings during general filling and separately looks for narrow underside gaps. **Z is up.** A horizontal opening has an absolute Z normal of 1, a vertical opening has 0, and a slope falls between them. Taking the absolute value treats upward and downward normals alike.

### Options

Distances use native model units, with **128 units per tile**. Areas use square model units. Omit unused settings. The parser rejects redundant defaults such as `boundaries true` and `width 0`.

| Option | Default | Effect |
| --- | --- | --- |
| `boundaries` | On | Set to `false` to use only explicit repairs. Include at least one repair below. |
| `width` | Off | Stitch pairs of nearly parallel open edges with matching material and collision rules. Both endpoint gaps must fit within this distance. |
| `baseHeight` | Off | Extend open edges at the model base downward by this distance to form a skirt. |
| `undersideWidth` | Off | Look for lower strips up to this width across their narrow dimension. Useful when the same rim continues up the ends of a rail. |
| `undersideExtension` | Off | With `undersideWidth`, extend eligible bottom edges at local Y = −64 toward negative Y. Intended for recessed tile joints. |
| `twoSided` | Off | Use `true`, `false` or a block containing `textures`, `colors` or both. |

### Boundary filters

All supplied filters must match for a general fill. Explicit repairs such as underside strips have their own selection rules. Heights are measured from the model's lowest vertex. For a stepped rim split into upper and lower sections, each section is tested separately.

| Filter | Default | Test |
| --- | --- | --- |
| `minHeight`, `maxHeight` | Unrestricted | Average rim height must be **above** the minimum and **at or below** the maximum. Use `minHeight 0` to exclude the base. |
| `minHeightPercent`, `maxHeightPercent` | 0–100 | Height as a percentage of the model's full height, including both limits. Use `minHeightPercent 50` for the upper half. |
| `minAbsNormalZ`, `maxAbsNormalZ` | All orientations | Absolute Z normal must be **above** the minimum and **at or below** the maximum. Values range from 0 to 1. |
| `minArea`, `maxArea` | 0 to unlimited | Opening area, including both limits. |
| `maxWidth` | Unlimited | Maximum of the opening's X and Y spans. Unlike `width`, this limits the size of a hole to fill. |

Inspect the result from both sides and at nearby angles. Check collision as well as appearance. The [seam audit](Regression/README.md#seam-audit) flags possible leaks, including ends normally hidden by neighboring objects.

## Development

| Task | Command |
| --- | --- |
| Validate the rules | `dotnet run --project Tools -- check` |
| Build into `build/RuneScape` | `dotnet run --project Tools` |
| Export model and texture reports | `dotnet run --project Tools -- inspect` |
| Inspect one model | `dotnet run --project Tools -- inspect --model 14821` |
| Find uses of a texture | `dotnet run --project Tools -- inspect --texture 30` |

Validation and inspection also work without s&box when you append `--cache /path/to/cache`. Reports in `build/inspection` describe source triangles before animation and seam repair. `models.jsonc` groups texture and RGBA counts by model and object, including recolors and retextures. `textures.jsonc` lists models and object substitutions by texture.

### How the mount works

- **Streaming.** Each region covers 64 × 64 tiles. Workers prepare terrain, scenery, textures and collision for the current region and its eight neighbors. The scene thread uploads buffers, attaches colliders and spawns prefabs. Profile `RS streaming`, `RS prepare` and `RS collision` in s&box.
- **Rendering.** The [RT4 client](https://gitlab.com/2009scape/rt4-client/-/tree/61b952d/client/src/main/java/rt4) provides the reference for terrain, materials, lighting and animation timing. s&box lighting, underwater effects and terrain transitions can differ. [Garryscape](https://github.com/Margen67/Garryscape) provided reference IDs for surfaces and repairs.
- **Interactions.** The [server](https://gitlab.com/2009scape/2009scape/-/tree/0fdbf323d/Server) supplies NPC and item data. The mount handles selected object interactions and a subset of RuneScript widgets. Inventory transactions, quest state and full combat rules are incomplete.

[Regression tests](Regression/README.md) · [Assistant notes](AGENTS.md)
