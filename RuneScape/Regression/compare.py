"""Run in a temporary directory so no cache data enters the source tree."""
import json
import math
import argparse
import os
import re
import subprocess
import tempfile
from pathlib import Path

here = Path(__file__).resolve().parent
args = argparse.ArgumentParser()
args.add_argument("client", type=Path)
args.add_argument("cache", type=Path)
args.add_argument("--capture", type=Path)
args.add_argument("--views", type=int, nargs="+", help="Capture only the listed zero-based view indices")
args.add_argument("--project", type=Path)
args.add_argument("--cli", type=Path)
args.add_argument("--quiet", action="store_true")
args.add_argument("--jdk", type=Path)
args.add_argument("--source", type=Path, default=here.parent / "Code" / "Revision530")
options = args.parse_args()
if bool(options.cli)!=bool(options.project) or (options.capture and not options.cli):
    args.error("Supply both --cli and --project for s&box checks or capture")
rt = options.client.resolve()
cache = options.cache.resolve()
classpath = "classes" + os.pathsep + str(rt / "lib" / "*")


def run(*command):
    result = subprocess.run(command, cwd=temp, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
    if result.returncode or not options.quiet:
        print(result.stdout, end="")
    if result.returncode:
        raise SystemExit(result.returncode)


def jdk(tool):
    return options.jdk / "bin" / tool if options.jdk else tool


def compile_java(files):
    Path(temp, "files").write_text("\n".join('"' + f.as_posix() + '"' for f in files))
    run(jdk("javac"), "-encoding", "UTF-8", "--release", "8", "-Xlint:-options",
        "-cp", classpath, "-d", "classes", "@files")


with tempfile.TemporaryDirectory() as temp:
    Path(temp, "classes").mkdir()
    # Compile modules in dependency order to avoid rt4 names shadowing AWT.
    for module in ("deob-annotations", "signlink"):
        compile_java((rt / module / "src/main/java").rglob("*.java"))
    # Generate a Java declaration from the sole Kotlin plugin interface.
    src = next((rt / "client/src").rglob("RoofVisibilityHandler.kt")).read_text()
    interface = Path(temp, "RoofVisibilityHandler.java")
    types = {"Int": "int", "Long": "long", "Boolean": "boolean", "": "void"}
    lines = ["package plugin.api;", "public interface RoofVisibilityHandler {"]
    for name, params, ret in re.findall(r"fun (\w+)\((.*?)\)(?:: (\w+))?", src):
        p = ", ".join(types[t] + " " + n for n, t in re.findall(r"(\w+): (\w+)", params))
        lines.append(f"{types[ret]} {name}({p});")
    interface.write_text("\n".join(lines + ["}"]))
    compile_java([interface, here / "Reference.java", here / "CameraProbe.java", *(rt / "client/src/main/java").rglob("*.java")])
    run("dotnet", "build", here / "Regression.csproj", "-o", "bin",
        "-p:SourceRoot530=" + str(options.source.resolve()), "-p:BaseIntermediateOutputPath=" + temp + "/obj/")
    commands = ("36", "76", "496", "-704")
    run("dotnet", "bin/Regression.dll", cache, "export", *commands)
    run(jdk("java"), "-cp", classpath, "rt4.Reference", *commands)
    run("dotnet", "bin/Regression.dll", cache, "compare", *commands)

    if options.project and options.cli:
        def editor(code):
            code = """
var savedInterpolation = ConsoleSystem.GetValue("rs.interpolate");
var savedIds = ConsoleSystem.GetValue("rs.debug_ids");
try {
""" + code + """
} finally {
    ConsoleSystem.Run("rs.interpolate " + savedInterpolation);
    ConsoleSystem.Run("rs.debug_ids " + (string.IsNullOrWhiteSpace(savedIds) ? "off" : savedIds));
}
"""
            process = subprocess.run([options.cli.resolve(), "--call", "run_csharp", json.dumps({"code": code})],
                                     cwd=options.project.resolve(), stdout=subprocess.PIPE, text=True, timeout=90)
            if process.returncode:
                raise RuntimeError(process.stdout)
            return json.loads(process.stdout)

        rows = []
        for x, y, z, pitch, yaw in json.loads((here / "views.json").read_text()):
            for delta in (-1, 0, 1):
                p = round(pitch*2048/360)
                a = (round((yaw+180)*2048/360)+delta) % 2048
                # views.json records feet at 44.2 units per tile with a 60-unit eye offset.
                eye = [round(v*128/44.2) for v in (y, -x, -z-60)]
                row = eye + [p, a]
                cp, sp = math.cos(p*math.pi/1024), math.sin(p*math.pi/1024)
                ca, sa = math.cos(a*math.pi/1024), math.sin(a*math.pi/1024)
                for u in (-192, 0, 192):
                    for v in (-144, 0, 144):
                        depth = 1024*cp - v*sp
                        offset = (u*ca-depth*sa, u*sa+depth*ca, v*cp+1024*sp)
                        row.extend(round(r+d) for r,d in zip(eye,offset))
                rows.append(row)
        Path(temp, "points").write_text("\n".join(" ".join(map(str,r)) for r in rows))
        run(jdk("java"), "-cp", classpath, "rt4.CameraProbe")
        expected = [list(map(int,line.split())) for line in Path(temp,"pixels").read_text().splitlines()]
        # Keep each inline editor script below Windows' command line limit.
        camera = (here / "Camera.csx").read_text()
        actual = []
        for start in range(0, len(rows), 96):
            payload = ",".join("new[]{" + ",".join(map(str,r)) + "}" for r in rows[start:start+96])
            actual.extend(editor(camera.replace("POINTS", payload)))
        error = max(math.dist(p,q) for p,q in zip(actual,expected,strict=True))
        if error > 3:
            raise RuntimeError(f"Camera projection drift: {error:.2f}px")

        # Match DoorActionHandler.getRotationPoint using the installed server config.
        doors = json.loads((cache.parent / "configs/door_configs.json").read_text())
        config = next(d for d in doors if int(d["id"])==36846)
        result = editor((here / "Door.csx").read_text())
        angle = round(-result["yaw"]/90) % 4
        point = [(-1,0),(0,1),(1,0),(0,-1)][angle]
        if (int(config["replaceId"])!=36848 or not result["ok"] or result["closed"]>0.01 or
                math.dist((result["dx"],result["dy"]),point)>0.01 or
                round(-result["turned"]/90)%4 != (angle+1)%4 or result["labels"]<1):
            raise RuntimeError(f"Door or HUD mismatch: {result}")
        if editor((here / "PlayerNpc.csx").read_text()) is not True:
            raise RuntimeError("Player model or two-sided collision check failed")
        weapons = editor((here / "Combat.csx").read_text())
        for item, maximum in zip(weapons,[2,30,28,11,0],strict=True):
            if not isinstance(item,dict) or item["duration"]<=0 or max(item["spell"],item["range"])!=maximum:
                raise RuntimeError(f"Attack data mismatch: {item}")
        if options.capture:
            directory = options.capture.resolve()
            directory.mkdir(exist_ok=True, parents=True)
            if any(c in str(directory) for c in '"{}'):
                raise ValueError("Unsupported character in capture path")
            for index, row in enumerate(rows[1::3]):
                if options.views and index not in options.views:
                    continue
                x, y, z, pitch, yaw = row[:5]
                code = (here / "Capture.csx").read_text()
                code = code.replace("POSITION", f"new Vector3({-y},{x},{-z})*(44.2f/128)")
                code = code.replace("PITCH", f"{pitch}*360f/2048").replace("YAW", f"{yaw}*360f/2048-180")
                code = code.replace("DIRECTORY", directory.as_posix()).replace("INDEX",str(index))
                if not editor(code):
                    raise RuntimeError(f"Scene did not load for view {index}")
        if not options.quiet:
            print(f"{len(actual)} camera points within {error:.2f}px. Door, HUD and combat data passed.")
