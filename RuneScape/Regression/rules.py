"""Run with the path to a revision 530 cache. Only writes to a temporary directory."""
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

source = Path(__file__).resolve().parents[1]/"Code"/"Revision530"
cache = Path(sys.argv[1]).resolve()
with tempfile.TemporaryDirectory() as tmp:
    root = Path(tmp)
    shutil.copy(source/"generate.py",root)
    def run(data, error=None):
        (root/"overrides.json").write_text(json.dumps(data))
        result = subprocess.run([sys.executable, root/"generate.py",cache],capture_output=True,text=True)
        if error:
            assert result.returncode and error in result.stderr, result.stderr
            return
        assert not result.returncode, result.stderr
        return (root/"SurfaceRules.g.cs").read_text()

    run(json.loads((source/"overrides.json").read_text()))
    rule = {"surface":"unknown_native_surface","colors":{"#8aBF":{"solid":True}},
            "textures":{"solid":False,"8":{"solid":"passableToPlayers"}}}
    a = run({"1570":{"model":rule}})
    assert "0x88AABBFFu" in a and "unknown_native_surface" in a
    assert "1570" not in run({})
    rule["colors"] = {"#88aabbff":{"solid":True}}
    assert run({"1570":{"model":rule}}) == a
    run({"1570":{"model":{"twoSidedTextures":[65534]}}},"twoSidedTextures references")
    run({"1570":{"model":{"textures":{"65534":{}}}}},"textures references")
    run({"1570":{"model":{"solid":"invalid"}}},"invalid solid")
    run({"1":{"texture":{"solid":True}}},"cannot enable")
    run({"2":{"model":{"patchSeams":"raisedTwo"}}},"expected object")
    run({"3":{"model":{"colors":{"#FFFF00":{}}}}},"invalid RGBA")
    run({"4":{"model":{"patchSeams":{"maxHeightPercent":101}}}},"out of range")
    run({"5":{"texture":{"damage":{"type":"Test","amount":5}}}},"unknown damage")
    run({"6":{"model":{"textures":{"colors":{}}}}},"invalid ID")
