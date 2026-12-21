"""Compile the native s&box surface names and model overrides."""
import json
from pathlib import Path

root = Path(__file__).parent
models = json.loads((root / "models.json").read_text())
textures = json.loads((root / "textures.json").read_text())
surfaces = ["default", "wood", "metal", "grass", "dirt", "glass", "fabric", "ceramic"]
lines = ["namespace RuneScape;", "", "internal static class SurfaceRules", "{"]


def emit(name, default, rows, per_texture=False):
    kind = {bool: "bool", int: "byte", float: "float", type(None): "string"}[type(default)]
    args = "int id,int texture" if per_texture else "int id"
    lines.extend([f"    public static {kind} {name}({args}) => id switch", "    {"])
    groups = {}
    for key, value in rows:
        if value == default:
            continue
        if isinstance(value, list):
            expr = "texture is " + " or ".join(map(str, value))
        else:
            expr = json.dumps(value) + ("f" if kind == "float" else "")
        groups.setdefault(expr, []).append(key)
    for expr, ids in groups.items():
        for i in range(0, len(ids), 10):
            lines.append("        " + " or ".join(ids[i:i+10]) + " => " + expr + ",")
    lines.extend(["        _ => " + json.dumps(default) + ("f" if kind == "float" else "") + ",", "    };", ""])


emit("Floor", 0, ((key, surfaces.index(name)) for key, name in textures.items()))
emit("Model", 0, ((k, surfaces.index(v["surfaces"][0])) for k, v in models.items() if "surfaces" in v))
emit("Secondary", 0, ((k, surfaces.index(v["surfaces"][1])) for k, v in models.items() if len(v.get("surfaces", [])) > 1))
for name, field, default in [
    ("Seam", "visualSeamWidth", 0.0), ("Caps", "visualCaps", None),
    ("BaseHeight", "visualBaseSeamHeight", 0.0), ("Underside", "visualUndersideWidth", 0.0),
    ("Lift", "groundLift", 0.0), ("Contour", "groundContour", False), ("Skip", "skip", False),
    ("Tint", "tintTextures", False), ("Smooth", "smoothTextures", False),
    ("Untextured", "flatColorTextures", False), ("Opaque", "opaqueTextures", False),
    ("Separate", "separateTextures", False), ("Opacity", "opacityScale", 1.0)
]:
    emit(name, default, ((k, v[field]) for k, v in models.items() if field in v), field.endswith("Textures"))
emit("TwoSided", False, ((k, v.get("twoSided", v.get("twoSidedTextures", False))) for k, v in models.items()), True)
emit("Solid", True, ((k, v.get("solid") is not False) for k, v in models.items()))
emit("Passable", False, ((k, v.get("solid") == "passableToPlayers") for k, v in models.items()))
lines.append("}")
(root / "SurfaceRules.cs").write_text("\n".join(lines) + "\n", encoding="utf-8")
