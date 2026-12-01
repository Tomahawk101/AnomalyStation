namespace Anomaly.Client.Shared;

// Engine-free: no Godot API here (it is compiled into tests/Anomaly.Server.Tests too).

/// <summary>
/// DEVIATION(DV832): a click on a floor puddle also names what the pick finds behind it (protocol version 102), so a tool the puddle has
/// no use for acts on the cable, pipe or floor under it; the server decides which (PuddleClicks.Takes).
/// </summary>
public static class ClickBehind
{
    private const string Puddle = "/obj/effect/decal/cleanable/mixed_spill", Pile = "/obj/effect/decal/cleanable/powder_pile";

    /// <summary>True for the URC floor puddle's and powder pile's type paths (DV839): what a tool may reach past. A full pile keeps the click (server).</summary>
    public static bool PassesTools(string typePath) => typePath is Puddle or Pile;
}
