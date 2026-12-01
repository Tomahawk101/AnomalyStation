namespace Anomaly.Client.Shared;

// Engine-free: no Godot API here (it is compiled into tests/Anomaly.Server.Tests too).

/// <summary>
/// DEVIATION(DV832): a click on a floor puddle also names what the pick finds behind it (protocol version 102), so a tool the puddle has
/// no use for acts on the cable, pipe or floor under it; the server decides which (PuddleClicks.Takes).
/// </summary>
public static class ClickBehind
{
    private const string Puddle = "/obj/effect/decal/cleanable/mixed_spill";

    /// <summary>True for the URC floor puddle's type path alone.</summary>
    public static bool IsPuddle(string typePath) => typePath == Puddle;
}
