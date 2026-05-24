# SunScout Desktop

Cross-platform **solar panel inspection suite** and **dataset builder** for the SunScout project.

Built with Avalonia UI (.NET 10). Matches the mobile app’s SQLite schema and adds a desktop-grade dual-model inspection pipeline.

## Features

### Inspection pipeline
- **YOLO11 segmentation (`best.onnx`)** — finds individual solar panels in drone/site photos
- **EfficientNetB0 classifier (`best_model.onnx`)** — 6-class fault classification on each detected panel crop
- Whole-image fallback when no panels are detected
- Live RTMP ingest (DJI / ffmpeg) with frame capture into projects

### Dataset workspace (SQLite)
- Create projects, import images, label assets, run batch analysis
- Per-asset detections stored in `asset_detections`
- Run history with portfolio summaries
- Export labeled zip (`images/`, `labels/`, `classes.txt`, `dataset.yaml`, `manifest.json`)

### Live feed
- Native C# RTMP server via [LiveStreamingServerNet](https://www.nuget.org/packages/LiveStreamingServerNet.Rtmp)
- FFmpeg decode → real-time preview
- Inspect or save current frame into any project
- **Auto-save panel crops** — YOLO (ONNX) detects panels on a throttled interval and writes cropped assets into the selected project

## Self-contained ML

All inference runs **in-process** via [ONNX Runtime for C#](https://onnxruntime.ai/docs/get-started/with-csharp.html). There is **no Python**, PyTorch, or Ultralytics at runtime — only the shipped `.onnx` files. FFmpeg is used only for RTMP video decode, not for model inference.

## Models

| Model | File | Role |
|-------|------|------|
| YOLO11 seg | `assets/models/best.onnx` | Panel detection (exported from `best.pt`) |
| EfficientNet | `assets/models/best_model.onnx` | Fault classification (shared with mobile) |
| PyTorch source | `assets/models/best.pt` | Reference only; runtime uses ONNX |

YOLO classes: Bird-drop, Defective, Dusty, Electrical-Damage, Non-Defective, Physical-Damage, Snow  
Classifier classes: Bird-drop, Clean, Dusty, Electrical-damage, Physical-Damage, Snow-Covered

## Requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- **FFmpeg** on `PATH` (live feed decode)
- Models in `assets/models/` (included in build output)

## Run

```bash
cd sunscout-desktop
dotnet run
```

### Typical workflow
1. **Projects** → New project → Import images (or capture from Live Feed)
2. **Analysis** → Select project → Run YOLO + classifier on all assets
3. **Projects** → Open asset → Review detections, set manual label, Save
4. **Projects** → Export zip for training / sharing
5. **Live Feed** → RTMP from DJI at `rtmp://<ip>:1935/live` (blank stream key)

## Configuration

Settings are persisted to `{DataDirectory}/config.json` (default: `~/.local/share/SunScout` on Linux).

- RTMP port / app / stream key
- Model paths
- Detector confidence & IoU thresholds
- Toggle YOLO-before-classify
- Auto-inspect on import

Database: `{DataDirectory}/solarcheck.db` (compatible with mobile schema + `asset_detections`)

## Architecture

```text
Image / RTMP frame
    → YOLO11 ONNX (panel boxes)
    → crop each panel
    → EfficientNet ONNX (fault class)
    → SQLite (assets, detections, runs)
    → Export zip / dashboard stats
```

## License

Same as the SunScout project.
