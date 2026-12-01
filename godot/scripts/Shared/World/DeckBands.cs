namespace Anomaly.Client.Shared.World;

// Engine-free: compiled into the client and, linked, into tests/Anomaly.Server.Tests (Client/).

/// <summary>How a deck band looks, by the covered cell it belongs to.</summary>
public enum DeckLook : byte
{
    /// <summary>Over a wall: a strip in the wall's colour with a seam at the floor above, so the wall reads as one face from floor to floor.</summary>
    Wall = 0,

    /// <summary>Over a floor (a window on it with no window above it too): plain plating.</summary>
    Plating = 1,

    /// <summary>DEVIATION(DV826): over a window joined to the window above it across a floor, the floor's layers (ceiling plate, deck, floor plate) set a little inside the glass.</summary>
    Glass = 2,
}

/// <summary>One band: the deck's height (the room height to the level spacing) on the <paramref name="Face"/> edge of a covered cell (X, Y, Z), facing its uncovered neighbour.</summary>
public readonly record struct DeckBand(int X, int Y, int Z, byte Face, DeckLook Look, int TypeIndex);

/// <summary>
/// DEVIATION(DV821): under a storey option the deck between a room's ceiling and the floor above is drawn as a vertical band wherever it is exposed. A cell
/// on a level with a linked level above is covered when the turf straight over it is neither open space nor space, nor a glass floor, which is seen
/// through; every other cell, and anything off the map, is uncovered. Each edge between a covered cell and an uncovered neighbour gets a band facing the uncovered side, walls as well as floors, so the band
/// runs unbroken round a well and along the hull's outer face. The top level has none; nothing is drawn inside the deck.
/// </summary>
public static class DeckBands
{
    /// <summary>How far inside its tile a glass band stands (metres): behind the window's face, inside the pane.</summary>
    public const float GlassInset = 0.03f;

    /// <summary>The thinnest a band's lines are drawn (metres).</summary>
    public const float LineMetres = 0.015f;

    private static readonly (byte Face, int Dx, int Dy)[] Edges =
    {
        (ByondDirConst.North, 0, 1), (ByondDirConst.South, 0, -1), (ByondDirConst.East, 1, 0), (ByondDirConst.West, -1, 0),
    };

    /// <summary>Whether a turf of the level above covers the deck under it (<paramref name="kind"/> and <paramref name="type"/> are that turf's).</summary>
    public static bool Covers(TurfKind kind, string type) => TurfStyle.ShowsUnderside(kind) && !TurfStyle.GlassFloor(type);

    /// <summary>A storey option leaves a deck: the level spacing is above the room height.</summary>
    public static bool HasDeck(float roomHeight, float levelSpacing) => levelSpacing > roomHeight;

    /// <summary>The deck is drawn as two bands with a line at half its height (C and B's two voids) when it is more than this tall.</summary>
    public static bool TwoBands(float roomHeight, float levelSpacing) => levelSpacing - roomHeight > 1f;

    /// <summary>The look of a covered cell's band: a wall's; glass over a window joined to the one above across a floor; else plating.</summary>
    public static DeckLook LookOf(bool wall, bool windowJoinedAcrossFloor) => wall ? DeckLook.Wall : windowJoinedAcrossFloor ? DeckLook.Glass : DeckLook.Plating;

    /// <summary>Adds the bands of the cell (x, y, z) to <paramref name="into"/>: one per edge toward an uncovered neighbour, none when the cell is uncovered.</summary>
    public static void Add(List<DeckBand> into, int x, int y, int z, int typeIndex, Func<int, int, int, bool> covered, DeckLook look)
    {
        if (!covered(x, y, z))
            return;
        foreach ((byte face, int dx, int dy) in Edges)
        {
            if (!covered(x + dx, y + dy, z))
                into.Add(new DeckBand(x, y, z, face, look, typeIndex));
        }
    }
}
