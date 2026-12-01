using Godot;
using Anomaly.Client.Shared;
using Anomaly.Client.Shared.World;
using Anomaly.Protocol;

namespace Anomaly.Client;

// DEVIATION(DV821): a storey option's deck drawn as bands on the covered cells' exposed edges (DeckBands), one MultiMesh a chunk.
public partial class MapRenderer
{
    private static readonly Color PlatingBand = new(0.47f, 0.48f, 0.50f);
    private QuadMesh _deckMesh;
    private ShaderMaterial _deckMaterial;
    private readonly Dictionary<(int Page, int Layer), Color> _deckWallColours = new();

    // Covered: a turf of the linked level straight above that is neither open space, space nor a glass floor (DeckBands.Covers).
    private bool DeckCovered(int x, int y, int z)
        => InMap(x, y, z) && z < _levels && _replica.IsLinkedBelow(z + 1) && _replica.TurfTypeIndexAt(x, y, z + 1) is var above
            && DeckBands.Covers(KindOf(above), above >= 0 && above < _replica.TurfTypes.Count ? _replica.TurfTypes[above] : null);

    // The bands of a chunk planned again from the replica, as the planner plans them.
    private void PlanDecks(ChunkPlan chunk)
    {
        chunk.Decks.Clear();
        if (!WorldScale.HasDeck)
            return;
        int z = chunk.Z;
        for (int y = chunk.MinY; y <= Math.Min(chunk.MinY + ChunkPlanner.ChunkSize - 1, _height); y++)
        {
            for (int x = chunk.MinX; x <= Math.Min(chunk.MinX + ChunkPlanner.ChunkSize - 1, _width); x++)
            {
                if (!DeckCovered(x, y, z))
                    continue;
                int type = _replica.TurfTypeIndexAt(x, y, z);
                bool glass = _plan.Index.Windows.Contains((x, y, z)) && _plan.Index.Windows.Contains((x, y, z + 1))
                    && KindOf(_replica.TurfTypeIndexAt(x, y, z + 1)) == TurfKind.Open;
                DeckBands.Add(chunk.Decks, x, y, z, type, DeckCovered, DeckBands.LookOf(KindOf(type) == TurfKind.Closed, glass));
            }
        }
    }

    // DV826: a full-tile window built or gone changes the look of the band of its cell and of the cell under it (DeckLook.Glass).
    private void DirtyDecksOfWindow(int x, int y, int z)
    {
        if (!WorldScale.HasDeck || !InMap(x, y, z))
            return;
        _turfDirty.Add((ChunkPlanner.ChunkIndex(x), ChunkPlanner.ChunkIndex(y), z));
        if (z > 1)
            _turfDirty.Add((ChunkPlanner.ChunkIndex(x), ChunkPlanner.ChunkIndex(y), z - 1));
    }

    private void AddDecks(Node3D turfs, ChunkPlan chunk, Aabb bounds)
    {
        var node = turfs.GetNodeOrNull<MultiMeshInstance3D>("Decks/Bands");
        if (chunk.Decks.Count == 0)
        {
            if (node != null)
                node.Multimesh.InstanceCount = 0;
            return;
        }
        float room = WorldScale.WallHeight, deck = WorldScale.LevelSpacing - room;
        if (node == null)
        {
            _deckMesh ??= new QuadMesh { Size = new Vector2(TileSpace.TileSize, deck) };
            _deckMaterial ??= NewDeckMaterial(deck);
            var holder = new Node3D { Name = "Decks" };
            turfs.AddChild(holder);
            node = new MultiMeshInstance3D
            {
                Name = "Bands",
                Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, UseCustomData = true, Mesh = _deckMesh },
                MaterialOverride = _deckMaterial,
                CustomAabb = bounds,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.DoubleSided,
            };
            holder.AddChild(node);
        }
        MultiMesh multi = node.Multimesh;
        multi.InstanceCount = chunk.Decks.Count;
        for (int i = 0; i < chunk.Decks.Count; i++)
        {
            DeckBand band = chunk.Decks[i];
            (int dx, int dy) = band.Face switch { ByondDirConst.North => (0, 1), ByondDirConst.South => (0, -1), ByondDirConst.East => (1, 0), _ => (-1, 0) };
            float reach = TileSpace.TileSize / 2f - (band.Look == DeckLook.Glass ? DeckBands.GlassInset : 0f);
            Vector3 at = TileCenter(band.X, band.Y, band.Z) + new Vector3(dx, 0f, -dy) * reach + Vector3.Up * (room + deck / 2f);
            // the quad faces +Z; turned to face the uncovered side
            multi.SetInstanceTransform(i, new Transform3D(new Basis(Vector3.Up, TileSpace.DirYaw(band.Face) + Mathf.Pi), at));
            multi.SetInstanceColor(i, band.Look == DeckLook.Wall ? WallBandColour(band) : PlatingBand);
            multi.SetInstanceCustomData(i, new Color((float)band.Look, 0f, 0f, 0f));
        }
    }

    private static ShaderMaterial NewDeckMaterial(float deck)
    {
        var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/deck_band.gdshader") };
        material.SetShaderParameter("deck_metres", deck);
        material.SetShaderParameter("two_bands", DeckBands.TwoBands(WorldScale.WallHeight, WorldScale.LevelSpacing));
        material.SetShaderParameter("line_metres", DeckBands.LineMetres);
        return material;
    }

    // The wall's own colour: the mean of its picture (a flat strip, DeckLook.Wall).
    private Color WallBandColour(DeckBand band)
    {
        var tile = new TileCell(band.X, band.Y, band.Z, TileShape.Wall, _pictures ? _replica.TurfAppearance(band.X, band.Y, band.Z) : TableRef.None, band.TypeIndex);
        (int page, int layer) = _tileKit.LayerOf(tile, _replica.TurfTypes);
        if (!_deckWallColours.TryGetValue((page, layer), out Color colour))
            _deckWallColours[(page, layer)] = colour = _tileKit.MeanColour(page, layer);
        return colour;
    }
}
