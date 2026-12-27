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
    prefix = "1570\n\tmodel\n\t\t"
    data = run(prefix+"surface unknown_native_surface\n\t\tcolors\n\t\t\t#3bE318\n\t\t\t\tsolid true")
    assert "0x3BE318FFu" in data and "unknown_native_surface" in data
    assert "1570" not in run("1-3 5 // Test\n\tmodel\n\t\tsolid false")
    base = prefix+"solid true\n\t\t"
    run(base+"textures\n\t\t\tsolid true","Redundant solid true")
    run(base+"textures\n\t\t\t8\n\t\t\t\tsolid true","Redundant solid true")
    run(prefix+"textures\n\t\t\tsolid true\n\t\t\t8\n\t\t\t\tsolid true","Redundant solid true")
    run(base+"colors\n\t\t\t#000\n\t\t\t\tsolid true","Redundant solid true")
    for override in ("false","passableToPlayers"):
        run(base+"textures\n\t\t\tsolid "+override+"\n\t\t\t8\n\t\t\t\tsolid true")
        run(base+"textures\n\t\t\t8\n\t\t\t\tsolid "+override+"\n\t\tcolors\n\t\t\t#000\n\t\t\t\tsolid true")
    run(prefix+"patchSeams\n\t\t\ttwoSidedTextures 8")
    run(prefix+"patchSeams\n\t\t\ttwoSidedTextures 65535","no texture")
    for suffix, message in [
        ("solid true\n","final newline"), ("solid true ","trailing whitespace"),
        ("solid true\n\t\tsolid false","Duplicate"), ("solid true// Test","space"),
        ("solid true //  Test","space"), ("solid true\n\t// Test","comment"),
        ("solid true\n\t\t surface glass","spaces"), ("solid\ttrue","Tab"),
        ("solid true false","solid"), ("solid [true]","punctuation"),
        ("comment Test","unknown"), ("patchSeams\n\t\t\tminHeight .10","use .1"),
        ("patchSeams\n\t\t\tminHeight 0.1","use .1"),
        ("patchSeams\n\t\t\ttwoSidedTextures 8 8","unique"),
        ("colors\n\t\t\t#112233FF\n\t\t\t\tsolid false","Use #123"),
        ("colors\n\t\t\t#abc #ABC\n\t\t\t\tsolid false","duplicate color")
    ]:
        run(prefix+suffix,message)
    run("1-4 4\n\tmodel\n\t\tsolid true","ascending")
    run("1-65536\n\tmodel\n\t\tsolid true","Invalid ID")
    run("1-4\n\tmodel\n\t\tsolid true\n2\n\tmodel\n\t\tsolid false","Duplicate ID")
    run("12 13\n\tmodel\n\t\tsolid true\n14\n\tmodel\n\t\tsolid false")
    run("12 16384\n\tmodel\n\t\tsolid true\n14\n\tmodel\n\t\tsolid false","ascending across groups")
    wood = "\n\ttexture\n\t\tsurface wood"
    run("77 78"+wood+"\n80"+wood,"77 78 80")
    run("77 78 80"+wood)
    run("77 78"+wood+"\n79\n\ttexture\n\t\tsurface metal\n80"+wood)
    run("77-79"+wood+"\n81 // Another ID"+wood,"Merge identical")
    run("1\n\tmodel\n\t\tsolid false\n\t\tsurface wood\n2\n\tmodel\n\t\tsurface wood\n\t\tsolid false","Merge identical")
    run("1667\n\tmodel\n\t\ttextures\n\t\t\t8\n\t\t\t\tsurface wood\n\t\t\t80\n\t\t\t\tsurface wood","8 80")
    run("1\n\tmodel\n\t\tinherit model 2","Missing model 2")
    run("1\n\tmodel\n\t\tinherit texture 2\n2\n\ttexture\n\t\tinherit model 1","Circular")
    run("1\n\tmodel\n\t\tinherit model 1-2","Expected inherit")
    run("1\n\tmodel\n\t\tinherit texture 8\n8\n\ttexture\n\t\tsurface wood")
    run("1641\n\tmodel\n\t\tinherit model 1667\n1667\n\tmodel\n\t\tpatchSeams\n\t\t\ttwoSidedTextures 80","has no texture 80")
    parent = "638\n\ttexture\n\t\tsurface water\n\t\tsolid false"
    child = "\n1667\n\tmodel\n\t\ttextures\n\t\t\t8\n\t\t\t\t"
    assert run(parent+child+"inherit texture 638\n\t\t\t\tsolid true")==run(parent+child+"surface water\n\t\t\t\tsolid true")
    assert run(parent+"\n1667\n\tmodel\n\t\ttextures\n\t\t\tinherit texture 638")==run(parent+"\n1667\n\tmodel\n\t\ttextures\n\t\t\tsurface water\n\t\t\tsolid false")
    chain = "1\n\ttexture\n\t\tinherit texture 2\n\t\tsurface metal\n2\n\ttexture\n\t\tinherit texture 638\n"+parent
    run(chain,"Use inherit texture 638")
    run(chain.replace("inherit texture 638","inherit texture 638\n\t\tsolid false"),"Redundant inheritance")
    changed = chain.replace("inherit texture 638","inherit texture 638\n\t\tsurface wood")
    assert run(changed)==run(changed.replace("inherit texture 2","solid false"))
    run("1\n\tmodel\n\t\tsolid false\n2\n\tmodel\n\t\tinherit model 1\n3\n\tmodel\n\t\tinherit model 2","Use inherit model 1")
    base = "1570\n\tmodel\n\t\tsurface wood\n\t\tpatchSeams\n\t\t\tboundaries false\n\t\t\ttwoSidedTextures 8"
    child = "\n1571\n\tmodel\n\t\t"
    assert run(base+child+"inherit model 1570\n\t\tsurface metal")==run(base+child+base.split("\t\t",1)[1].replace("wood","metal"))
    run("1\n  model\n    solid false","Indent with tabs")
    run("1\n\t\tmodel","one tab per level")
    wood_model = prefix+"surface wood\n\t\t"
    run(wood_model+"textures\n\t\t\tsurface wood","Redundant surface")
    run(wood_model+"textures\n\t\t\t8\n\t\t\t\tsurface Wood","Redundant surface")
    run(wood_model+"colors\n\t\t\t#000\n\t\t\t\tsurface wood","Redundant surface")
    run(prefix+"textures\n\t\t\tsurface wood\n\t\t\t8\n\t\t\t\tsurface wood","Redundant surface")
    run("8"+wood+"\n"+prefix+"textures\n\t\t\t8\n\t\t\t\tsurface wood","Redundant surface")
    run("8"+wood+"\n"+prefix+"inherit texture 8\n\t\tsurface wood","Redundant surface")
    run("8"+wood+"\n"+prefix+"surface metal\n\t\ttextures\n\t\t\t8\n\t\t\t\tsurface wood")
    run(wood_model+"textures\n\t\t\tsurface glass\n\t\t\t8\n\t\t\t\tsurface wood")
    run(prefix+"colors\n\t\t\t#281810 #000\n\t\t\t\tsolid false")
    run(prefix+"colors\n\t\t\t#000 #123\n\t\t\t\tsolid false","Model 1570 has no color #112233FF")
    run(prefix+"colors\n\t\t\t#28181080\n\t\t\t\tsolid false","no color #28181080")
    run("15402\n\tmodel\n\t\tcolors\n\t\t\t#564E2D\n\t\t\t\tsolid false")
    run(prefix+"colors\n\t\t\t#281810\n\t\t\t\tsolid false\n1641\n\tmodel\n\t\tinherit model 1570","Model 1641 has no color")
    run("1570 1641\n\tmodel\n\t\tcolors\n\t\t\t#281810\n\t\t\t\tsolid false","Model 1641 has no color")
