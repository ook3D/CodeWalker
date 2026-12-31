"""Captures pictures and frame times of the scenes in scenes.json from a built CodeWalker. See README.md."""
import argparse, json, os, shutil, subprocess, sys, tempfile, xml.etree.ElementTree as ET
from pathlib import Path
from PIL import Image, ImageChops

HERE = Path(__file__).resolve().parent
REPO = HERE.parents[1]


def build_harness(work):
    source = work / "harness-source"
    shutil.copytree(HERE / "harness", source, ignore=shutil.ignore_patterns("bin", "obj"), dirs_exist_ok=True)
    subprocess.run(["dotnet", "build", str(source / "Harness.csproj"), "-c", "Release", "-o", str(work / "harness"),
                    "--nologo", "-v", "q"], check=True, stdout=subprocess.DEVNULL)
    return work / "harness" / "RenderReferenceHarness.dll"


def write_settings(source, target, values):
    tree = ET.parse(source) if source.exists() else ET.ElementTree(ET.Element("Settings"))
    for name, value in values.items():
        element = tree.getroot().find(name)
        if element is None:
            element = ET.SubElement(tree.getroot(), name)
        element.text = value
    tree.write(target, encoding="utf-8", xml_declaration=True)


def content_percent(picture):
    """Pixels that differ from the left edge of their own row. An empty view, plain or sky gradient, has next to none."""
    image = Image.open(picture).convert("RGB")
    background = image.crop((0, 0, 1, image.height)).resize(image.size, Image.NEAREST)
    r, g, b = ImageChops.difference(image, background).split()
    histogram = ImageChops.lighter(ImageChops.lighter(r, g), b).histogram()
    return sum(histogram[13:]) * 100.0 / (image.width * image.height)


def empty_problem(scene, run):
    if not run["loadedTextures"]:
        return "no textures loaded"
    if scene["kind"] == "particle":
        if not run["particles"]:
            return "no particles alive"
    elif not run["drawnGeometries"]:
        return "no geometry drawn"
    if run["contentPercent"] < 0.3:
        return f"picture is empty: {run['contentPercent']}% of it differs from the background"
    return None


def world_timing(folder):
    """Median and p95 from the frames the app's own benchmark recorded."""
    result = {}
    lines = (folder / "summary.txt").read_text(encoding="utf-8-sig").splitlines()
    for key, label in (("frameMs", "FRAME ms"), ("gpuMs", "GPU TOTAL")):
        for line in lines:
            if line.startswith(label):
                parts = line[len(label):].split()
                result[key] = {"median": float(parts[1]), "p95": float(parts[3])}
    return result


