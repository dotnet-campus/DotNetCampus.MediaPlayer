# DotNetCampus.MediaPlayer

[![构建与测试](https://github.com/dotnet-campus/DotNetCampus.MediaPlayer/actions/workflows/DotNetCampus.MediaPlayerBuild.yml/badge.svg)](https://github.com/dotnet-campus/DotNetCampus.MediaPlayer/actions/workflows/DotNetCampus.MediaPlayerBuild.yml)

面向 Windows 的 .NET 音视频播放库（支持 .NET 6+）。可以直接用不依赖 UI 框架的 Media Foundation 播放会话，也可以在 WPF 里直接放播放器控件，支持 Media Foundation 和 FFmpeg 双引擎。

## 安装

按需要安装对应的 NuGet 包：

| 场景 | NuGet 包 |
| --- | --- |
| 自己管理窗口或 Direct3D 设备 | `DotNetCampus.MediaPlayer.MediaFoundation` |
| WPF 中只用系统 Media Foundation | `DotNetCampus.MediaPlayer.MediaFoundation.Wpf` |
| WPF 中只用 FFmpeg | `DotNetCampus.MediaPlayer.WpfFFmpeg` |
| WPF 中用双引擎统一控件 | `DotNetCampus.MediaPlayer.Wpf` |
| 双引擎单程序集版本 | `DotNetCampus.MediaPlayer.AllInOneWpf` |

## 用法

### WPF 控件

安装 `DotNetCampus.MediaPlayer.Wpf`，在 XAML 中加入 `MediaPlayerControl`：

```xml
<Window x:Class="MyApp.MainWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:media="clr-namespace:DotNetCampus.MediaPlayer.Wpf;assembly=DotNetCampus.MediaPlayer.Wpf"
        Loaded="OnWindowLoaded" Closed="OnWindowClosed">
    <media:MediaPlayerControl x:Name="Player" Engine="Automatic"
                              Opened="OnMediaOpened" Failed="OnMediaFailed" />
</Window>
```

> 如果用的是 `DotNetCampus.MediaPlayer.AllInOneWpf`，把上面 `xmlns:media` 里的 `assembly` 改成 `DotNetCampus.MediaPlayer.AllInOneWpf` 即可。

```csharp
private void OnWindowLoaded(object sender, RoutedEventArgs e) => Player.Open(@"D:\视频\示例.mp4");
private void OnMediaOpened(object? sender, EventArgs e) => Player.Play();
private void OnMediaFailed(object? sender, Exception error) => System.Diagnostics.Trace.TraceError(error.ToString());
private void OnWindowClosed(object? sender, EventArgs e) => Player.Dispose();
```

`Engine="Automatic"` 下默认先用 Media Foundation，遇到本地文件无法播放时会自动切到 FFmpeg。

用到 FFmpeg 时，需要随程序部署同架构的 FFmpeg 7.1 动态库，并在打开媒体前设置好 `FFmpeg.AutoGen.ffmpeg.RootPath`。

### 原生窗口

如果不用 WPF，可以只装 `DotNetCampus.MediaPlayer.MediaFoundation`，把窗口句柄 `hwnd` 和当前线程的 `SynchronizationContext` 传给 `MediaEngineSession`：

```csharp
var session = new DotNetCampus.MediaPlayer.MediaFoundation.MediaEngineSession(
    hwnd, SynchronizationContext.Current!);
session.Failed += (_, error) => System.Diagnostics.Trace.TraceError(error.ToString());
session.Opened += (_, _) => session.Play();
session.Open(@"D:\视频\示例.mp4");
```

窗口尺寸变化时调用 `session.Resize(width, height)`（传客户区物理像素），关闭窗口前记得 `Dispose()`。

## 贡献

欢迎提 [Issue](https://github.com/dotnet-campus/DotNetCampus.MediaPlayer/issues) 或 Pull Request。
