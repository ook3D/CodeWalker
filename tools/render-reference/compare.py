"""Compares a capture with the reference: pictures against the recorded tolerance, and frame times. See README.md."""
import argparse, itertools, json, sys
from pathlib import Path
from PIL import Image, ImageChops

CHANGED = 8  # a pixel counts as changed when a channel differs by more than this (of 255)
MEAN_FLOOR, CHANGED_FLOOR, NOISE_FACTOR = 0.25, 0.05, 3  # floors: mean difference, percent of pixels changed


def difference(a_path, b_path):
    a, b = Image.open(a_path).convert("RGB"), Image.open(b_path).convert("RGB")
    if a.size != b.size:
        raise ValueError(f"sizes differ: {a.size} and {b.size}")
    diff = ImageChops.difference(a, b)
    r, g, bl = diff.split()
    worst = ImageChops.lighter(ImageChops.lighter(r, g), bl)  # per pixel, the channel that differs most
    histogram = worst.histogram()
    total = a.width * a.height
    channels = diff.histogram()
    return {
        "max": max(i for i, n in enumerate(histogram) if n),
        "mean": sum((i % 256) * n for i, n in enumerate(channels)) / (total * 3),
        "changedPercent": sum(histogram[CHANGED + 1:]) * 100.0 / total,
    }, diff.point(lambda v: min(255, v * 8))


def record_noise(reference):
    """Differences between the reference's own runs set each scene's tolerance."""
    noise, tolerance = {}, {}
    (reference / "noise").mkdir(exist_ok=True)
    for scene in sorted((reference / "runs").iterdir()):
        shots = sorted(scene.glob("run*/screen.png"))
        if len(shots) < 2:
            print(f"{scene.name}: fewer than two runs, no noise figure")
            continue
        results = [difference(a, b) for a, b in itertools.combinations(shots, 2)]
        worst = {key: max(r[0][key] for r in results) for key in results[0][0]}
        max(results, key=lambda r: r[0]["mean"])[1].save(reference / "noise" / f"{scene.name}.png")
        noise[scene.name] = worst
        tolerance[scene.name] = {"mean": round(max(MEAN_FLOOR, worst["mean"] * NOISE_FACTOR), 3),
                                 "changedPercent": round(max(CHANGED_FLOOR, worst["changedPercent"] * NOISE_FACTOR), 3)}
        print(f"{scene.name:12} noise max {worst['max']:3} mean {worst['mean']:.4f} changed {worst['changedPercent']:.4f}%  "
              f"-> tolerance mean {tolerance[scene.name]['mean']} changed {tolerance[scene.name]['changedPercent']}%")
    (reference / "noise.json").write_text(json.dumps(noise, indent=2))
    (reference / "tolerance.json").write_text(json.dumps(tolerance, indent=2))


def compare(reference, candidate, out):
    tolerance = json.loads((reference / "tolerance.json").read_text())
    out.mkdir(parents=True, exist_ok=True)
    failed = []
    for name, limit in tolerance.items():
        shot = candidate / "pictures" / f"{name}.png"
        if not shot.exists():
            print(f"{name:12} FAIL  no picture")
            failed.append(name)
            continue
        result, image = difference(reference / "pictures" / f"{name}.png", shot)
        image.save(out / f"{name}.png")
        ok = result["mean"] <= limit["mean"] and result["changedPercent"] <= limit["changedPercent"]
        if not ok:
            failed.append(name)
        print(f"{name:12} {'pass' if ok else 'FAIL'}  max {result['max']:3}  mean {result['mean']:.4f} (<= {limit['mean']})  "
              f"changed {result['changedPercent']:.4f}% (<= {limit['changedPercent']}%)")

    before = json.loads((reference / "timings.json").read_text())
    after_file = candidate / "timings.json"
    if after_file.exists():
        after = json.loads(after_file.read_text())
        print(f"\nframe times, ms (reference -> candidate); 'slower' means over 5% above the reference's slowest run")
        for name, old in before.items():
            new = after.get(name)
            if not new:
                continue
            cells = []
            for key in ("frameMs_median", "frameMs_p95", "gpuMs_median"):
                if key in old and key in new:
                    slower = new[key] > old[key + "_range"][1] * 1.05
                    cells.append(f"{key} {old[key]:.3f} -> {new[key]:.3f}{' slower' if slower else ''}")
            print(f"{name:12} " + "  ".join(cells))
    print(f"\ndifference images (8x) in {out}")
    print("FAIL: " + ", ".join(failed) if failed else "PASS")
    return not failed


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--reference", required=True, type=Path)
    parser.add_argument("--candidate", type=Path)
    parser.add_argument("--out", type=Path, help="for difference images; <candidate>/diff by default")
    parser.add_argument("--record-noise", action="store_true", help="set the tolerance from the reference's own runs")
    options = parser.parse_args()
    if options.record_noise:
        record_noise(options.reference)
    if options.candidate:
        if not compare(options.reference, options.candidate, options.out or options.candidate / "diff"):
            sys.exit(1)
    elif not options.record_noise:
        parser.error("give --candidate or --record-noise")


if __name__ == "__main__":
    main()
