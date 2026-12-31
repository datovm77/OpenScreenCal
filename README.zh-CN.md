<div align="center">

# OpenScreenCal

**Display calibration for everyone.**

Calibrate your monitor with your smartphone. No dedicated colorimeter required.

使用手机校准电脑显示器，无需购买专用校色仪。

[![GPL v3](https://img.shields.io/badge/license-GPL--3.0-476397)](LICENSE)
![Windows 11 x64](https://img.shields.io/badge/Windows_11-x64-0078D4)
![Android 9+](https://img.shields.io/badge/Android_9%2B-ARM64-228463)
[![Downloads](https://img.shields.io/badge/release-v1.0.0-476397)](https://github.com/datovm77/soft-color-calibrator/releases/tag/v1.0.0)

[English](README.md) · **简体中文**

[下载](#下载) · [校色效果](#校色效果) · [快速开始](#快速开始) · [工作原理](#工作原理) · [反馈问题](https://github.com/datovm77/soft-color-calibrator/issues)

</div>

如果显示器的深灰色偏红、偏绿，或者暗部层次分不清，OpenScreenCal 可以帮你测出偏差，分别调整红、绿、蓝三个通道。Android 手机用后置主摄测量屏幕实际发出的光，电脑根据这块屏幕的响应计算校正，再由手机复测。

在一套手机与显示器的开发实测中，**蓝噪声实时校色让 26 个暗部色块的相对误差降低了 90.4%**。[查看测试范围与限制](#校色效果)

![后置主摄对准圆心的摆位示意。V19 开发实测中，暗部相对误差从 1.090 降至 0.104。](docs/assets/calibration-zh.svg)

## 下载

**使用 V21 实时校色，请从 [main 分支构建 Windows 客户端](BUILD.md)**，手机安装下方 APK。已发布的 Windows EXE 是 v1.0.0，使用 MHC2 校色。仓库地址和下载文件沿用 Soft Color Calibrator 与 SoftCal Camera 的名称。

| 组件 | 要求 | 获取 |
|---|---|---|
| Windows · V21 源码 | Windows 11 x64、.NET 10 SDK | [构建说明](BUILD.md) |
| Windows · v1.0.0 | Windows 11 x64 | [下载 EXE](https://github.com/datovm77/soft-color-calibrator/releases/download/v1.0.0/SoftColorCalibrator-1.0.0-win-x64.exe) |
| Android · v1.0.0 | Android 9 及以上、ARM64、后摄支持 Camera2 手动曝光与 Bayer RAW | [下载 APK](https://github.com/datovm77/soft-color-calibrator/releases/download/v1.0.0/SoftCalCamera-1.0.0-android-arm64.apk) |

[文件校验码](https://github.com/datovm77/soft-color-calibrator/releases/download/v1.0.0/SHA256SUMS.txt) · [所有版本](https://github.com/datovm77/soft-color-calibrator/releases) · [更新日志](CHANGELOG.md) · [相机兼容性](CAMERA_COMPATIBILITY.md)

## 校色效果

以下数据表示相对于 Gamma 2.2 目标的 **RGB 色阶均方根误差（RMS）**，数值越低越好。每行都与同一轮校色前的读数比较。

| 开发实测 | 校色前 | 校色后 | 误差降低 |
|---|---:|---:|---:|
| 蓝噪声实时校色 · 11 个灰阶色块 | 1.052 | 0.072 | 93.2% |
| 蓝噪声实时校色 · 15 个混色色块 | 1.118 | 0.123 | 89.0% |
| **蓝噪声实时校色 · 全部 26 个色块** | **1.090** | **0.104** | **90.4%** |
| Windows MHC2 · V11 独立测试 | 1.007 | 0.386 | 61.7% |

前三行来自 V19 开发阶段，用同一部手机、同一块屏幕正反各测一次，26 个色块均有改善。同一轮测试中，灰阶漂移超出了长期稳定性阈值。V21 沿用这套校色模型，更新了桌面渲染方式。公开版从测量、保存到重新启用的完整流程仍待重新贴屏验证。

手机测量的是镜头覆盖区域的相对变化。这些数据只反映暗部测试范围，不能换算成专业色差 ΔE，也不能验证 D65 白点、全屏均匀度或整个色域的准确性。对印刷、摄影交付等颜色要求严格的工作，建议使用经过校准的专业仪器复核。

## 快速开始

1. **准备屏幕。** 使用支持 MHC2 的 SDR 显示器和显卡驱动，V21 还要求 8 位输出。关闭 HDR、自动颜色管理、夜间模式和厂商护眼功能，移除已有校正，保持显卡曲线为线性。固定亮度，让屏幕充分预热。
2. **手机扫电脑。** 两台设备连接同一可信局域网。在电脑上选择显示器，进入「Android 手机 · 开始校色」，用 SoftCal Camera 扫描电脑上的二维码。
3. **贴屏测量。** 按提示开始校色。将手机竖直放稳，**后置主摄对准屏幕圆心**，轻靠屏幕，不要用力按压。移开鼠标指针，在电脑上按 **空格键**。测量期间保持手机应用在前台，不要移动。按 **Esc** 可中止。
4. **保存校正。** 电脑计算校正后，手机会再次测量实际输出。验证通过后，按提示移开手机，确认是否保存并启用。

### 保存后怎么用？

| 操作 | V21 实时校色 | Windows MHC2 |
|---|---|---|
| 保存 | 在电脑上保存这块屏幕的校色模型 | 将通过复测的配置设为 Windows 用户默认配置 |
| 关闭电脑端 | 实时校色停止，模型保留 | 配置继续生效 |
| 下次使用 | 选择原显示器，点击「启用 V21」，无需再次连接手机 | Windows 加载配置 |
| 撤销 | 点击「停止」或按 Esc，模型保留。点击「移除模型」可删除 | 点击「移除」恢复之前的配置 |

V21 需要电脑端持续运行并占用部分 GPU 资源，不会自动随系统启动。请避免叠加两种校正。更改亮度、色域预设或显示模式后建议重新测量。部分游戏、受保护内容和独占全屏程序可能绕过桌面处理。

## 工作原理

```mermaid
flowchart LR
    A[电脑显示色块] --> B[后置主摄 RAW 测量]
    B --> C[计算 RGB 响应]
    C --> D[应用校正]
    D --> E[手机复测]
    E --> F{验证通过？}
    F -->|是| G[由用户确认保存]
    F -->|否| H[停止并保留原设置]
```

例如，某处暗灰的理想输出落在两个相邻色阶之间，V21 会按照固定的蓝噪声图案分配这两个值，让一小片区域的平均输出更接近目标。Windows 端通过 Windows Graphics Capture 和 Direct3D 11 在本机处理桌面。系统提供可靠的变化范围时，只重绘变化区域。

[实时校色与性能](docs/live-v21.md) · [校色算法](CALIBRATION.md) · [项目架构](ARCHITECTURE.md)

### 隐私与恢复

无需注册或云端计算。扫码和取景在手机本地完成，电脑接收测量统计。局域网传输**未加密**，请使用可信网络，勿分享配对二维码。桌面画面只在内存中处理。提交问题时，请勿公开原始测量记录、设备标识或本地校色文件。

如测量意外中断，请接回原显示器并重新打开电脑端，检查恢复记录。[配对说明](docs/phone-link.md) · [安全与隐私](SECURITY.md)

## 开发路线

- [x] 后置 RAW 测量、扫码配对与光学复测
- [x] Windows MHC2 校色、实时蓝噪声校色与按显示器保存模型
- [ ] 跨天复测已保存的模型，扩大手机和显卡驱动兼容性验证
- [ ] 降低持续运动画面的功耗，实测 240 Hz 显示器
- [ ] 使用专业仪器对照更多颜色和亮度范围

## 参与贡献

[提交问题](https://github.com/datovm77/soft-color-calibrator/issues)时，请注明系统版本、手机型号、显示器型号、驱动版本和复现步骤。欢迎分享更多设备的汇总结果和专业仪器的对照数据。[贡献指南](CONTRIBUTING.md) · [测试说明](TESTING.md) · [Pull Requests](https://github.com/datovm77/soft-color-calibrator/pulls)

## 致谢与许可

OpenScreenCal 基于 [Alexandre Willame 的 Soft Color Calibrator](https://github.com/alexandrewillame/soft-color-calibrator/tree/ca1338347627152d8b062245ef78d07988f7394f) 独立开发，保留上游提交历史和原作者署名。

Copyright © 2026 Alexandre Willame. 按 [GNU GPL v3](LICENSE) 发布，不提供任何担保。[第三方声明](THIRD_PARTY_NOTICES.md)
