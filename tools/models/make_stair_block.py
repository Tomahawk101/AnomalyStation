"""Writes godot/assets/models/structures/stairs/stair_block.glb (DV822, DV823): a plain steel block, 2 x 2 m and 2 m high, from y 0.

The storey prototype's flights are solid to the floor: under a slope lifted to its base, and for a flat (a landing), the renderer scales this block
from the floor to the piece's base. Flat material colours, no texture, in the style of make_stairs.py. Run: python tools/models/make_stair_block.py
"""
import json, struct, os

H = 1.0
quads = [(0, 3, 2, 1), (4, 5, 6, 7), (0, 4, 7, 3), (1, 2, 6, 5), (3, 7, 6, 2), (0, 1, 5, 4)]  # -z, +z, -x, +x, +y, -y (outward, CCW)
c = [(-H, 0.0, -H), (H, 0.0, -H), (H, 2.0, -H), (-H, 2.0, -H), (-H, 0.0, H), (H, 0.0, H), (H, 2.0, H), (-H, 2.0, H)]
tris = [c[i] for a, b, cc, d in quads for i in (a, b, cc, a, cc, d)]

data = b"".join(struct.pack("<3f", *p) for p in tris)
xs, ys, zs = zip(*tris)
gltf = {
    "asset": {"version": "2.0", "generator": "Anomaly Station tools/models/make_stair_block.py"},
    "scene": 0, "scenes": [{"nodes": [0]}],
    "nodes": [{"name": "StairBlock", "mesh": 0}],
    "meshes": [{"name": "StairBlock", "primitives": [{"attributes": {"POSITION": 0}, "material": 0}]}],
    "materials": [{"name": "Steel", "pbrMetallicRoughness": {"baseColorFactor": [0.42, 0.44, 0.47, 1.0], "metallicFactor": 0.6, "roughnessFactor": 0.55}}],
    "accessors": [{"bufferView": 0, "componentType": 5126, "count": len(tris), "type": "VEC3",
                   "min": [min(xs), min(ys), min(zs)], "max": [max(xs), max(ys), max(zs)]}],
    "bufferViews": [{"buffer": 0, "byteOffset": 0, "byteLength": len(data), "target": 34962}],
    "buffers": [{"byteLength": len(data)}],
}
js = json.dumps(gltf, separators=(",", ":")).encode()
js += b" " * (-len(js) % 4)
bin_ = data + b"\0" * (-len(data) % 4)
out = os.path.join(os.path.dirname(__file__), "..", "..", "godot", "assets", "models", "structures", "stairs", "stair_block.glb")
with open(out, "wb") as f:
    f.write(struct.pack("<III", 0x46546C67, 2, 12 + 8 + len(js) + 8 + len(bin_)))
    f.write(struct.pack("<II", len(js), 0x4E4F534A) + js)
    f.write(struct.pack("<II", len(bin_), 0x004E4942) + bin_)
print("wrote", os.path.normpath(out), 12 + 16 + len(js) + len(bin_), "bytes")
