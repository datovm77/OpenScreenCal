# 软件架构

## V21 实时校色

[BlueTrial](src/SoftCal.App/Services/BlueTrial.cs) 复用后置 RAW 测量，比较应用内色块和桌面覆盖层。[BlueProfile](src/SoftCal.App/Services/BlueProfile.cs) 保存通过复测的模型。[MainWindow.Blue](src/SoftCal.App/MainWindow.Blue.cs) 管理显示器核对、加载、停止和移除。实时画面经 [Glass18](src/SoftCal.Windows/Patches/Glass18.cs) 在本机处理。[完整说明](docs/live-v21.md)

## V1.0 工作流

Windows 桌面程序通过局域网连接 Android 后置相机。两个应用共用 Remote 和 Languages。手机工程独立构建。

| 模块 | 执行路径 |
| --- | --- |
| SoftCal.Phone | MainActivity 管理权限、前后台、镜头、亮度、二维码、网络。PhoneCamera 使用独立 HandlerThread、ImageReader、请求标签和 CaptureResult。Network 负责 NSD、多播和地址。 |
| Remote | PhoneServer / PhoneClient、LinkChannel、Pairing、ClockSync 和 JSON 源生成。RawStatistics 与 Yuv420Statistics 分开处理。 |
| Instruments.Phone | PhoneFinder 浏览 DNS-SD。PhoneInstrument 映射时钟和控制回读，向 Core 提供统计流。 |
| Instruments.Webcam / Simulated | Media Foundation、UVC 和恢复器。模拟屏及相机用于测试或显式演示，不回填真实会话。 |
| Core | MeasurementRig 控制换块、曝光代次、延迟与采样。QuickPlan 驱动 NullMatcher 和 MidpointTree。Analysis 汇总报告。Calibration 负责求解及择优。Advisor 负责硬件调节和参考白匹配。Color / ToneCurves 提供颜色数学。 |
| Windows | EDID 和 DisplayConfig、DXGI / D3D11 色块与遮挡监测、GDI ramp、DDC、颜色配置、夜间模式、Guardian 与 StateJournal。 |
| Icc | CalibrationProfile 组装矩阵、TRC 和 vcgt 或 MHC2。IccWriter 写标签和配置，IccReader 回读。TRC 描述校正后响应，色度依赖 EDID，缺省采用 sRGB 假设。 |
| App | WPF 分部窗口驱动 MeasurementSession。ContactGuide 在呈现线程绘制提示。CalibrationInstaller 按显示器保存关联及原 ramp，CalibrationLoaderProcess 在常规 vcgt 模式维持曲线。 |
| tools / tests | FeasibilityHarness、ICC 校验脚本、8 套测试与崩溃恢复宿主。 |


## Windows 校色流程

DesktopInvite 生成短期邀请。手机本地扫码后通过 DNS-SD 广播本次服务，电脑主动连接。连接过程不调用电脑摄像头。

1. MainWindow.Mhc 检查相机、显示器和当前配置，取得用户对临时切换配置的确认。
2. MeasurementSession 锁定相机并启动呈现器。RelativeTrial 预热、拟合原色并验证独立目标。
3. V11Solver 用现场数据求出初始表。MhcSession 比较局部补偿候选。MhcTrial 写入和撤回临时配置，StateJournal 和 Guardian 支持异常恢复。
4. 试测通过并撤回后，程序才提供保留选项。CalibrationInstaller 记录原设置并安装已验证配置。移除时检查恢复情况。

旧版的加载器及显卡曲线支持保留用于读取、移除旧安装及测试。新手机校色统一使用 MHC2。
