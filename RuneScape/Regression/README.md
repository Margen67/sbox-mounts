# Revision 530 regression checks

Use Python 3.10+, .NET 11 and JDK 21. Provide a local checkout of the RT4 client (tested with 61b952d) and a complete 2009Scape server cache next to the server configs directory. The tests build the original Java audio and projection classes in a temporary directory. The Kotlin plugin interface is translated to a Java declaration for javac. No client login is required.

From RuneScape run the following in PowerShell, substituting local paths.

```powershell
python Regression/compare.py C:/src/rt4 C:/src/2009scape/Server/data/cache --jdk C:/jdk21
```

For the engine tests, launch a separate editor project with the latest installed mount, a fresh model cache, and no other tests running. These checks disable interpolation and debug IDs in that editor. Pass the project directory, not the project file.

```powershell
python Regression/compare.py C:/src/rt4 C:/src/2009scape/Server/data/cache --jdk C:/jdk21 --project C:/test/InstCheck --cli C:/sbox/bin/managed/sbox-cli.exe --quiet --capture C:/temp/rs-views
```

Omit `--capture` to skip image generation. Use `--views 21 22 35 40 45` to capture only selected locations. Run `python Regression/rules.py <cache>` to test generation, validation and removal of obsolete overrides. Quiet mode prints only failures. Use a directory outside Git. The scripts run code in the selected editor and should be reviewed before running against an unfamiliar checkout.

* Sound 704 compares signed samples before gain with a 1% error ceiling. Track 36, 76 and 496 compare 50 ms RMS windows over the first 30 seconds. A cosine below 0.95 fails. Feeding both mixers Java-decoded samples isolates the MIDI code. This ignores intentional master gain and does not validate the engine Vorbis decoder, stereo or timbre.
* CameraProbe drives RT4 Camera and ScriptRunner.projectToScreen. Each views.json row holds X, Y, camera Z minus 60, pitch and yaw in degrees. When rs.getpos includes a camera position, use that position and subtract 60 from its Z component. It quantizes both cameras to cache units and 2048 angle steps, then checks nine points at each of three adjacent yaw steps. The horizontal field of view is 73.74 degrees at 768 by 576 with a 512 pixel focal length. Three pixels of tolerance cover client integer projection. These checks measure projection, not client image output.
* Capture.csx saves the s&box view at those angles with the HUD hidden. Check adjoining frames for flicker. Full RT4 framebuffer capture, matching lighting, antialiasing and texture filtering, automatic matching of intentional differences and cross-engine pixel comparisons are pending.
* Door.csx presses a Lumbridge door twice, checks movement and rotation against the server single-door rule and verifies ID labels. This uses server config and does not launch the server. Combat.csx loads five weapons and checks attack clips and maximum damage. It does not simulate a battle.

With FFmpeg on PATH, scan the s&box triplets for flicker using the following command.

```powershell
python Regression/flicker.py C:/temp/rs-views --ignore Regression/animated.json --quiet
```

The scanner compensates for yaw, then looks for groups of pixels that differ by at least 28 luma units from both neighbors. A 32 by 32 block with at least 32 mismatches among its 256 sampled pixels fails. This is a heuristic. It can miss narrow seams and can flag motion. The optional ignore file masks the animated spray of the Wizards' Tower fountain in view 6. Run without the mask when checking the fountain itself.

## Observations from the initial run

* Sound 704 matched 30,870 signed samples. RMS cosine scores were 0.99963, 0.99981 and 0.99970 for tracks 36, 76 and 496 respectively. The largest projection error was 1.27 pixels across 243 points.
* The gap at 3034,3149 closed after sharing seabed border heights. Sand at 3037,3156 remained opaque. View 8 at 3222,3279 still shows sharp triangles where materials meet, even when the flicker check passes. View 2 at 3208,3324 improved but needs a client frame comparison.
* The flicker check passed at the lava pool with the tested eye height. Lumbridge tower walls, the Varrock fountain edge, underwater fog, spell effects and play outside the editor still need direct checks. These scores do not establish visual or gameplay parity.

## Live interpolated weapon check

Use a disposable empty editor scene. From RuneScape in PowerShell with the test project open, run

```powershell
$cli = 'C:/sbox/bin/managed/sbox-cli.exe'
$project = 'C:/test/InstCheck'
$code = Get-Content Regression/Preview.csx -Raw
& $cli --connect $project --call run_csharp (@{code=$code} | ConvertTo-Json -Compress)
& $cli --connect $project --call set_editor_camera '{"position":"0,0,100","angles":"0,0,0"}'
```

The preview enables interpolation and uses the mounted Bronze sword prefab, the human view rig and sequence 381. It switches the overlay renderers to regular scene rendering so the editor camera can see them. Delete the temporary RS preview 381 root to stop playback. Combat.csx separately checks an isolated elbow bend and samples interpolated poses on a translated, rotated rig. The comparison tests otherwise run with interpolation off.

## Streaming measurements

A five-second editor profiler capture during a synthetic Lumbridge load ended with nine regions and 275 colliders. The final warm run measured 0.565 ms median, 17.399 ms p95 and 220.274 ms maximum in the RS streaming scope. The initial run measured 0.033, 52.446 and 252.149 ms respectively, with 266 colliders. Cache warmth, worker completion and frame counts differed. These are streaming scope durations, not GPU times or whole frames. They do not establish a speedup for each change. Cold shader and asset loads can still stall.

The source mesh cache is bounded by vertex and entry counts. It is scoped to the active stream. Disk caching covers decoded map groups. Geometry is still prepared in memory. The static GPU upload layout uses 52 bytes per vertex and the skinned layout 60, compared with 68 before batching. Engine packing and live resource overhead are additional. The mesh API on this build accepts 32-bit indices. Reordering transparent triangles or collision faces can break blending and debug picking.

For each reported position, take the three yaw samples from views.json and compare the same static scene across angles. Moving NPCs can dominate the dungeon result. Temporarily hide them in the disposable capture scene when measuring static surfaces, then verify gameplay with them visible.

Views 54–66 cover the dungeon torch, roof wall, two ground transitions, overlapping castle walls and eight terrain views in report order. Views 54 and 55 were converted from 46.75 to 44.2 units per tile. The other eleven were recorded at 44.2. Inspect each transition visually as well as running the flicker check. A hard edge can remain stationary.

### Seam audit

Run `Regression/Seams.csx` through the s&box editor's run_csharp command with the mount loaded. The probe reads generated mesh buffers for configured repairs. For seven pairs of opposing directions it tests the nearest visible winding at each covered pixel on a 48 by 48 grid. Interior openings occluded by solid geometry are excluded from the visibility counts. Boundary counts include exposed ends that may be covered by neighboring placements. A positive leak count requires review. Zero sampled leaks does not prove a watertight model.

Views 46 through 53 cover the fountain, church, bridge underside, overhead roof, riverbank, footprints, windows and leaves. The similar Lumbridge wall cameras were merged. All coordinates from the original position reports are player origins. The comparison adds the standing eye height once.
