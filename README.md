# DotNetCampus.MediaPlayer

[![构建与测试](https://github.com/dotnet-campus/DotNetCampus.MediaPlayer/actions/workflows/DotNetCampus.MediaPlayerBuild.yml/badge.svg)](https://github.com/dotnet-campus/DotNetCampus.MediaPlayer/actions/workflows/DotNetCampus.MediaPlayerBuild.yml)

DotNetCampus.MediaPlayer 是一个面向 Windows 应用的 .NET 音视频播放库。你可以直接使用不依赖 UI 框架的 Media Foundation 播放会话，也可以在 WPF 中使用现成的播放器控件；统一播放器控件同时支持 Media Foundation 和 FFmpeg 两种播放引擎。

## 用法

在面向 .NET 6 至 .NET 10 的 Windows 项目中，按需通过 NuGet 安装对应的包：

| 使用场景 | NuGet 包 |
| --- | --- |
| 自行管理窗口或 Direct3D 设备 | `DotNetCampus.MediaPlayer.MediaFoundation` |
| 在 WPF 中使用系统 Media Foundation | `DotNetCampus.MediaPlayer.MediaFoundation.Wpf` |
| 在 WPF 中使用 FFmpeg | `DotNetCampus.MediaPlayer.WpfFFmpeg` |
| 在 WPF 中使用双引擎统一播放器控件 | `DotNetCampus.MediaPlayer.Wpf` |
| 将双引擎播放器代码合并为一个程序集 | `DotNetCampus.MediaPlayer.AllInOneWpf` |

### 使用原生窗口

安装 `DotNetCampus.MediaPlayer.MediaFoundation`。在带消息循环的 STA 线程上，将窗口句柄 `hwnd` 和当前线程的同步上下文传入 `MediaEngineSession`：

```csharp
var session = new DotNetCampus.MediaPlayer.MediaFoundation.MediaEngineSession(
    hwnd, SynchronizationContext.Current!);
session.Failed += (_, error) => System.Diagnostics.Trace.TraceError(error.ToString());
session.Opened += (_, _) => session.Play();
session.Open(@"D:\视频\示例.mp4");
```

窗口尺寸变化时调用 `session.Resize(width, height)`，传入客户区的物理像素尺寸。每个会话只用于打开一个媒体文件，销毁窗口前需要在创建该会话的线程上调用 `session.Dispose()`。

### 使用 WPF 控件

安装 `DotNetCampus.MediaPlayer.Wpf`，在 `MainWindow.xaml` 中声明播放器：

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

如果改用 `DotNetCampus.MediaPlayer.AllInOneWpf`，只需将 `xmlns:media` 中的 `assembly` 改为 `DotNetCampus.MediaPlayer.AllInOneWpf`，保留原来的 `clr-namespace`。

在 `MainWindow.xaml.cs` 中处理事件，窗口加载后打开文件，媒体就绪后开始播放：

```csharp
private void OnWindowLoaded(object sender, RoutedEventArgs e) => Player.Open(@"D:\视频\示例.mp4");
private void OnMediaOpened(object? sender, EventArgs e) => Player.Play();
private void OnMediaFailed(object? sender, Exception error) => System.Diagnostics.Trace.TraceError(error.ToString());
private void OnWindowClosed(object? sender, EventArgs e) => Player.Dispose();
```

控制播放时，`Pause()` 会保留当前播放位置，`Stop()` 会回到起点，`Close()` 会关闭当前媒体。自动模式下默认优先使用 Media Foundation，遇到系统无法播放的本地媒体时会自动回退到 FFmpeg。若需要使用 FFmpeg，请部署与进程架构一致的 FFmpeg 7.1 动态库，并在打开媒体前将 `FFmpeg.AutoGen.ffmpeg.RootPath` 指向动态库所在目录。

## 参与贡献

欢迎通过 [Issue](https://github.com/dotnet-campus/DotNetCampus.MediaPlayer/issues) 反馈问题、分享使用场景或提出建议，也欢迎提交 Pull Request 改进代码、文档和示例。
