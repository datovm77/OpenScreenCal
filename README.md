<div align="center">

# OpenScreenCal

**Display calibration for everyone.**

Calibrate your monitor with your smartphone. No dedicated colorimeter required.

使用手机校准电脑显示器，无需购买专用校色仪。

[![GPL v3](https://img.shields.io/badge/license-GPL--3.0-476397)](LICENSE)
![Windows 11 x64](https://img.shields.io/badge/Windows_11-x64-0078D4)
![Android 9+](https://img.shields.io/badge/Android_9%2B-ARM64-228463)
[![Downloads](https://img.shields.io/badge/release-v1.0.0-476397)](https://github.com/datovm77/soft-color-calibrator/releases/tag/v1.0.0)

**English** · [简体中文](README.zh-CN.md)

[Download](#download) · [Results](#results) · [Quick start](#quick-start) · [How it works](#how-it-works) · [Issues](https://github.com/datovm77/soft-color-calibrator/issues)

</div>

If dark grays on your monitor look tinted or shadows lose detail, OpenScreenCal can measure how your screen responds and adjust the red, green and blue channels. Your Android phone reads the light coming from the screen. Your PC computes the correction and the phone checks the result.

**In one development test, live blue-noise correction reduced relative error by 90.4% across 26 dark patches.** The [results](#results) explain what the phone can measure.

![Align the rear lens with the target. In the V19 test, relative error fell from 1.090 to 0.104.](docs/assets/calibration.svg)

## Download

**For V21 live correction, [build the Windows app from main](BUILD.md)** and install the Android app below. The Windows EXE in the latest release uses the earlier MHC2 workflow. The repository and download filenames still use Soft Color Calibrator and SoftCal Camera.

| Component | Requirements | Get it |
|---|---|---|
| Windows · V21 source | Windows 11 x64, .NET 10 SDK | [Build instructions](BUILD.md) |
| Windows · v1.0.0 | Windows 11 x64 | [Download EXE](https://github.com/datovm77/soft-color-calibrator/releases/download/v1.0.0/SoftColorCalibrator-1.0.0-win-x64.exe) |
| Android · v1.0.0 | Android 9+, ARM64, rear Camera2 RAW and manual exposure | [Download APK](https://github.com/datovm77/soft-color-calibrator/releases/download/v1.0.0/SoftCalCamera-1.0.0-android-arm64.apk) |

[Checksums](https://github.com/datovm77/soft-color-calibrator/releases/download/v1.0.0/SHA256SUMS.txt) · [All releases](https://github.com/datovm77/soft-color-calibrator/releases) · [Changelog](CHANGELOG.md) · [Camera compatibility](CAMERA_COMPATIBILITY.md)

## Results

The comparison uses **root mean square error in RGB code values** relative to a Gamma 2.2 target. Lower is better. Each row compares measured screen output with its own baseline.

| Development test | Before | After | Reduction |
|---|---:|---:|---:|
| Blue-noise overlay · 11 grays | 1.052 | 0.072 | 93.2% |
| Blue-noise overlay · 15 mixed colors | 1.118 | 0.123 | 89.0% |
| **Blue-noise overlay · all 26 patches** | **1.090** | **0.104** | **90.4%** |
| Windows MHC2 · separate V11 test | 1.007 | 0.386 | 61.7% |

The first three rows come from two passes on **one phone and one display** during V19 development. All 26 patches improved. The same session showed drift beyond the long-term stability limit. V21 uses the same correction model with a revised renderer. Its public save and reload workflow still needs an end-to-end optical retest.

The phone measures a small area under its lens. These numbers describe shadow response. They cannot establish absolute color difference (ΔE), a D65 white point, whole-screen uniformity or accuracy across the full gamut. For color-critical work, verify the display with a calibrated instrument.

## Quick start

1. **Prepare the display.** Use an MHC2-capable SDR display with linear GPU curves. V21 also requires 8-bit output. Turn off HDR, automatic color management, Night light and vendor eye-care modes. Remove active calibration, choose a fixed brightness and let the screen warm up.
2. **Pair on your local network.** Select the display on your PC and open **Android · calibrate**. Scan the computer's QR code with SoftCal Camera. Keep the phone app in the foreground.
3. **Position the phone.** Start calibration and follow the prompt. Stand the phone upright with its **main rear lens** centered on the target. Leave it resting gently against the screen. Move the pointer away and press **Space** on the PC. Keep the phone still throughout the test. **Esc** cancels.
4. **Review the result.** The PC measures the response and checks the correction with the phone. If the checks pass, move the phone away and confirm whether to save and enable the model.

### What gets saved?

| Action | V21 live correction | Windows MHC2 |
|---|---|---|
| Save | Saves a model for this display on the PC | Keeps a verified Windows user profile |
| Close the PC app | Stops live processing and keeps the model | The profile stays active |
| Use again | Select the same display and click **Enable V21**. The phone can stay disconnected. | Windows loads the profile |
| Undo | **Stop** or **Esc** pauses the effect. **Remove model** deletes the saved model. | **Remove** restores the previous profile |

V21 uses the GPU while active. Keep OpenScreenCal open. It does not start at login. Avoid stacking the two corrections. Measure again after changing brightness, gamut preset or viewing mode. Hardware and driver support vary. Some games, protected content and exclusive fullscreen apps can bypass desktop processing.

## How it works

```mermaid
flowchart LR
    A[PC displays patches] --> B[Rear camera measures RAW]
    B --> C[Fit RGB response]
    C --> D[Render correction]
    D --> E[Phone rechecks output]
    E --> F{Checks pass?}
    F -->|Yes| G[Offer to save]
    F -->|No| H[Stop and keep prior settings]
```

V21 mixes neighboring output levels in a fixed blue-noise pattern to approximate fractional levels in shadows. It uses Windows Graphics Capture and Direct3D 11 to process the desktop locally. It redraws only the changed area when reliable region information is available. [Implementation and performance](docs/live-v21.md) · [Calibration](CALIBRATION.md) · [Architecture](ARCHITECTURE.md)

### Privacy and recovery

No account or cloud service is required. QR scanning and camera preview stay on the phone. The PC receives measurement statistics over an **unencrypted** local connection. Use a trusted network and keep pairing codes private. Desktop frames are processed in memory. Keep reports, device identifiers and saved calibration files out of public issues.

If measurement is interrupted, reconnect the original display and reopen the PC app to check its recovery record. [Pairing](docs/phone-link.md) · [Security](SECURITY.md)

## Roadmap

- [x] Rear RAW measurement, QR pairing and optical verification
- [x] Windows MHC2 and live blue-noise rendering with per-display model storage
- [ ] Verify persisted models across days, phones and display drivers
- [ ] Reduce energy use during continuous motion and test physical 240 Hz displays
- [ ] Compare a wider range of colors against reference instruments

## Contribute

[Report a problem](https://github.com/datovm77/soft-color-calibrator/issues) with the OS versions, phone and panel models, driver version and steps to reproduce. Measurements from additional devices and reference instruments are particularly useful. [Contributing](CONTRIBUTING.md) · [Tests](TESTING.md) · [Pull requests](https://github.com/datovm77/soft-color-calibrator/pulls)

## Credits and license

OpenScreenCal is an independent continuation of [Alexandre Willame’s Soft Color Calibrator](https://github.com/alexandrewillame/soft-color-calibrator/tree/ca1338347627152d8b062245ef78d07988f7394f). It retains the upstream commit history and attribution.

Copyright © 2026 Alexandre Willame. Distributed under the [GNU GPL v3](LICENSE), without warranty. [Third-party notices](THIRD_PARTY_NOTICES.md)
