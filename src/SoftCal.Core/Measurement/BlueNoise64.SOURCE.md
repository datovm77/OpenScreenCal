# Blue noise threshold data

The 64 × 64 rank table in BlueNoise64.bin comes from Christoph Peters’ [free blue noise textures](https://momentsingraphics.de/BlueNoise.html), distributed by the [Calinou mirror](https://github.com/Calinou/free-blue-noise-textures/blob/master/64_64/HDR_L_0.png) under [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/). See BlueNoise64.LICENSE.txt.

Source PNG SHA-256 is bc2ea7e144a4dbe6dfbbe20c18e7ea741f2cc98b6700020aec94b20414b266a0. FFmpeg decoded 16-bit unsigned luminance. Ranking the 4,096 distinct entries gives indices 0 to 4,095 stored as unsigned little-endian words. The reverse pass translates the tile by (31,17).
