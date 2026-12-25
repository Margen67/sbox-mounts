"""Validate revision 530 overrides and generate the mount's C# lookup tables."""
import bz2
import gzip
import json
import math
import re
import struct
import sys
from pathlib import Path

root = Path(__file__).parent


def check(condition, message):
    if not condition:
        raise SystemExit(f"overrides.json: {location}: {message}")


def unique(pairs):
    result = {}
    for k, v in pairs:
        check(k not in result, f"duplicate key {k}")
        result[k] = v
    return result


def model_textures(cache, model):
    # Read just the face texture stream from JS5 index 7.
    def number(b):
        return int.from_bytes(b, "big")

    with (cache / "main_file_cache.idx7").open("rb") as index:
        index.seek(model * 6)
        length, sector = number(index.read(3)), number(index.read(3))
    raw = bytearray()
    with (cache / "main_file_cache.dat2").open("rb") as data:
        while len(raw) < length:
            data.seek(sector * 520)
            h = data.read(8)
            check(len(h) == 8 and number(h[:2]) == model and h[7] == 7 and
                  number(h[2:4]) == len(raw)//512, "invalid model sector")
            sector = number(h[4:7])
            raw.extend(data.read(min(512, length-len(raw))))
    check(len(raw) >= 5, "missing model")
    payload = raw[9:9+number(raw[1:5])]
    if raw[0] == 1:
        b = bz2.decompress(b"BZh1"+payload)
    elif raw[0] == 2:
        b = gzip.decompress(payload)
    else:
        b = raw[5:5+number(raw[1:5])]
    modern = b.endswith(b"\xff\xff")
    footer = b[-23:] if modern else b[-18:]
    v, f, t, flags, priority, alpha, skin = struct.unpack_from(">HH5B", footer)
    pos = (t if modern else 0) + v + f*(1+(priority == 255)+(skin != 0))
    modes = b[pos:pos+f] if flags & 1 else bytes(f)
    pos += f*((flags & 1)+(alpha != 0)) + v*(footer[10 if modern else 9] == 1)
    pos += number(footer[17:19] if modern else footer[16:18])
    if modern and not footer[9]:
        return set()
    ids = struct.unpack_from(f">{f}H", b, pos)
    if modern:
        return {i-1 for i in ids if i}
    return {i for i, mode in zip(ids, modes) if mode & 2}


location = "root"
data = json.loads((root/"overrides.json").read_text(encoding="utf-8-sig"), object_pairs_hook=unique)
cache = Path(sys.argv[1])
slots = dict.fromkeys(["default", "wood", "metal", "grass", "dirt", "glass", "fabric", "ceramic"])
methods = {}
common = {"surface", "solid", "comment", "damage"}
patch_fields = {"width", "baseHeight", "undersideWidth", "minHeight", "maxHeight",
                "minHeightPercent", "maxHeightPercent", "minAbsNormalZ", "maxAbsNormalZ",
                "minArea", "maxArea", "maxWidth"}


def fields(obj, allowed):
    check(isinstance(obj, dict), "expected object")
    check(not (obj.keys()-allowed), f"unknown fields {sorted(obj.keys()-allowed)}")
    check(isinstance(obj.get("comment", ""), str), "comment must be a string")


def number(x):
    check(type(x) in (int, float) and math.isfinite(x) and x >= 0, f"invalid number {x}")
    return f"{x}f"


def identifier(k):
    check(re.fullmatch("0|[1-9][0-9]*", k) and int(k) < 65536, f"invalid ID {k}")
    return int(k)


def emit(method, key, value):
    methods.setdefault(method, {}).setdefault(value, []).append(key)


def rule(method, key, obj, extra=set()):
    fields(obj, common | extra)
    args = []
    if "surface" in obj:
        name = obj["surface"]
        check(isinstance(name, str) and name.strip(), "expected surface name")
        slots.setdefault(name)
        check(len(slots) <= 255, "surface slot limit exceeded")
        args.append(f"Surface: {list(slots).index(name)}")
    if "solid" in obj:
        v = obj["solid"]
        check(type(v) is bool or v == "passableToPlayers", "invalid solid")
        check(method != "Global" or v is False, "global texture cannot enable collision")
        args.append("Solid: " + ("1" if v is True else "2" if v else "0"))
    if "damage" in obj:
        d = obj["damage"]
        if d is False:
            args.append("Damage: new Hazard()")
        else:
            fields(d, {"type", "amount", "interval"})
            check(d.get("type") in {"FireDamage","ShockDamage","FallDamage","BlastDamage","PoisonDamage","CrushDamage"}, "unknown damage type")
            amount, interval = number(d.get("amount")), number(d.get("interval", 0.6))
            check(d.get("interval", 0.6) > 0, "interval must be positive")
            args.append(f'Damage: new Hazard("{d["type"]}", {amount}, {interval})')
    if args:
        emit(method, key, "new(" + ", ".join(args) + ")")


fields(data, set(data))
errors = []
for i, row in data.items():
    location = f"ID {i}"
    identifier(i)
    fields(row, {"model","texture"})
    if "texture" in row:
        rule("Global", i, row["texture"])
    if "model" not in row:
        continue
    location = f"model {i}"
    m = row["model"]
    rule("Base", i, m, {"patchSeams","colors","textures","twoSidedTextures","twoSided"})
    t = m.get("textures", {})
    check(isinstance(t,dict), "expected textures object")
    rule("Textured", i, {k:v for k,v in t.items() if k in common})
    refs = m.get("twoSidedTextures", [])
    check(isinstance(refs,list) and all(type(v) is int for v in refs), "expected texture IDs")
    check(type(m.get("twoSided",False)) is bool, "expected boolean twoSided")
    if m.get("twoSided"):
        emit("TwoSided", f"({i}, _)", "true")
    else:
        for tex in sorted(set(refs)):
            emit("TwoSided", f"({i}, {tex})", "true")
    used = set(refs)
    for tex in sorted(t.keys()-common):
        used.add(identifier(tex))
        rule("Specific", f"({i}, {tex})", t[tex])
    if used:
        actual = model_textures(cache, int(i))
        for kind, values in [("twoSidedTextures",set(refs)),("textures",{int(k) for k in t.keys()-common})]:
            if values-actual:
                errors.append(f"overrides.json: {location}: {kind} references {sorted(values-actual)}, available {sorted(actual)}")
    colors = m.get("colors", {})
    check(isinstance(colors,dict), "expected colors object")
    seen = set()
    for color, v in colors.items():
        check(re.fullmatch("#(?:[a-fA-F0-9]{4}|[a-fA-F0-9]{8})",color), f"invalid RGBA {color}")
        rgba = color[1:].upper()
        if len(rgba)==4:
            rgba = "".join(c*2 for c in rgba)
        check(rgba not in seen, f"duplicate color {color}")
        seen.add(rgba)
        rule("ColorRule", f"({i}, 0x{rgba}u)", v)
    if colors:
        emit("HasColors",i,"true")
    p = m.get("patchSeams", False)
    if p is False:
        continue
    if p is True:
        p = {}
    fields(p, patch_fields | {"boundaries","comment"})
    check(type(p.get("boundaries",True)) is bool, "invalid boundaries")
    args = [] if p.get("boundaries",True) else ["Boundaries: false"]
    for k in sorted(patch_fields & p.keys()):
        args.append(k[0].upper()+k[1:]+": "+number(p[k]))
        if "NormalZ" in k or "Percent" in k:
            check(p[k] <= (1 if "NormalZ" in k else 100), f"out of range {k}")
        if k.startswith("min"):
            check(p[k] <= p.get("max"+k[3:],math.inf), f"reversed limits for {k}")
    emit("PatchFor",i,"new Patch("+", ".join(args)+")")
if errors:
    raise SystemExit("\n".join(errors))

lines = ["namespace RuneScape;", "", "internal static partial class SurfaceRules", "{",
         "    public static readonly string[] Names = "+json.dumps(list(slots))+";"]
patches = {}
for index, expr in enumerate(methods.get("PatchFor", {})):
    patches[expr] = f"patch{index}"
    lines.append(f"    static readonly Patch patch{index} = {expr};")
for method in ("Global","Base","Textured","Specific","ColorRule","HasColors","TwoSided","PatchFor"):
    kind = "bool" if method in ("TwoSided","HasColors") else "Patch" if method=="PatchFor" else "Rule"
    args, expr = "int id", "id"
    if method in ("Specific","TwoSided","ColorRule"):
        args += ", uint value" if method=="ColorRule" else ", int value"
        expr = "(id,value)"
    lines.extend(["",f"    public static {kind} {method}({args}) => {expr} switch","    {"])
    for value, keys in methods.get(method,{}).items():
        value = patches.get(value, value)
        for j in range(0,len(keys),8):
            lines.append("        "+" or ".join(keys[j:j+8])+" => "+value+",")
    lines.extend(["        _ => default,", "    };"])
lines.append("}")
(root/"SurfaceRules.g.cs").write_text("\n".join(lines)+"\n", encoding="utf8")
