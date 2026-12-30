# V11 与 Windows 桌面

V10 只负责拟合和应用内参考测量。V11 生成用于 MHC2 的校正曲线。新手机校色仅提供这一条输出路径，要求关闭自动颜色管理和 HDR。下列其他开源项目仅供研究参考。

## 系统颜色管理

[微软的 Windows 显示硬件校准说明](https://learn.microsoft.com/en-us/windows/win32/wcs/display-calibration-mhc)介绍了 MHC2。先按显示器查询 ColorProfileGetDeviceCapabilities。支持该管线时，Windows 可以加载设为默认的 MHC2 显示器 ICC。它允许 XYZ 线性变换及每通道一维调整曲线，支持最多 4096 个表项，系统会按硬件能力插值。配置需要有效的显示器色度和亮度数据，手机相对读数不能充当标准亮度仪。

本项目 [HardwareCalibration](../src/SoftCal.Icc/HardwareCalibration.cs) 和 [IccWriter](../src/SoftCal.Icc/IccWriter.cs) 已支持 MHC2。现有写入器每通道保存 256 个位置的高精度值，按 8 位输入直接采样。单纯扩展成 4096 个插值位置不会增加新测量信息。MHC2 和 vcgt 分开生成，勿叠加。

[Windows 应用自动颜色管理](https://support.microsoft.com/en-us/windows/hardware/display-graphics/change-display-brightness-and-color-in-windows)处理应用色彩空间及系统颜色输出，支持的设备上可用抖动改善渐变。这个开关无法指定一个随像素位置和其他通道变化的 V10 图案。更改开关后必须重新测基线。[高级颜色与 ICC](https://learn.microsoft.com/en-us/windows/win32/wcs/advanced-color-icc-profiles)还会影响旧应用获取的配置文件。

[微软对 SetDeviceGammaRamp 的限制说明](https://learn.microsoft.com/windows/win32/api/wingdi/nf-wingdi-setdevicegammaramp)提到返回成功仍可能未应用，也可能被覆盖。临时试验保留原始设置、回读和光学复测。不能用 GDI 的成功返回值判断 MHC2 是否生效。

## 开源参考

| 项目 | 可借鉴的设计 | 适用限制 |
| --- | --- | --- |
| [MHC2Gen](https://github.com/dantmnf/MHC2) | 从已有配置构造 MHC2，区分 SDR、自动颜色管理路径 | 实验工具，仍须核实设备、默认关联与数据来源 |
| [DisplayCAL](https://displaycal.net/) | 区分校准、特性描述和验证 | 绝对测量需要参考仪器 |
| [novideo_srgb](https://github.com/ledoge/novideo_srgb) | 分通道曲线、矩阵和驱动抖动 | NVIDIA 输出路径，不能替代 Intel 内屏控制 |
| [ColorControl](https://github.com/Maassoft/ColorControl) | 显示器配置与位深、驱动选项管理 | 按厂商和驱动能力选择 |
| [dwm_lut](https://github.com/ledoge/dwm_lut) | 比较三维查找表与空间抖动覆盖范围 | 依赖桌面合成器，独占全屏存在覆盖限制，V1.0 不采用 |

## 为什么三条曲线无法表达整个 V10

例如同一个红码 41 在灰色 (41,41,41) 和高绿蓝背景 (41,128,128) 中，V10 可下发不同的红色调整量。一维红色查表对这两个位置只能取同一个值。4×4 图案还取决于像素坐标。投影至桌面时保留中性轴平均指令，不承诺跨背景或空间效果相等。

[RelativeRgb](../src/SoftCal.Core/Calibration/RelativeRgb.cs) 根据当前设备的 17 档灰测量重新求解。[RelativeTrial](../src/SoftCal.App/Services/RelativeTrial.cs) 测试原屏、软件色块和真实加载的一维曲线，设置逐通道退步保护。没有用开发机某一轮的数值替代用户的现场参数。

## 临时配置与保留

试测时不叠加其他显卡曲线。[MhcTrial](../src/SoftCal.App/Services/MhcTrial.cs) 生成带有唯一文件名的临时 ICC，写入后检查硬件标签、校正表及默认关联。复测只显示纯色色块。恢复前按文件名及摘要核对临时配置。若测试被中断，请保留原显示器连接，并重新启动程序检查恢复状态。

复测通过后，原设置先恢复。用户确认保留时，程序使用验证过的配置内容另建 Windows 默认配置并回读。请勿手动安装日志目录中的任何试测文件。变更亮度、显示模式或系统颜色管理以后，原来的结论可能不再成立。
