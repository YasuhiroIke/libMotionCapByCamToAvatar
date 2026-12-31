# MakeHuman hm08 and default rig

Only height-normalized distances derived from these assets are included in
`Runtime/StandardBodyProfile.cs`. No MakeHuman program code, meshes or rig files
are bundled. The original assets are dedicated under [CC0 1.0 Universal](LICENSE.ASSETS.md).
This notice concerns these measurements only.

Original asset notices from base.obj

    Copyright (C) 2020 Data Collection AB, https://www.datacollection.se
    Copyright (C) 2020 Joel Palmius
    Copyright (C) 2020 Jonas Hauquier

Original default.mhskel notice

    (c) 2020 Data Collection AB, Joel Palmius, Jonas Hauquier
    CC0

Upstream revision `a8bc2d54ff0ac92e78ff71431b1023eda42bf482`

- [Project licensing, sections B and C](https://github.com/makehumancommunity/makehuman/blob/a8bc2d54ff0ac92e78ff71431b1023eda42bf482/LICENSE.md)
- [Asset terms](https://github.com/makehumancommunity/makehuman/blob/a8bc2d54ff0ac92e78ff71431b1023eda42bf482/LICENSE.ASSETS.md) · SHA-256 `f6089cba01cb570a24712b41ab8a586ccd3cc5ef53dc266ca50b95c288956d2c`
- [hm08 base.obj](https://github.com/makehumancommunity/makehuman/blob/a8bc2d54ff0ac92e78ff71431b1023eda42bf482/makehuman/data/3dobjs/base.obj) · SHA-256 `8e761e6624b8f54536409135d1636da63b32486a90d4897f84e121d144f6fb4c`
- [default.mhskel](https://github.com/makehumancommunity/makehuman/blob/a8bc2d54ff0ac92e78ff71431b1023eda42bf482/makehuman/data/rigs/default.mhskel) · SHA-256 `99f179bce0aa850b45d4191a1d0d234c5851f881c057439470ded3bddf729a24`

Height is the Y range of vertices referenced by the OBJ body group (16.6589).
Joint centers are arithmetic means of the zero-based vertex lists referenced
by the heads of upperarm01, lowerarm01, wrist, upperleg01, lowerleg01 and foot
on each side. Three-dimensional distances are divided by height. Torso length
is the distance between the shoulder midpoint and the hip midpoint.
These are proportions of a single mesh, not population statistics.
