namespace Anomaly.Protocol;

// Protocol version 102, a private build's (DEVIATION(DV820), docs/ai/DEVIATIONS.md; the codec: Codec.V102.cs).
// - MapGrid ends with the level spacing after the wall height: the distance from one level's floor to the next, which a storey option sets above
//   the room's height (DEVIATION(DV820)), so the client draws the deck between a room's ceiling and the floor above.

public sealed partial class MapGrid
{
    /// <summary>Version 102: one level's floor to the next, millimetres, from <see cref="WallHeightMillimetres"/> to <see cref="MaxWallHeightMillimetres"/>.</summary>
    public int LevelSpacingMillimetres { get; set; } = MinWallHeightMillimetres;
}

/// <summary>
/// DEVIATION(DV820): the storey options, a room height and a larger level spacing each (metres), for the server's <c>storey</c> setting and the line both
/// sides log. <c>off</c> leaves the spacing at the wall height.
/// </summary>
public static class Storeys
{
    public const string Off = "off";

    public static readonly IReadOnlyDictionary<string, (float Room, float Spacing)> Options = new Dictionary<string, (float, float)>(StringComparer.OrdinalIgnoreCase)
    {
        ["A"] = (2.25f, 3f),
        ["C"] = (2.25f, 3.75f),
        ["B"] = (2.5f, 4f),
    };

    /// <summary>The option whose heights these are (millimetres), or <see cref="Off"/>.</summary>
    public static string NameOf(int roomMillimetres, int spacingMillimetres)
    {
        foreach ((string name, (float room, float spacing)) in Options)
            if ((int)MathF.Round(room * 1000f) == roomMillimetres && (int)MathF.Round(spacing * 1000f) == spacingMillimetres)
                return name;
        return Off;
    }

    /// <summary>The startup line: <c>storey A: room 2.25 m, level spacing 3 m</c>.</summary>
    public static string Line(string name, float room, float spacing)
        => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"storey {name}: room {room:0.##} m, level spacing {spacing:0.##} m");
}
