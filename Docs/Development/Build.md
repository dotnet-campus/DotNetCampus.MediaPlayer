# 构建与测试

在 Windows 上安装 .NET 10 SDK，在解决方案目录执行 `dotnet build DotNetCampus.MediaPlayer.slnx`。SDK 按项目和配置将输出集中到 `artifacts/`。

`MediaFoundation` 独立于 WPF。`MediaFoundation.Wpf` 和 `WpfFFmpeg` 分别封装两种引擎，`Wpf` 引用两者。`AllInOneWpf` 直接编译各模块的 C# 和 WPF 页面，与模块化程序集互斥。`AllInOneWpf` 与 `WpfFFmpeg` 使用中央版本管理的 `FFmpeg.AutoGen` 托管绑定。FFmpeg 原生库由宿主部署。

`FFmpegDemo` 和 `WpfDemo` 在 NuGet 还原时自动下载匹配架构的 FFmpeg 7.1 共享库（AnyCPU 默认 x64），构建及发布时将 DLL 和许可证放入应用目录下的 `ffmpeg/`。`MediaFoundationDemo` 只使用系统播放器。

`Tests` 中的模块测试分别引用对应项目，`PlaybackTests` 单独引用 `AllInOneWpf`。本地测试素材放在 `Assets/Video`、`Assets/Audio` 和 `Assets/Subtitles`，新增文件由 Git 忽略。没有本地视频时跳过对应实播测试。

## 打包

`Lib` 中的产品库以 `net6.0-windows` 为目标，Demo 和测试使用 `net10.0-windows`。Release 构建后执行 `dotnet pack --configuration Release --no-build`，包输出到 `artifacts/package/release/`。推送 Tag 时，`DotNetCampus.TagToVersion` 设置 `Build/Version.props` 中的版本，工作流使用 `NugetKey` 和 `GITHUB_TOKEN` 分别发布到 NuGet.org 和 GitHub Packages。
