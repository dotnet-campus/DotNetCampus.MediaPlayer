using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace DotNetCampus.MediaPlayer.MediaFoundation.Wpf;

/// <summary>
/// 在 WPF 原生子窗口中承载 Media Foundation 播放会话的 HWND 播放视图。
/// </summary>
/// <remarks>
/// 本控件继承自 <see cref="HwndHost"/>，支持选择 MediaEngine 或 MFPlay 作为播放引擎，并在音频端点争用或 MediaEngine 打开失败时执行自动重试与回退恢复。
/// </remarks>
public sealed partial class HwndView : HwndHost
{
    /// <summary>
    /// 获取或设置下次打开媒体时使用的播放引擎。
    /// </summary>
    /// <value>
    /// 默认值为 <see cref="HwndPlaybackEngine.MediaEngine"/>。
    /// </value>
    /// <remarks>
    /// 修改此属性仅在下次调用 <see cref="Open(string)"/> 时生效，不会切换当前正在运行的播放会话。
    /// </remarks>
    public HwndPlaybackEngine PlaybackEngine { get; set; } = HwndPlaybackEngine.MediaEngine;

    /// <summary>
    /// 当播放会话成功打开媒体并准备就绪时发生。
    /// </summary>
    public event EventHandler? Opened;

    /// <summary>
    /// 当当前媒体播放到末尾并自然结束时发生。
    /// </summary>
    public event EventHandler? Ended;

    /// <summary>
    /// 当播放会话发生不可恢复的播放失败时发生。
    /// </summary>
    public event EventHandler<Exception>? Failed;

    /// <summary>
    /// 当发生非致命的局部故障警告（例如音频端点重试、状态恢复异常或窗口消息处理异常）时发生。
    /// </summary>
    public event EventHandler<Exception>? Warning;

    /// <summary>
    /// 打开指定的媒体源并创建新的播放会话。
    /// </summary>
    /// <param name="source">要打开的媒体路径或 URI。</param>
    /// <remarks>
    /// 必须在 UI 线程且控件已触发 <see cref="System.Windows.FrameworkElement.Loaded"/> 并创建有效原生子窗口句柄后调用。每次调用都会关闭先前会话并创建新的播放会话。
    /// </remarks>
    public void Open(string source)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(source);
        if (string.IsNullOrWhiteSpace(source))
        {
            throw new ArgumentException("The value cannot be an empty string or composed entirely of whitespace.", nameof(source));
        }
        if (!IsLoaded || Handle == IntPtr.Zero)
        {
            throw new InvalidOperationException(nameof(Loaded));
        }

        Close();
        var playback = _playback = new Playback(source, PlaybackEngine);
        try
        {
            OpenSession(playback);
        }
        catch (Exception error)
        {
            if (playback == _playback)
            {
                ReleaseSession(playback);
            }

            if (playback == _playback)
            {
                _playback = null;
            }

            var failure = playback.PrimaryError is { } first ? new AggregateException(first, error) : error;
            Trace.WriteLine($"[HwndView][Open] Source={source} PlaybackEngine={playback.PlaybackEngine} {failure}");
            if (failure != error)
            {
                throw failure;
            }

            throw;
        }
    }

    /// <summary>
    /// 判断原生失败异常是否允许尝试其他打开方式或重试。
    /// </summary>
    /// <param name="error">要评估的异常。</param>
    /// <returns>
    /// 如果该异常允许重试或回退到其他打开方式，则为 <see langword="true"/>；如果表示取消、关闭或不可重试的错误，则为 <see langword="false"/>。
    /// </returns>
    public static bool CanRetry(Exception error)
    {
        if (error is AggregateException group)
        {
            return group.InnerExceptions.All(CanRetry);
        }

        if (error is DllNotFoundException or EntryPointNotFoundException)
        {
            return true;
        }

        return error is COMException and not MediaEngineException { IsAborted: true }
               && !IsCancellationOrShutdown(error.HResult);
    }

    /// <summary>
    /// 停止并释放当前播放会话，同时保留原生子窗口。
    /// </summary>
    public void Close()
    {
        VerifyAccess();
        var playback = _playback;
        _playback = null;
        playback?.Delay?.Stop();
        playback?.Session?.Dispose();
    }

    /// <summary>
    /// 开始或继续播放当前媒体。
    /// </summary>
    public void Play() => SetPlaying(true);

    /// <summary>
    /// 暂停播放当前媒体。
    /// </summary>
    public void Pause() => SetPlaying(false);

    /// <summary>
    /// 将当前播放位置跳转到指定时间。
    /// </summary>
    /// <param name="position">目标播放位置。</param>
    public void Seek(TimeSpan position)
    {
        var playback = Current;
        playback.SeekTarget = position;
        playback.Position = position;
        if (!playback.Ready || playback.Session is not { } session)
        {
            return;
        }

        try
        {
            session.Seek(position);
        }
        catch (Exception error) when (IsEndpointBusy(error))
        {
            OnFailed(session, error);
        }
        catch
        {
            playback.SeekTarget = null;
            throw;
        }
    }

    /// <summary>
    /// 获取当前播放位置。
    /// </summary>
    public TimeSpan Position
    {
        get
        {
            var playback = Current;
            if (playback.Ready && playback.Session is { } session)
            {
                playback.Position = session.Position;
                playback.SeekTarget = null;
            }

            return playback.Position;
        }
    }

    /// <summary>
    /// 获取当前媒体的总时长；若时长未知或不可用，则返回 <see langword="null"/>。
    /// </summary>
    public TimeSpan? Duration
    {
        get
        {
            var playback = Current;
            if (playback.Ready && playback.Session is { } session)
            {
                playback.Duration = session.Duration;
            }

            return playback.Duration;
        }
    }

    /// <summary>
    /// 获取或设置音量，范围为 0.0 到 1.0。
    /// </summary>
    public double Volume
    {
        get => Current is { Ready: true, Session: { } session } ? session.Volume : Current.Volume;
        set
        {
            var playback = Current;
            if (playback.Ready && playback.Session is { } session)
            {
                session.Volume = value;
            }

            playback.Volume = value;
        }
    }

    /// <summary>
    /// 获取或设置一个值，指示当前是否静音。
    /// </summary>
    public bool IsMuted
    {
        get => Current is { Ready: true, Session: { } session } ? session.IsMuted : Current.Muted;
        set
        {
            var playback = Current;
            if (playback.Ready && playback.Session is { } session)
            {
                session.IsMuted = value;
            }

            playback.Muted = value;
        }
    }

    /// <summary>
    /// 获取或设置播放倍速。
    /// </summary>
    public double PlaybackRate
    {
        get => Current is { Ready: true, Session: { } session } ? session.PlaybackRate : Current.Rate;
        set
        {
            var playback = Current;
            if (playback.Ready && playback.Session is { } session)
            {
                session.PlaybackRate = value;
            }

            playback.Rate = value;
        }
    }
}