def run_scene(app, harness, scene, config, settings_from, folder, max_other_cpu):
    shutil.rmtree(folder, ignore_errors=True)
    folder.mkdir(parents=True)
    write_settings(settings_from, app / "Settings.xml", {**config["settings"], **scene.get("settings", {})})
    scene_file = folder / "scene.json"
    scene_file.write_text(json.dumps(scene))
    env = dict(os.environ, DOTNET_STARTUP_HOOKS=str(harness), CW_REF_SCENE=str(scene_file), CW_FRAME_BENCH=str(folder),
               CW_FRAME_BENCH_SIZE="x".join(map(str, config["window"])), CW_FRAME_BENCH_SCENES="city",
               CW_FRAME_BENCH_FRAMES=str(scene.get("frames", 1000)))
    args = [str(app / "CodeWalker.exe")] + ([scene["mode"]] if "mode" in scene else [])
    process = subprocess.Popen(args, cwd=app, env=env)
    try:
        process.wait(timeout=scene.get("timeout", 240) + 30)
    except subprocess.TimeoutExpired:
        process.kill()  # only the process started here
        return None, "timed out"
    error = folder / "harness-error.txt"
    if error.exists():
        return None, error.read_text()
    if not (folder / "run.json").exists():
        return None, f"no result, exit code {process.returncode}"
    run = json.loads((folder / "run.json").read_text(encoding="utf-8-sig"))
    if scene["kind"] == "world":
        run.update(world_timing(folder))
    run["contentPercent"] = round(content_percent(folder / "screen.png"), 2)
    (folder / "run.json").write_text(json.dumps(run, indent=2))
    problem = empty_problem(scene, run)
    if problem:
        return None, problem
    if run["client"] != "x".join(map(str, config["window"])):
        return None, "window is " + run["client"]
    if run["coveredBy"]:
        return None, "covered by " + "; ".join(run["coveredBy"])
    if run["otherCpuPercent"] > max_other_cpu:
        return None, f"other processes used {run['otherCpuPercent']}% CPU"
    wanted = scene.get("settings", {}).get("Upscaling", "Off")
    if wanted != "Off" and wanted.split()[0].lower() not in run["upscaling"].lower():
        return None, f"asked for {wanted}, got {run['upscaling']}"
    return run, None


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--app", required=True, type=Path, help="folder with CodeWalker.exe; it is copied, not changed")
    parser.add_argument("--out", required=True, type=Path)
    parser.add_argument("--scenes", help="comma separated names; all by default")
    parser.add_argument("--runs", type=int, default=3)
    parser.add_argument("--settings", type=Path, default=REPO / "x64" / "Release" / "Settings.xml",
                        help="user settings to start from (read only; holds the game folder)")
    parser.add_argument("--max-other-cpu", type=float, default=15.0)
    options = parser.parse_args()

    config = json.loads((HERE / "scenes.json").read_text())
    names = options.scenes.split(",") if options.scenes else [s["name"] for s in config["scenes"]]
    scenes = [s for s in config["scenes"] if s["name"] in names]
    out = options.out.resolve()
    failed = []
    with tempfile.TemporaryDirectory(prefix="cw-render-ref-", ignore_cleanup_errors=True) as temp:
        work = Path(temp)
        harness = build_harness(work)
        app = work / "app"
        shutil.copytree(options.app, app, ignore=shutil.ignore_patterns("Settings.xml"))
        for scene in scenes:
            shutil.rmtree(out / "runs" / scene["name"], ignore_errors=True)  # no runs left over from an earlier capture
            for number in range(1, options.runs + 1):
                folder = out / "runs" / scene["name"] / f"run{number}"
                for attempt in range(3):
                    run, problem = run_scene(app, harness, scene, config, options.settings, folder, options.max_other_cpu)
                    if run:
                        print(f"{scene['name']} run{number}: frame {run.get('frameMs', {}).get('median')} ms, "
                              f"gpu {run.get('gpuMs', {}).get('median')} ms, other CPU {run['otherCpuPercent']}%, "
                              f"textures {run['loadedTextures']}", flush=True)
                        break
                    for leftover in ("screen.png", "run.json"):  # nothing rejected may pass for a reference
                        (folder / leftover).unlink(missing_ok=True)
                    print(f"{scene['name']} run{number} attempt {attempt + 1} rejected: {problem[:2000]}", flush=True)
                    if problem.startswith("Unhandled in the app"):  # a fault, not a disturbance: trying again would hide it
                        failed.append(f"{scene['name']} run{number}")
                        break
                else:
                    failed.append(f"{scene['name']} run{number}")
                    break
            first = out / "runs" / scene["name"] / "run1" / "screen.png"
            (out / "pictures" / f"{scene['name']}.png").unlink(missing_ok=True)
            if first.exists():
                (out / "pictures").mkdir(exist_ok=True)
                shutil.copy(first, out / "pictures" / f"{scene['name']}.png")
    write_timings(out, config)
    shutil.copy(HERE / "scenes.json", out / "scenes.json")
    if failed:
        sys.exit("failed: " + ", ".join(failed))


def write_timings(out, config):
    """Median over the accepted runs of each scene's median and p95, with the run to run spread."""
    timings = {}
    for scene in config["scenes"]:
        runs = [json.loads(p.read_text()) for p in sorted((out / "runs" / scene["name"]).glob("run*/run.json"))]
        if not runs:
            continue
        entry = {"runs": len(runs), "upscaling": runs[0]["upscaling"], "maxOtherCpuPercent": max(r["otherCpuPercent"] for r in runs)}
        for key in ("frameMs", "gpuMs"):
            for stat in ("median", "p95"):
                values = sorted(r[key][stat] for r in runs if key in r)
                if values:
                    entry[f"{key}_{stat}"] = values[len(values) // 2]
                    entry[f"{key}_{stat}_range"] = [values[0], values[-1]]
        timings[scene["name"]] = entry
    (out / "timings.json").write_text(json.dumps(timings, indent=2))


if __name__ == "__main__":
    main()
