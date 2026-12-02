using System;

namespace LocationGeneration;

[Flags]
public enum BlueprintContents
{
    None = 0,
    Pawns = 1 << 0,
    Buildings = 1 << 1,
    Items = 1 << 2,
    Filth = 1 << 3,
    Plants = 1 << 4,
    Terrain = 1 << 5,
    Roofs = 1 << 6,
    All = Pawns | Buildings | Items | Filth | Plants | Terrain | Roofs
}
