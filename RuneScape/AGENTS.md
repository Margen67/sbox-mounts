# RuneScape assistant notes

Follow the [repository instructions](../AGENTS.md). Keep cache data, generated reports, screenshots and compiled assets out of commits. Run commands from RuneScape unless stated otherwise.

## Validation

Use the [regression guide](Regression/README.md) for camera alignment, audio, interactions and seam checks. For rule edits, validate against the cache and compare the generated tables when regrouping IDs. Check both Edit and Play modes after changing streaming.

For a smoke test, check the Grand Exchange clerks 6528–6531, kill NPCs 1, 180 and 1918 on a level surface, inspect the hands and knees, and spawn object NPC 233 to check the fishing animation. Check that door 36846 closes on its original tile and portal 2465 returns to tile 2983,3292. Use `rs.getpos` when reporting a bad tile or interaction.

### Shoreline regression checks

Run `Regression/compare.py` with the editor and capture arguments plus `--views 22 34 35 45`. Each view produces three images separated by one client yaw step. Check for checkerboard gaps, a visible whirlpool, white cracks along the bank and rectangular sand edges respectively. The runner restores the previous interpolation and ID filters after each editor probe. The projection comparison checks camera alignment. Inspect the images separately for material and geometry changes.

## Streaming measurements

To reproduce the streaming benchmark, load Lumbridge in a fresh isolated editor scene, place a camera at (0,0,170), and measure 330 calls to Scene.GameTick at 1/60 second. Wait 16 ms between calls outside the timer. At tick 190 move the camera 3200 units along Vector3.Left. Compare the maximum time before and after the move, total tick time, number of ticks above 33 ms and number of loaded regions. This measures scene ticks, not GPU frames. Cache warmth, hardware and other editor activity affect the result.

Historical reference only, from an earlier local run with no recorded hardware or build ID.

A five-second Lumbridge capture in RuneScape Preview with warm disk data had a 1.56 ms median and 25.59 ms p95 for streaming, with one 188 ms spike. This includes scene integration and spawning. It does not measure the whole frame or guarantee a frame rate.
