# Windows 构建

项目基线使用 .NET SDK 10.0.401，global.json 选用 Microsoft.Testing.Platform。Android 需要 .NET Android workload、本机 JDK 21、Android SDK platform 36、build-tools 36.0.0。使用 PowerShell 7，从仓库根目录执行。首次还原依赖需要联网；校色过程不需要互联网。

源码仓库不包含 SDK、签名私钥或 NuGet 缓存。全新环境可安装对应 SDK 后执行 dotnet workload install android。确保 ANDROID_HOME 指向已接受许可并安装好的 SDK，JAVA_HOME 指向 JDK 根目录。

~~~powershell
if (Test-Path ./out/dotnet/dotnet.exe) {
  $env:DOTNET_ROOT = "$PWD\out\dotnet"
  $env:Path = "$env:DOTNET_ROOT;$env:Path"
  $env:DOTNET_CLI_HOME = "$PWD\out\home"
  $env:NUGET_PACKAGES = "$PWD\out\packages"
  $env:ANDROID_HOME = "$PWD\out\android"
  $env:ANDROID_USER_HOME = "$PWD\out\androiduser"
}
dotnet build SoftColorCalibrator.slnx -c Release
dotnet test --solution SoftColorCalibrator.slnx -c Release --no-build
dotnet publish src/SoftCal.App/SoftCal.App.csproj -c Release -r win-x64 --self-contained true -o "dist/Soft Color Calibrator"
dotnet build src/SoftCal.Phone/SoftCal.Phone.csproj -c Release -p:RuntimeIdentifier=android-arm64 -p:AndroidPackageFormats=apk -p:RunAOTCompilation=false "-p:AndroidSdkDirectory=$env:ANDROID_HOME" "-p:JavaSdkDirectory=$($env:JAVA_HOME.TrimEnd('\'))" "-p:SoftCalPhoneBuild=$PWD\out\phone/"
New-Item -ItemType Directory -Force -Path dist | Out-Null
$apk = "out/phone/bin/Release/net10.0-android/android-arm64/com.softcal.app-Signed.apk"
java -jar "$env:ANDROID_HOME/build-tools/36.0.0/lib/apksigner.jar" verify --verbose $apk
Copy-Item $apk dist/SoftCalCamera-1.0-arm64.apk
~~~

Windows 运行 dist/Soft Color Calibrator/SoftColorCalibrator.exe，保留整个目录。发布包需附 LICENSE、第三方声明和对应源码。优先使用上列显式命令。原 build.bat 仍沿用上游专用 %USERPROFILE%\Android 布局并生成自有密钥，不是这次构建所用的命令。未配置私有签名时 APK 使用开发证书。与其他签名的同包名应用不能覆盖安装。不要发布调试证书版本或提交密钥。

Android 工程独立于 slnx。若更换 ABI，请相应调整 RuntimeIdentifier、输出目录及签名验证。其他 ABI 尚未验证。

[Windows 自动构建示例](docs/windows-ci.yml.example) 包含与本地构建对应的命令。本仓库当前未启用该工作流。
