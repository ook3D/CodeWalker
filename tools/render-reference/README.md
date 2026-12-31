# Render reference

Takes pictures and frame times of fixed scenes from a built CodeWalker, and compares two such captures. It is for checking
that a change to the renderer leaves its pictures alone.

Needs Windows, a GTA V folder that CodeWalker is already set up for, the .NET SDK and Python with Pillow. The primary screen
must be at least 1920x1080. Leave the windows alone while it runs: they are on top and take no input, and a run that another
window covers is taken again.

```
python tools/render-reference/capture.py --app artifacts/d3d11-reference/app --out artifacts/d3d11-reference
python tools/render-reference/compare.py --reference artifacts/d3d11-reference --record-noise

python tools/render-reference/capture.py --app x64/Release --out artifacts/d3d12-candidate
python tools/render-reference/compare.py --reference artifacts/d3d11-reference --candidate artifacts/d3d12-candidate
```

`--scenes city,ped` picks scenes, `--runs` sets the repeats (3). The app folder is copied to a temporary one, and `Settings.xml`
is written there from `--settings` (by default `x64/Release/Settings.xml`, which is only read) plus the values in `scenes.json`.
The pictures and copied settings hold game data and personal paths: keep them under `artifacts/`, which git ignores.

## Output

| | |
|---|---|
| `pictures/<scene>.png` | the 1920x1080 client area as the screen showed it, from the first run |
| `runs/<scene>/run<n>/` | each run's picture, `run.json` and, for the world view, the benchmark's `summary.txt` and `city.csv` |
| `timings.json` | per scene the median of the runs' median and p95 frame and GPU times, with the range over the runs |
| `noise.json`, `noise/`, `tolerance.json` | from `--record-noise` |

`compare.py` prints for each scene the largest and mean channel difference (of 255) and the percentage of pixels where a
channel differs by more than 8, writes an 8x difference image, and passes a scene when the mean and the percentage are within
`tolerance.json`: three times the reference's own run to run noise, and at least 0.25 and 0.05%. It exits with 1 on a failure.
Frame times are listed, not judged; "slower" marks one over 5% above the slowest reference run.

A run is rejected, and retried twice, when the view is empty (no textures, nothing drawn, or a picture that is all
background), the window was covered or had the wrong size, other processes used over 15% of the CPU (`--max-other-cpu`),
the requested upscaler was not active, or the harness failed.

An unhandled error in the app ends the run without a dialog, goes to the run's `harness-error.txt` and fails the capture; that
run is not repeated.

## How it drives the app

`harness/` is loaded with `DOTNET_STARTUP_HOOKS` and works by reflection, so the app needs no changes. World view scenes use the
app's `FrameBenchmark` (`CW_FRAME_BENCH`), which moves the camera and freezes time; the harness adds overlays and takes the
picture. In the viewers the harness stops the frame timer, pins the renderer's clock and puts particles and ped animation at
a fixed time.

It depends on these names, which the Direct3D 12 version has to keep, or the harness has to follow: `DXManager.dxform`,
`DXForm.RenderScene`, each form's `Renderer`, `frametimer`, `FrameBenchmark` (`scenes`, `state`, `stateFrames`, `gpuFrames`,
`BeginGpuFrame`, `GpuLap`, `EndScene`), `Renderer.PinClock`, `ShaderManager.RenderedGeometries` and `upscaler`, and
`SceneUpscaler.jitterIndex`. A missing one stops the run with its name. `FrameBenchmark` saves its own back buffer picture too;
if that code is not ported yet, the world view runs fail.

Frame times: the world view's are from the benchmark's recording (1000 frames, time running), the viewers' from 1000 frames with
time frozen. Present does not wait for vertical sync.
