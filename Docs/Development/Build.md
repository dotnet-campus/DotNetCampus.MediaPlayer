# 构建与测试

在 Windows 上安装 .NET 10 SDK 后，于仓库根目录执行 `dotnet build DotNetCampus.MediaPlayer.slnx`，构建产物统一输出至 `artifacts/`。

- `MediaFoundation` 不依赖 WPF；`MediaFoundation.Wpf` 与 `WpfFFmpeg` 分别封装两种播放引擎，`Wpf` 同时引用两者。
- `AllInOneWpf` 直接合并编译上述全部模块的源码与 WPF 页面，与模块化程序集互斥。
- `AllInOneWpf` 与 `WpfFFmpeg` 仅引用 `FFmpeg.AutoGen` 托管绑定，FFmpeg 原生动态库由宿主应用部署。
- `FFmpegDemo` 与 `WpfDemo` 在 NuGet 还原时自动下载匹配架构的 FFmpeg 7.1 动态库（AnyCPU 默认按 x64 处理），构建和发布时将 DLL 与许可证复制到输出目录下的 `ffmpeg/`；`MediaFoundationDemo` 仅使用 Media Foundation，且由 `Directory.Build.targets` 在编译前禁止引入任何 FFmpeg 依赖。
- 本地测试素材放置在 `Assets/Video`、`Assets/Audio` 和 `Assets/Subtitles`（由 Git 忽略）；缺少本地素材时，对应的实播测试会自动跳过。

## 打包与发布

`Lib/` 下的产品库面向 `net6.0-windows`，示例与测试面向 `net10.0-windows`。Release 构建后执行 `dotnet pack --configuration Release --no-build`，NuGet 包输出至 `artifacts/package/release/`。

推送版本 Tag 时，工作流通过 `DotNetCampus.TagToVersion` 写入 `Build/Version.props` 中的版本号，并分别使用 `NugetKey` 和 `GITHUB_TOKEN` 发布到 NuGet.org 与 GitHub Packages。
