# 构建、测试与打包

## 构建

需要 .NET 10 SDK，构建产物统一输出在 `artifacts/`。

- `AllInOneWpf` 直接合并编译其余库项目的源码和 XAML，和模块化引用二选一。
- `Directory.Build.targets` 会在编译前检查 `MediaFoundation` 相关项目，防止误引入 FFmpeg 依赖。
- `WpfFFmpeg` 和 `AllInOneWpf` 只带 `FFmpeg.AutoGen` 托管绑定，不打包原生库。`FFmpegDemo`、`WpfDemo` 及相关测试通过 `Demo/Shared/FFmpegNative.targets` 在还原时自动拉取 FFmpeg 7.1 动态库（AnyCPU 默认用 x64），并复制到输出目录的 `ffmpeg/`。

## 测试

本地测试素材放进 `Assets/Video`、`Assets/Audio` 和 `Assets/Subtitles`（Git 忽略）。没有本地素材时，依赖真实文件的实播测试会自动跳过。

## 打包与发布

`Lib/` 下的库目标框架为 `net6.0-windows`，Demo 和测试为 `net10.0-windows`。

```powershell
dotnet build DotNetCampus.MediaPlayer.slnx -c Release
dotnet pack DotNetCampus.MediaPlayer.slnx -c Release --no-build
```

产物在 `artifacts/package/release/`。推送版本 Tag 后，工作流会自动通过 `DotNetCampus.TagToVersion` 写入 `Build/Version.props` 中的版本号，并发布到 NuGet.org（`NugetKey`）和 GitHub Packages（`GITHUB_TOKEN`）。
