"""Writes godot/assets/models/structures/flora/tall_tree.glb (storey prototype): a tree 8 m tall made of boxes.

A square trunk and three stacked crown boxes, smaller toward the top, from y 0 to y 8 (the catalog fits it to 8 m). Flat material colours, no
texture, in the style of make_stairs.py. Run: python tools/models/make_tall_tree.py
"""
import json, struct, os


def box(x, y0, y1):
    """A closed box x wide and deep, centred on the y axis, from y0 to y1: 12 triangles as flat positions."""
    h = x / 2
    c = [(-h, y0, -h), (h, y0, -h), (h, y1, -h), (-h, y1, -h), (-h, y0, h), (h, y0, h), (h, y1, h), (-h, y1, h)]
    quads = [(0, 3, 2, 1), (4, 5, 6, 7), (0, 4, 7, 3), (1, 2, 6, 5), (3, 7, 6, 2), (0, 1, 5, 4)]
    return [c[i] for a, b, cc, d in quads for i in (a, b, cc, a, cc, d)]


trunk = box(0.45, 0.0, 3.2)
crown = box(3.2, 2.6, 4.6) + box(2.4, 4.6, 6.4) + box(1.4, 6.4, 8.0)
bin_ = bytearray()
views, accessors, prims = [], [], []
for mat, tris in enumerate([trunk, crown]):
    data = b"".join(struct.pack("<3f", *p) for p in tris)
    views.append({"buffer": 0, "byteOffset": len(bin_), "byteLength": len(data), "target": 34962})
    bin_ += data
    xs, ys, zs = zip(*tris)
    accessors.append({"bufferView": len(views) - 1, "componentType": 5126, "count": len(tris), "type": "VEC3",
                      "min": [min(xs), min(ys), min(zs)], "max": [max(xs), max(ys), max(zs)]})
    prims.append({"attributes": {"POSITION": len(accessors) - 1}, "material": mat})
gltf = {
    "asset": {"version": "2.0", "generator": "Anomaly Station tools/models/make_tall_tree.py"},
    "scene": 0, "scenes": [{"nodes": [0]}],
    "nodes": [{"name": "TallTree", "mesh": 0}],
    "meshes": [{"name": "TallTree", "primitives": prims}],
    "materials": [
        {"name": "Bark", "pbrMetallicRoughness": {"baseColorFactor": [0.36, 0.25, 0.15, 1.0], "metallicFactor": 0.0, "roughnessFactor": 0.9}},
        {"name": "Leaves", "pbrMetallicRoughness": {"baseColorFactor": [0.16, 0.38, 0.18, 1.0], "metallicFactor": 0.0, "roughnessFactor": 0.85}},
    ],
    "accessors": accessors, "bufferViews": views, "buffers": [{"byteLength": len(bin_)}],
}
js = json.dumps(gltf, separators=(",", ":")).encode()
js += b" " * (-len(js) % 4)
bin_ += b"\0" * (-len(bin_) % 4)
out = os.path.join(os.path.dirname(__file__), "..", "..", "godot", "assets", "models", "structures", "flora", "tall_tree.glb")
with open(out, "wb") as f:
    f.write(struct.pack("<III", 0x46546C67, 2, 12 + 8 + len(js) + 8 + len(bin_)))
    f.write(struct.pack("<II", len(js), 0x4E4F534A) + js)
    f.write(struct.pack("<II", len(bin_), 0x004E4942) + bin_)
print("wrote", os.path.normpath(out), 12 + 16 + len(js) + len(bin_), "bytes")
