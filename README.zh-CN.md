[English](README.md) / **简体中文**

# Soft Color Calibrator V1.0

**用一部 Android 手机，改善电脑屏幕暗部偏色和灰阶不准的问题。** 电脑依次显示不同深浅的灰色和彩色色块，手机后置主摄贴近屏幕测量。电脑根据读数调整红、绿、蓝三条曲线，再让手机复测。你可以把验证过的校正保留到 Windows 桌面。

在一套手机与显示器的开发测试中，V11 + Windows MHC2 让 **26 个暗灰和混色色块的相对误差降低了约 62%**，从 1.007 降至 0.386。这里比较的是相对 Gamma 2.2 目标的色阶均方根误差（RMS），不代表全屏精度或专业色差 ΔE。实际效果取决于手机、显示器和显卡驱动。

[下载 Windows 11 x64 版（EXE）](https://github.com/datovm77/soft-color-calibrator/releases/download/v1.0.0/SoftColorCalibrator-1.0.0-win-x64.exe)　·　[下载 Android ARM64 版（APK）](https://github.com/datovm77/soft-color-calibrator/releases/download/v1.0.0/SoftCalCamera-1.0.0-android-arm64.apk)

[版本说明与校验值](https://github.com/datovm77/soft-color-calibrator/releases/tag/v1.0.0) · [相机要求](CAMERA_COMPATIBILITY.md) · [配对说明](docs/phone-link.md) · [构建说明](BUILD.md) · [测试范围](TESTING.md)

## 使用前确认

- Windows 11 x64，显卡驱动和显示器支持 MHC2。使用 SDR，关闭 HDR、自动颜色管理、夜间模式和厂商护眼功能。固定亮度并让屏幕预热。
- Android 9 或更新版本，后置相机支持 Camera2 手动曝光及 Bayer RAW。构建说明以 ARM64 为例。
- 手机和电脑接入同一个可信局域网。无需账号，手机本地扫码和取景，测量时传输统计数据。局域网连接未加密，请勿公开配对二维码。
- 保持显卡曲线线性，先移除已有的硬件校正。当前显示器或相机不满足要求时，程序会停止校色。

## 从扫码到应用

1. 电脑运行 EXE，手机安装 APK。电脑选择显示器，进入 Android 手机校色页。用手机上的 SoftCal Camera 扫描电脑二维码。
2. 点击「开始校色」，确认允许临时切换 Windows 颜色配置。手机竖放在屏幕中央，后置主摄对准圆心，轻靠放稳，按电脑空格键。
3. 测量期间保持手机前台和位置不变，将鼠标移出色块。按 Esc 可取消。测量结束后，程序先撤回临时配置。
4. 只有复测和恢复检查都通过，程序才会询问是否保留。确认后，Windows 会为当前用户和所选显示器应用配置。可在 Windows 校色页面点击「移除」恢复。

## 结果与限制

目标固定为 Gamma 2.2。V10 应用内图案用于检查测量和拟合。V11 根据现场读数处理逐通道量化，最终只用 MHC2 和纯色色块验证桌面输出。用户无需在多种算法之间选择。

显示器预设、亮度或系统颜色模式变化后需要重新测量。应用内图案成绩不能代表整个 Windows 桌面，程序也无法保证所有游戏、HDR 或独占全屏路径使用相同校正。

测量只反映镜头所在区域的相对变化，无法凭普通手机确定绝对色差 ΔE、D65 白点或全屏均匀性。报告保存在本机 %LOCALAPPDATA%\SoftColorCalibrator\reports。异常中断后请重新连接原显示器并启动程序检查恢复记录。

[校色算法](CALIBRATION.md) · [Windows 输出路径](docs/windows-v10.md) · [架构](ARCHITECTURE.md) · [隐私](docs/privacy.html) · [贡献指南](CONTRIBUTING.md) · [修改记录](CHANGELOG.md)

## English

An independent Android and Windows edition of Soft Color Calibrator. Download both apps from [Releases](https://github.com/datovm77/soft-color-calibrator/releases/latest), scan the PC's QR code, then align the rear camera with the target. A manual RAW camera and a Windows 11 SDR display with MHC2 support are required. The app restores the original settings after measurement and offers to keep only a verified result. Accuracy varies by device.

## 上游与许可

基于 [Alexandre Willame 的 Soft Color Calibrator](https://github.com/alexandrewillame/soft-color-calibrator/tree/ca1338347627152d8b062245ef78d07988f7394f) 独立开发，保留上游提交历史。

Copyright © 2026 Alexandre Willame. Modified 2026-12-31 for this independent edition. Distributed under the [GNU General Public License v3](LICENSE), without warranty. [Third-party notices](THIRD_PARTY_NOTICES.md).
