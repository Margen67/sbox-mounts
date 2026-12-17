# Nu2

The Windows Steam mount for LEGO Star Wars: The Complete Saga uses app 32440.
Enable the game under s&box game mounts. Keep the original game installed.
No extraction or external decoder is required.

Open the console in Sandbox and run one of these commands.

~~~text
map mount://lswtcs/levels/map/map/map.scene
map mount://lswtcs/levels/bonus2/lego_city/lego_city.scene
map mount://lswtcs/levels/episode_i/negotiations/negotiations_a/negotiations_a.scene
~~~

## Data and coverage

* Seven DAT archives on the tested installation contain 12,459 entries. The version -3 index resolves
  names through the hash table. No duplicate paths were found. Later archives in ordinal,
  case-insensitive filename order win ties. Files are decompressed on demand.
* 260 level GSCs have matching terrain. 253 have static TER triangles and 176 have a start spline,
  including one namespaced start. The list includes cinematic scenes that lack playable starts or floors.
* 1,217 standalone resources include 688 GHGs and 529 other GSCs. Four have no drawable meshes.
  Rigid parts use bind transforms where joint links are present. Skin deformation, scripted visibility,
  animation and vehicle assembly are incomplete. Standalone physics uses an approximate convex hull.
* Display objects use the highest detail model in their LOD table. GIZ blowup records place static
  props, including 101 Cantina chairs and 18 LEGO City lamps. Other scripted GIZ systems are incomplete.
  The Asteroid Chase intro has an unsupported GIZ header and loads without those placements.
* Collision includes static terrain, object-linked TER meshes and tall walls. Props without linked
  collision use their visible triangles. Door meshes are excluded from linked collision for travel.
* Vertical TER faces block from both directions. In the Cantina test, 71 wall hits also blocked
  reverse traces. A player completed two consecutive round trips through the Episode I portal.
* DXT1/3/5 diffuse images retain their compressed mip levels, including partial chains. Only a lone
  base level gets filtered down with an alpha-weighted box filter. Standard samples with trilinear filtering.
* Normal and specular images are converted to Standard normal and roughness channels per supplied mip.
  Reflective LEGO pieces use approximate metalness and tint. Vertex color and alpha are approximated per
  material batch. Exact overlapping opaque triangles are consolidated for static levels. Original layered
  blending, animated indicators, lightmaps, environment reflections and scripted door states can differ.
* Maps read ambient, directional and local lights from version 3–5 RTL files. Camera lights use fixed
  directions, ambient light is global, and flicker and blend lights use a steady color. Subtractive
  lights and cast shadows are not reproduced. Light strengths are scaled for the engine. Standalone models use scene lighting.
* 1,147 archived PCM WAVs and 307 loose Ogg files are indexed. Level music uses the TXT music field.
  SFX attachments, spatial events, scripted music changes and original loop points are unresolved.

## Cantina

The hub, exterior and episode rooms share the MAP scene. TXT door blocks name SST0 splines.
The first four points bound the entrance. The next two supply a landing and facing direction.
Local travel checks a player hull at the destination, with nearby alternatives for blocked landing points.
Cross-level travel resolves a mounted scene and looks for the matching entrance there, then the level start.
Walking into a chapter entrance requests that chapter directly. No progression or selection screen is required.
For one-way chapters use the first console command above to return to the hub.

69 of the 81 hub door definitions resolve to a spline and destination. 20 are local. In editor tests,
all 20 had a viable landing, and a standard player activated 18 by walking through a trigger.
The two remaining one-way triggers (door_custard and mission_door) lacked a walkable approach in the test.
Some definitions have no matching spline or installed level, including the losttemple_a destination.
Platform motion, scripted puzzles, gates and surface properties are not reproduced.
A full multiplayer map change and long-running scene unload behavior remain unverified.

## Development

Open Nu2.sbproj in the editor or use the repository build process. To run the synthetic tests
with the .NET 11 SDK, set FACEPUNCH_ENGINE to the s&box installation and run from the repository root.

~~~powershell
dotnet run --project Nu2/Tests/Readers.csproj -c Release
~~~

Pass the installed TCS directory as the first program argument to scan the real archives read-only.
The scan tests conversion data, without creating engine GPU resources or playing sounds.

Format references include [tt-oldera-tools](https://github.com/stryderjoe/tt-oldera-tools)
(see ThirdPartyNotices.txt) and [BrickBench](https://github.com/BrickBench/BrickBench).
