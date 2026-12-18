# 2009Scape cache read test

This is a private s&box mount project. It registers scapetest and logs read results. It does not register playable maps, decode game objects or contact any server.

1. Extract the project into a fresh folder. Close 2009Scape to keep the cache stable.
2. Run Stage-Cache.ps1 in PowerShell. It defaults to the client cache under your user profile. Use -Cache to select another client cache.
3. Open CacheProbe.sbproj with the s&box editor. Search the editor console for scapetest. Successful reads print the group, byte count, sector count and CRC32 for each sample. Gzip samples also print their decompressed sizes.

The mount uses FileSystem.Mounted. The staging script copies dat2 and idx255, idx7 and idx5 under Assets/scapetest/cache because the mount compiler prohibits arbitrary System.IO.File access. Keep the staged project private and do not publish or commit cache files. The archive contains only the source, project file, staging script and this guide.

The probe checks the first multi-sector group up to 4 MiB in each index, using 8-byte sector headers. Index 255 is sampled as raw bytes. The probe checks gzip decompression when the container declares type 2. It does not decode BZip2, handle encrypted groups or verify every entry. A different cache may produce different results.

## Verified on s&box 26.12.17-c4f6ff3

The engine reported IsMounted and IsIndexed true. A separate reader checked the original cache directly and matched all three CRC32s and both expanded sizes.

| Index | Group | Sectors | Bytes | CRC32 | Expanded bytes |
| --- | --- | --- | --- | --- | --- |
| 255 | 0 | 40 | 20108 | d1cf225c | raw only |
| 7 | 0 | 3 | 1385 | 44bda0d0 | 3908 |
| 5 | 2 | 9 | 4268 | a38151bf | 29856 |
