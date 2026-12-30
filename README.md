**English** / [简体中文](README.zh-CN.md)

# Soft Color Calibrator V1.0

**Use an Android phone to reduce color casts in shadows and improve grayscale accuracy on your PC.** Your PC displays gray and colored patches at different brightness levels. Hold the phone’s main rear camera against the screen to measure them. The PC adjusts the red, green, and blue curves, then uses the phone to check the result. You can keep the verified correction on your Windows desktop.

In a development test with one phone and one display, V11 with Windows MHC2 **reduced relative error by about 62% across 26 dark gray and mixed-color patches**, from 1.007 to 0.386. This is the root mean square (RMS) error in code values relative to a Gamma 2.2 target. It measures neither whole-screen accuracy nor color difference in ΔE. Results vary with the phone, display, and graphics driver.

[Download for Windows 11 x64 (EXE)](https://github.com/datovm77/soft-color-calibrator/releases/download/v1.0.0/SoftColorCalibrator-1.0.0-win-x64.exe) · [Download for Android ARM64 (APK)](https://github.com/datovm77/soft-color-calibrator/releases/download/v1.0.0/SoftCalCamera-1.0.0-android-arm64.apk)

[Release notes and checksums](https://github.com/datovm77/soft-color-calibrator/releases/tag/v1.0.0) · [Latest release](https://github.com/datovm77/soft-color-calibrator/releases/latest) · [Camera requirements](CAMERA_COMPATIBILITY.md) · [Pairing](docs/phone-link.md) · [Build instructions](BUILD.md) · [Test coverage](TESTING.md)

## Before you start

- Use Windows 11 x64 with a display and graphics driver that support MHC2. Use SDR and turn off HDR, automatic color management, Night light, and any manufacturer eye-care modes. Set a fixed brightness and let the display warm up.
- Use Android 9 or later with a rear camera that supports manual exposure and Bayer RAW through Camera2. The build instructions use ARM64 as the example.
- Connect both devices to the same trusted local network. No account is required. QR scanning and the camera preview run on the phone. The phone sends measurement statistics over an unencrypted connection. Keep the pairing QR code private.
- Keep the GPU curves linear and remove any existing hardware calibration first. The app stops calibration if the display or camera fails the requirements.

## Pair, measure, and apply

1. Run the EXE on your PC and install the APK on your phone. On the PC, choose the display and open the Android phone calibration page. Use SoftCal Camera on the phone to scan the QR code on the PC.
2. Select **Calibrate** and allow the app to switch Windows color profiles temporarily. Stand the phone upright at the center of the screen. Align the main rear camera with the center of the circle, rest the phone gently against the display, and press **Space** on your PC.
3. Keep SoftCal Camera in the foreground, hold the phone still, and move the pointer outside the patch. Press **Esc** to cancel. Once measurement ends, the app restores your original profile.
4. The app offers to keep the correction only if both the repeat measurement and the restoration check pass. If you confirm, Windows applies the profile to the selected display for your user account. To undo it, select **Remove** on the Windows calibration page.

## Results and limitations

The target is fixed at Gamma 2.2. V10 uses in-app patterns to check the measurements and curve fit. V11 uses live readings to account for quantization in each channel. The final desktop check uses only MHC2 and solid-color patches. You do not need to choose an algorithm.

Measure again after changing the display preset, brightness, or system color mode. Results from in-app patterns do not describe the entire Windows desktop. Games, HDR, and exclusive full-screen modes may handle the correction differently.

The phone measures relative changes only in the area under the lens. A consumer phone alone cannot establish absolute color accuracy in ΔE, verify a D65 white point, or measure whole-screen uniformity. Reports stay on your PC in `%LOCALAPPDATA%\SoftColorCalibrator\reports`. If calibration is interrupted unexpectedly, reconnect the original display and reopen the app to check the recovery record.

[Calibration algorithm](CALIBRATION.md) · [Windows output path](docs/windows-v10.md) · [Architecture](ARCHITECTURE.md) · [Privacy](docs/privacy.html) · [Contributing](CONTRIBUTING.md) · [Changelog](CHANGELOG.md)

## Upstream and license

This independent Android and Windows edition builds on [Alexandre Willame’s Soft Color Calibrator](https://github.com/alexandrewillame/soft-color-calibrator/tree/ca1338347627152d8b062245ef78d07988f7394f) and preserves the upstream commit history.

Copyright © 2026 Alexandre Willame. Modified 2026-12-31 for this independent edition. Distributed under the [GNU General Public License v3](LICENSE), without warranty. [Third-party notices](THIRD_PARTY_NOTICES.md).
