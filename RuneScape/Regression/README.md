# Revision 530 regression checks

Use Python 3.10+, .NET 11 and JDK 21. Provide a local checkout of the RT4 client (tested with 61b952d) and a complete 2009Scape server cache next to the server configs directory. The tests build the original Java audio and projection classes in a temporary directory. The Kotlin plugin interface is translated to a Java declaration for javac. No client login is required.

From RuneScape run the following in PowerShell, substituting local paths.

```powershell
python Regression/compare.py C:/src/rt4 C:/src/2009scape/Server/data/cache --jdk C:/jdk21
```

For the engine tests, launch a separate editor project with the latest installed mount, a fresh model cache, default rs.scale 1.1, and no other tests running. These checks disable interpolation and debug IDs in that editor. Pass the project directory, not the project file.

```powershell
python Regression/compare.py C:/src/rt4 C:/src/2009scape/Server/data/cache --jdk C:/jdk21 --project C:/test/InstCheck --cli C:/sbox/bin/managed/sbox-cli.exe --quiet --capture C:/temp/rs-views
```

Omit `--capture` to skip the 27 PNGs. Quiet mode prints only failures. Use a directory outside Git. The scripts run code in the selected editor and should be reviewed before running against an unfamiliar checkout.

* Sound 704 compares signed samples before gain with a 1% error ceiling. Track 36, 76 and 496 compare 50 ms RMS windows over the first 30 seconds. A cosine below 0.95 fails. Feeding both mixers Java-decoded samples isolates the MIDI code. This ignores intentional master gain and does not validate the engine Vorbis decoder, stereo or timbre.
* CameraProbe drives RT4 Camera and ScriptRunner.projectToScreen. Each views.json row holds the reported player XYZ and pitch/yaw. The test assumes an eye 60 s&box units above the report. It quantizes both cameras to cache units and 2048 angle steps, then checks nine points at each of three adjacent yaw steps. The horizontal field of view is 73.74 degrees at 768 by 576 with a 512 pixel focal length. Three pixels of tolerance cover client integer projection. These checks measure projection, not client image output.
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
