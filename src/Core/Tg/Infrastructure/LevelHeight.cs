using Anomaly.Core.Kernel;

namespace Anomaly.Core.Tg;

/// <summary>
/// The owner (2026-11-20, revising D119): the height of a level (its walls, its ceiling, the floor of the level over it) is one for the world, the
/// server's setting (<c>ServerConfig.WallHeight</c>), sent to the clients (protocol version 91, <c>MapGrid.WallHeightMillimetres</c>), so the server
/// knows where every ceiling is. Heights stay in tile pixels (32 to the 2 m tile): a level is <see cref="Pixels"/> of them tall.
/// DEVIATION(DV820): a storey option may set the distance from one level's floor to the next (<see cref="SpacingMetres"/>, protocol 102) above the
/// room's height, leaving a deck between a room's ceiling and the floor above; with none the two are equal.
/// </summary>
public sealed class LevelHeight
{
    public const float DefaultMetres = 2f, MinMetres = 2f, MaxMetres = 4f;

    /// <summary>Tile pixels to a metre (32 to the 2 m tile).</summary>
    public const float PixelsPerMetre = 16f;

    /// <summary>The room's height: floor to ceiling.</summary>
    public float Metres { get; private set; } = DefaultMetres;

    /// <summary>The level spacing: one level's floor to the next, never below <see cref="Metres"/>.</summary>
    public float SpacingMetres { get; private set; } = DefaultMetres;

    public static LevelHeight Of(World world) => world.GetExtension(static _ => new LevelHeight());

    /// <summary>A height <see cref="Set"/> takes: <see cref="MinMetres"/> to <see cref="MaxMetres"/>.</summary>
    public static bool IsValid(float metres) => metres >= MinMetres && metres <= MaxMetres;

    /// <summary>A room height and a level spacing <see cref="Set"/> takes together: both valid, the spacing not below the room.</summary>
    public static bool IsValid(float metres, float spacing) => IsValid(metres) && IsValid(spacing) && spacing >= metres;

    /// <summary>Sets the room height; the level spacing is the same unless <paramref name="spacing"/> gives it.</summary>
    public void Set(float metres, float? spacing = null)
    {
        float s = spacing ?? metres;
        if (!IsValid(metres, s))
            throw new ArgumentOutOfRangeException(nameof(metres), (metres, s), $"a level is {MinMetres} to {MaxMetres} m high, its spacing no lower");
        (Metres, SpacingMetres) = (metres, s);
    }

    /// <summary>The room height of a level of <paramref name="world"/> in tile pixels (the default's with no world).</summary>
    public static float Pixels(World world) => (world == null ? DefaultMetres : Of(world).Metres) * PixelsPerMetre;

    /// <summary>The level spacing of <paramref name="world"/> in tile pixels (the default's with no world).</summary>
    public static float SpacingPixels(World world) => (world == null ? DefaultMetres : Of(world).SpacingMetres) * PixelsPerMetre;
}
