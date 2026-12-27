"""Exercise the same C# parser and generator as the build."""
from pathlib import Path
import subprocess
import sys
import tempfile

root = Path(__file__).resolve().parents[1]
cache = Path(sys.argv[1]).resolve()
rules = root / "Code/Revision530/overrides.rules"
with tempfile.TemporaryDirectory() as tmp:
    path = Path(tmp)/"test.rules"
    subprocess.run(["dotnet", "build", root/"Tools", "-v:q"], check=True)
    def run(text, error=None):
        path.write_bytes(text.encode())
        result = subprocess.run(["dotnet", root/"Tools/bin/Release/net11.0/Tools.dll", "check", "--rules", path,
                                 "--cache", cache, "--output", tmp], text=True, capture_output=True)
        if error:
            assert result.returncode and error.lower() in result.stderr.lower(), (text, result.stderr)
        else:
            assert not result.returncode, result.stderr
            return (Path(tmp)/"SurfaceRules.g.cs").read_text()

    run(rules.read_text())
    prefix = "1570\n  model\n    "
    data = run(prefix+"surface unknown_native_surface\n    colors\n      #8aB\n        solid true")
    assert "0x88AABBFFu" in data and "unknown_native_surface" in data
    assert "1570" not in run("1-3 5 // Test\n  model\n    solid false")
    base = prefix+"solid true\n    "
    run(base+"textures\n      solid true","Redundant solid true")
    run(base+"textures\n      8\n        solid true","Redundant solid true")
    run(prefix+"textures\n      solid true\n      8\n        solid true","Redundant solid true")
    run(base+"colors\n      #abc\n        solid true","Redundant solid true")
    for override in ("false","passableToPlayers"):
        run(base+"textures\n      solid "+override+"\n      8\n        solid true")
        run(base+"textures\n      8\n        solid "+override+"\n    colors\n      #abc\n        solid true")
    run(prefix+"patchSeams\n      twoSidedTextures 8")
    run(prefix+"patchSeams\n      twoSidedTextures 65535","no texture")
    for suffix, message in [
        ("solid true\n","final newline"), ("solid true ","trailing whitespace"),
        ("solid true\n    solid false","Duplicate"), ("solid true// Test","space"),
        ("solid true //  Test","space"), ("solid true\n  // Test","comment"),
        ("solid true\n     surface glass","spaces"), ("solid\ttrue","Tab"),
        ("solid true false","solid"), ("solid [true]","punctuation"),
        ("comment Test","unknown"), ("patchSeams\n      minHeight .10","use .1"),
        ("patchSeams\n      minHeight 0.1","use .1"),
        ("patchSeams\n      twoSidedTextures 8 8","unique"),
        ("colors\n      #112233FF\n        solid false","Use #123"),
        ("colors\n      #abc #ABC\n        solid false","duplicate color")
    ]:
        run(prefix+suffix,message)
    run("1-4 4\n  model\n    solid true","ascending")
    run("1-65536\n  model\n    solid true","Invalid ID")
    run("1-4\n  model\n    solid true\n2\n  model\n    solid false","Duplicate ID")
    run("12 13\n  model\n    solid true\n14\n  model\n    solid false")
    run("12 16384\n  model\n    solid true\n14\n  model\n    solid false","ascending across groups")
    wood = "\n  texture\n    surface wood"
    run("77 78"+wood+"\n80"+wood,"77 78 80")
    run("77 78 80"+wood)
    run("77 78"+wood+"\n79\n  texture\n    surface metal\n80"+wood)
    run("77-79"+wood+"\n81 // Another ID"+wood,"Merge identical")
    run("1\n  model\n    solid false\n    surface wood\n2\n  model\n    surface wood\n    solid false","Merge identical")
    run("1667\n  model\n    textures\n      8\n        surface wood\n      80\n        surface wood","8 80")
    run("1\n  model\n    inherit model 2","Missing model 2")
    run("1\n  model\n    inherit texture 2\n2\n  texture\n    inherit model 1","Circular")
    run("1\n  model\n    inherit model 1-2","Expected inherit")
    run("1\n  model\n    inherit texture 8\n8\n  texture\n    surface wood")
    run("1641\n  model\n    inherit model 1667\n1667\n  model\n    patchSeams\n      twoSidedTextures 80","has no texture 80")
    parent = "638\n  texture\n    surface water\n    solid false"
    child = "\n1667\n  model\n    textures\n      8\n        "
    assert run(parent+child+"inherit texture 638\n        solid true")==run(parent+child+"surface water\n        solid true")
    assert run(parent+"\n1667\n  model\n    textures\n      inherit texture 638")==run(parent+"\n1667\n  model\n    textures\n      surface water\n      solid false")
    chain = "1\n  texture\n    inherit texture 2\n    surface metal\n2\n  texture\n    inherit texture 638\n"+parent
    run(chain,"Use inherit texture 638")
    run(chain.replace("inherit texture 638","inherit texture 638\n    solid false"),"Redundant inheritance")
    changed = chain.replace("inherit texture 638","inherit texture 638\n    surface wood")
    assert run(changed)==run(changed.replace("inherit texture 2","solid false"))
    run("1\n  model\n    solid false\n2\n  model\n    inherit model 1\n3\n  model\n    inherit model 2","Use inherit model 1")
    base = "1570\n  model\n    surface wood\n    patchSeams\n      boundaries false\n      twoSidedTextures 8"
    child = "\n1571\n  model\n    "
    assert run(base+child+"inherit model 1570\n    surface metal")==run(base+child+base.split("    ",1)[1].replace("wood","metal"))
