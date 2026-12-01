using System.Linq;
using Godot;
using Anomaly.Client.Render;
using Anomaly.Client.Shared;
using Anomaly.Client.Shared.Models;
using Anomaly.Client.Shared.World;
using Anomaly.Protocol;

namespace Anomaly.Client;

// DEVIATION(DV822): a stair tile rises the level spacing over its flight's slopes (StairFlight); DV823: a landing is a flat piece of it.
public partial class MapRenderer
{
    private const string LandingType = "/obj/structure/stairs/landing";
    private readonly Dictionary<(int X, int Y, int Z), (StairPiece Piece, byte Dir)> _stairPieces = new();
    private ModelEntry _stairBlock;

    private static StairPiece PieceOf(string typePath)
        => typePath == null ? StairPiece.None
            : typePath == LandingType || typePath.StartsWith(LandingType + "/", StringComparison.Ordinal) ? StairPiece.Flat
            : typePath == "/obj/structure/stairs" || typePath.StartsWith("/obj/structure/stairs/", StringComparison.Ordinal) ? StairPiece.Slope : StairPiece.None;

    // The pieces of the whole map, known before any model is built, so every flight is measured whole.
    private void NoteStairs(ReplicaEntity e, bool there = true)
    {
        if (PieceOf(e.TypePath) is var piece && piece == StairPiece.None)
            return;
        if (there)
            _stairPieces[(e.State.X, e.State.Y, e.State.Z)] = (piece, e.State.Dir);
        else
            _stairPieces.Remove((e.State.X, e.State.Y, e.State.Z));
    }

    private StairFlight.PieceAt PiecesOn(int z) => (x, y) => _stairPieces.TryGetValue((x, y, z), out var p) ? p : (StairPiece.None, (byte)0);

    // How a flight's piece is drawn: its model lifted by <lift> and its height scaled to <height> (the catalog fits it to the wall height); the slopes
    // of a flight rise the spacing over their number, a landing is a block from the floor to its height. False: not a piece of a flight.
    private bool TryFlightFit(StaticRecord record, out float lift, out float height)
    {
        lift = height = 0f;
        (int x, int y, int z) = record.Cell;
        if (!_stairPieces.TryGetValue((x, y, z), out var here))
            return false;
        (int before, int slopes) = StairFlight.Measure(x, y, PiecesOn(z));
        float rise = slopes == 0 ? 0f : TileSpace.LevelHeight / slopes;
        if (here.Piece == StairPiece.Slope)
            (lift, height) = (rise * before, rise);
        else
            height = Math.Max(rise * before, StairBlockMin);
        return true;
    }

    // a landing of no flight still shows as a plate on the floor
    private const float StairBlockMin = 0.02f;

    // The steel block under a lifted slope (DV822: flights are solid to the floor), as tall as the slope's base.
    private void AddStairBlock(StaticRecord record, Vector3 floor, float height)
    {
        _stairBlock ??= _models.Catalog.Entries.FirstOrDefault(e => e.Id == "stair_landing");
        if (_stairBlock == null || !_models.TryPieces(_stairBlock, "model", 0xFFFFFFFFu, out ModelPiece[] pieces))
            return;
        foreach (ModelPiece piece in pieces)
        {
            var instance = new PropInstance
            {
                Transform = new Transform3D(Basis.Identity.Scaled(new Vector3(1f, height / WorldScale.WallHeight, 1f)), floor),
                Color = new Color(PieceParts.ModeModel / 8f, 0f, 0f, 0f),
                Custom = new Color(piece.Picture % 2048, piece.Picture / 2048, 0, piece.Shaded ? 2 : 1),
                Mesh = piece.Mesh,
            };
            record.Instances.Add(instance);
            record.Batch.AddModel(instance);
        }
    }

    /// <summary>
    /// D325: the height above the floor of a thing at (<paramref name="x"/>, <paramref name="y"/>) on a level's tile that is a piece of a flight (tg's stairs,
    /// <see cref="ModelEntry.RestOnRamp"/>; DV822: up its flight by the slopes before it, a landing at its height); false: no flight there.
    /// </summary>
    // DEVIATION(DV370): the stairs' flight lifts what stands on it
    public bool TryRampOn(float x, float y, int z, out float height)
    {
        height = 0f;
        int tx = (int)MathF.Round(x), ty = (int)MathF.Round(y);
        if (!_byCell.TryGetValue((tx, ty, z), out List<StaticRecord> here))
            return false;
        foreach (StaticRecord record in here)
        {
            if (record.Model is { RestOnRamp: true } && record.Instances.Count > 0)
                return StairFlight.TryHeight(x, y, tx, ty, TileSpace.LevelHeight, PiecesOn(z), out height);
        }
        return false;
    }
}
