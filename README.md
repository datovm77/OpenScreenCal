# Soft Color Calibrator V1.0

用 Android 手机的后置主摄测量 Windows 显示器。电脑根据当前屏幕的响应计算 V11 校正曲线，用 Windows MHC2 临时加载，再由手机复测实际输出。通过验证后，你可以把校正保留为这台显示器的用户默认配置。

**本次只发布源码。** [构建两端应用](BUILD.md) · [相机要求](CAMERA_COMPATIBILITY.md) · [配对说明](docs/phone-link.md) · [测试范围](TESTING.md)

## 使用前确认

- Windows 11 x64，显卡驱动和显示器支持 MHC2。使用 SDR，关闭 HDR、自动颜色管理、夜间模式和厂商护眼功能。固定亮度并让屏幕预热。
- Android 9 或更新版本，后置相机支持 Camera2 手动曝光及 Bayer RAW。构建说明以 ARM64 为例。
- 手机和电脑接入同一个可信局域网。无需账号，手机本地扫码和取景，测量时传输统计数据。局域网连接未加密，请勿公开配对二维码。
- 保持显卡曲线线性，先移除已有的硬件校正。当前显示器或相机不满足要求时，程序会停止校色。

## 从扫码到应用

1. 电脑选择显示器，进入 Android 手机校色页。用手机上的 SoftCal Camera 扫描电脑二维码。
2. 点击「开始校色」，确认允许临时切换 Windows 颜色配置。手机竖放在屏幕中央，后置主摄对准圆心，轻靠放稳，按电脑空格键。
3. 测量期间保持手机前台和位置不变，将鼠标移出色块。按 Esc 可取消。测量结束后，程序先撤回临时配置。
4. 只有复测和恢复检查都通过，程序才会询问是否保留。确认后，Windows 会为当前用户和所选显示器应用配置。可在 Windows 校色页面点击「移除」恢复。

## 结果与限制

目标固定为 Gamma 2.2。V10 应用内图案用于检查测量和拟合。V11 根据现场读数处理逐通道量化，最终只用 MHC2 和纯色色块验证桌面输出。用户无需在多种算法之间选择。

**开发版已在真机上用后置 RAW 复测 V11 + MHC2 的 Windows 桌面输出。** 平均误差下降，但部分颜色退步超限，因此未通过保留条件。公开版已合并为单一入口，尚未在真机上完成从新入口到长期安装、重启和移除的全流程验收。显示器预设、亮度或系统颜色模式变化后需要重新测量。应用内图案成绩不能代表整个 Windows 桌面，程序也无法保证所有游戏、HDR 或独占全屏路径使用相同校正。

测量只反映镜头所在区域的相对变化，无法凭普通手机确定绝对色差 ΔE、D65 白点或全屏均匀性。报告保存在本机 %LOCALAPPDATA%\SoftColorCalibrator\reports。异常中断后请重新连接原显示器并启动程序检查恢复记录。

[校色算法](CALIBRATION.md) · [Windows 输出路径](docs/windows-v10.md) · [架构](ARCHITECTURE.md) · [隐私](docs/privacy.html) · [贡献指南](CONTRIBUTING.md) · [修改记录](CHANGELOG.md)

## English

An independent Android and Windows edition of Soft Color Calibrator. Build both apps from source, scan the PC's QR code, then align the rear camera with the target. A manual RAW camera and a Windows 11 SDR display with MHC2 support are required. The app restores the original settings after measurement and offers to keep only a verified result. Accuracy varies by device.

## 上游与许可

基于 [Alexandre Willame 的 Soft Color Calibrator](https://github.com/alexandrewillame/soft-color-calibrator/tree/ca1338347627152d8b062245ef78d07988f7394f) 独立开发，保留上游提交历史。

Copyright © 2026 Alexandre Willame. Modified 2026-12-31 for this independent edition. Distributed under the [GNU General Public License v3](LICENSE), without warranty. [Third-party notices](THIRD_PARTY_NOTICES.md).
