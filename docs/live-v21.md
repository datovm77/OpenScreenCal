# OpenScreenCal · live desktop correction

[English overview](../README.md) · [简体中文](../README.zh-CN.md)

## Build and run

On Windows 11 x64, install the .NET 10 SDK specified in [global.json](../global.json). From a checkout of main, run the following in PowerShell.

```powershell
dotnet publish src/SoftCal.App/SoftCal.App.csproj -c Release -r win-x64 --self-contained true -o dist/OpenScreenCal
& .\dist\OpenScreenCal\SoftColorCalibrator.exe
```

Use the [Android ARM64 release](https://github.com/datovm77/soft-color-calibrator/releases/tag/v1.0.0) or [build the phone app](../BUILD.md). The phone protocol is unchanged. The existing Windows v1.0.0 binary predates this renderer.

## Measurement and persistence

The V21 path requires the same baseline checks as the MHC2 path, including a supported display, linear video LUT, no active hardware calibration and no pending restoration. Use 8-bit SDR with automatic color management off. Keep your brightness, display preset and ambient conditions stable.

1. The phone measures black, white, gray and primary patches. The desktop fits the RGB response and runs a control pass.
2. The app presents marked test frames. The camera checks whether the requested overlay actually reached the display. Forward and reverse passes compare 26 held-out targets with uncorrected output and application patterns. The app checks for channel regressions, unstable readings, drift and inconsistent motion before offering to save.
3. The computer restores the measurement session and asks for confirmation. A verified V21 model is saved under `%LOCALAPPDATA%\SoftColorCalibrator\V21`. One file per display contains a response table, format version, hashed display and profile identifiers, display mode, and checksums. The checksum detects accidental corruption. The model holds no image frames.
4. **Enable V21** validates the saved model and current display state. **Stop**, **Esc** or closing the application ends live rendering. **Remove model** also deletes the selected model. There is no login task. The Windows MHC2 profile has separate controls.

If the model no longer matches the display, remeasure it. A brightness or panel preset change may be invisible to Windows. A matching file cannot prove that the display has stayed calibrated. Stop live correction before changing drivers, enabling HDR, starting another calibration or testing a full-screen application.

## Rendering and limits

The renderer captures one monitor with Windows Graphics Capture, excludes its own window and uses Direct3D 11. It keeps the display resolution and phases the 64 × 64 threshold map in physical pixels. The shader uses the fitted table in the shadow range and leaves colors outside its supported envelope unchanged. There is no driver injection. Screen capture, protected video, remote sessions, HDR and exclusive presentation can affect visibility. If the desktop stops responding to an update, press Esc.

On recent high-refresh Windows builds it requests short capture intervals, reuses shader state and requests EcoQoS for its own worker. The renderer falls back to drawing the whole surface when region information or timing is unsuitable. It stops on capture or display failure.

On one 3200 × 2000, 165 Hz development machine, the energy-saving path submitted about 165 distinct frames/s and DXGI confirmed about 164/s on average across paired synthetic tests. Median source-to-DXGI timing was about 18 ms. This excludes panel response. Across 16 pairs of short windows the CPU package averaged 24.55 W with the previous path and 23.94 W with the candidate. Four pairs used more power. The counters include background work. These results do not establish a guaranteed energy saving or a sustained frame rate. Live processing can use substantial GPU time, particularly during full-screen motion.

## Verification

The optical result in the README comes from the V19 precursor. It is a comparison of measured RGB code errors relative to Gamma 2.2. The session's overall gray drift was approximately 0.217 code values RMS, above the 0.20 threshold. The result describes that measurement interval only. A session failing this check must not produce a saved model.

Automated tests cover sensor-model checks, optical visibility, motion sequence validation, per-pixel shader comparisons, profile storage and removal. To test the full workflow, measure a compatible display, save, stop, reopen without the phone, enable, stop and remove. Confirm that the original Windows color profile is unchanged. Repeat the optical measurements on another day before relying on a stored correction.

## 中文使用提示

在 Windows 11 x64 安装仓库指定的 .NET 10 SDK，按本页开头的两条命令发布并启动电脑端。V21 使用与 MHC2 相同的基线检查，还要求 8 位 SDR 输出。手机端协议未改动。

校色通过后由用户确认保存。模型按显示器保存在 `%LOCALAPPDATA%\SoftColorCalibrator\V21`。再次打开程序，选中同一台显示器即可启用。停止或关闭程序只撤下实时校色，移除模型会删除对应文件。程序不会设置开机自启，也不会把蓝噪声模型写入 Windows 默认配置。

实时渲染会使用显卡资源。当前模型主要校正暗部，无法保证全色域的准确性。窗口捕获异常时按 Esc 停止。亮度或显示器预设变化后应重新测量。首页的蓝噪声成绩来自开发机短时实测，跨日复测和公开版完整贴屏验证仍有待完成。
