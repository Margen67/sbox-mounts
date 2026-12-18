# Lumbridge Goblin

The rs530 mount reads a local revision 530 cache on demand. It never writes to the cache. The DLL contains only code.

1. Build RuneScape.sbproj with s&box ProjectBuild. Copy package.local.runescape.dll to the sbox installation's `mounts\RuneScape` folder.
2. From this directory run the following PowerShell command, adjusting the installation path as needed. The default cache is `%USERPROFILE%\2009scape\cache\runescape`. Use `-Cache` to specify another local directory.

```powershell
.\Connect-Cache.ps1 -Sbox 'C:\Program Files (x86)\Steam\steamapps\common\sbox'
```

The junction belongs under the installed mount, outside the source checkout. The mount uses the read-only Steam filesystem returned by `InitializeContext.GetFileSystem(590830)`. Windows tools can still write through the junction. Never delete its contents. Remove only the junction itself before cleaning or replacing the mount directory. Update the DLL in place.

3. Restart s&box, enable 2009Scape and use the Sandbox console on a clear, flat spot.


```
spawn mountprefab:mount://rs530/entities/npcs/lumbridge_goblin.prefab
```

The level 2 goblin is NPC 1769, found near tile (3264, 3249). Base animation set 86 supplies idle and walk. The server configuration supplies 5 HP, a five-tick attack interval, max hit 1, the combat sequences and sound IDs. The C# readers support the cache formats needed by this NPC. The model loader reads NPC and animation definitions, mesh groups and skeletal frames. Each sound loader synthesizes its effect directly into PCM. Combat IDs and behavior are based on the server configuration and remain in code.

| Action | Sequence | Effect |
| --- | --- | --- |
| Idle | 6181 | |
| Walk | 6180 | |
| Attack | 6185 | 469 |
| Hurt | 6183 | 472 |
| Death | 6182 | 471 |

The goblin engages the nearest visible PlayerController inside 480 units. It moves directly toward the target and checks range and sight again at impact. Each 10 points of incoming Sandbox damage cost one HP, rounded up. The hit reaction can be interrupted. The death sequence excludes the final 300-tick shrink frame. After the visible 90 ticks the last pose transfers to a 13-body ragdoll.

The rig approximates cache skin groups with rigid bones. Rendering uses face colors without the procedural texture layers. Combat uses s&box movement and damage, with no server connection, pathfinding, loot or combat rolls.

The 1.3× size applies to mesh positions, bone pivots, hitboxes and physics shapes. The standard shader lights the face palette. Variable-duration keys use Transform.Lerp at 50 Hz and the engine interpolates between those samples. BaseNpc and a physics-mode NavigationLayer provide ground detection, carry state, landing and wall damage, damage events and the final ragdoll. Pursuit still uses direct steering. Hitboxes and physics bodies use the engine flesh surface for effects.

For a smoke test, spawn on flat ground, verify melee and bullet hits, then lift with the physgun and drop or throw against a wall. Check that a lethal hit plays the visible death clip for 1.8 seconds before the body goes limp at full size.
