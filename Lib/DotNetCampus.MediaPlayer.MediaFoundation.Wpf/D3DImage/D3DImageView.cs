using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace DotNetCampus.MediaPlayer.MediaFoundation.Wpf;

/// <summary>
/// 通过共享视频表面在 WPF 视觉树中呈现 MediaEngine 视频帧的 D3DImage 播放视图。
/// </summary>
/// <remarks>
/// 本控件基于 Direct3D 9Ex 与 Direct3D 11 共享视频表面将 MediaEngine 帧提交至 <see cref="D3DImage"/>，并支持在设备丢失、承载窗口句柄变化或音频端点异常时执行设备丢失恢复与播放会话重建。
/// </remarks>
public sealed partial class D3DImageView : Image, IDisposable
{
    private MediaEngineSession? _session;
    private nint _hwnd;
    private string? _source;
    private TimeSpan _position;
    private double _volume = 1;
    private double _rate = 1;
    private bool _muted;
    private bool _playing;
    private bool _opened;
    private bool _notified;
    private bool _disposed;

    private MediaEngineSession Session => _session ?? throw new InvalidOperationException(nameof(Open));

    /// <summary>
    /// 初始化 <see cref="D3DImageView"/> 类的新实例。
    /// </summary>
    public D3DImageView()
    {
        Source = _image;
        _image.IsFrontBufferAvailableChanged += OnFrontBufferChanged;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>
    /// 获取或设置共享视频表面的视频缩放模式。
    /// </summary>
    /// <value>
    /// 默认值为 <see cref="VideoScalingMode.NativeSize"/>。
    /// </value>
    public VideoScalingMode ScalingMode { get; set; } = VideoScalingMode.NativeSize;

    /// <summary>
    /// 获取一个值，指示当前媒体是否具有有效的视频尺寸。
    /// </summary>
    public bool HasVideo => _videoSize is (> 0, > 0);

    /// <summary>
    /// 当播放会话成功打开媒体并准备就绪时发生。
    /// </summary>
    public event EventHandler? Opened;

    /// <summary>
    /// 当当前媒体播放到末尾并自然结束时发生。
    /// </summary>
    public event EventHandler? Ended;

    /// <summary>
    /// 当播放会话或设备丢失恢复发生不可恢复的播放失败时发生。
    /// </summary>
    public event EventHandler<Exception>? Failed;

    /// <summary>
    /// 当发生非致命的局部故障警告（例如音频端点重试、事件处理器异常或设备丢失恢复过程中的清理异常）时发生。
    /// </summary>
    public event EventHandler<Exception>? Warning;

    /// <summary>
    /// 每次打开媒体后，当首帧呈现成功提交给 WPF 时触发一次。
    /// </summary>
    public event EventHandler? FirstFramePresented;

    /// <summary>
    /// 打开指定的媒体源并创建新的播放会话。
    /// </summary>
    /// <param name="source">要打开的媒体路径或 URI。</param>
    /// <remarks>
    /// 必须在 UI 线程且控件已触发 <see cref="FrameworkElement.Loaded"/> 并关联有效窗口句柄后调用。每次调用都会关闭先前会话并创建新的播放会话。
    /// </remarks>
    public void Open(string source)
    {
        VerifyAccess();
        if (_disposed)
        {
            throw new ObjectDisposedException(GetType().FullName);
        }
        ArgumentNullException.ThrowIfNull(source);
        if (string.IsNullOrWhiteSpace(source))
        {
            throw new ArgumentException("The value cannot be an empty string or composed entirely of whitespace.", nameof(source));
        }
        if (!IsLoaded || PresentationSource.FromVisual(this) is not HwndSource host || host.Handle == IntPtr.Zero)
        {
            throw new InvalidOperationException(nameof(Loaded));
        }

        Close();
        _source = source;
        try
        {
            CreateSession(host.Handle);
        }
        catch (Exception error)
        {
            HandleError(error);
            return;
        }

        try
        {
            Session.Open(source);
        }
        catch (Exception error) when (IsDeviceLoss(error))
        {
            Recover(host.Handle, error);
        }
        catch (Exception error)
        {
            try
            {
                Close();
            }
            catch (Exception cleanupError)
            {
                throw new AggregateException(error, cleanupError);
            }

            throw;
        }
    }

    private void CreateSession(nint hwnd)
    {
        _hwnd = hwnd;
        _surface = new SharedVideoSurface(hwnd);
        _session = MediaEngineSession.CreateFrameServer
            (_surface.Device, new DispatcherSynchronizationContext(Dispatcher));
        _session.Opened += OnOpened;
        _session.VideoSizeChanged += OnVideoSizeChanged;
        _session.Ended += OnEnded;
        _session.Warning += OnWarning;
        _session.Failed += OnFailed;
    }

    /// <summary>
    /// 开始或继续播放当前媒体。
    /// </summary>
    public void Play()
    {
        Session.Play();
        _playing = true;
    }

    /// <summary>
    /// 暂停播放当前媒体。
    /// </summary>
    public void Pause()
    {
        Session.Pause();
        _playing = false;
    }

    /// <summary>
    /// 将当前播放位置跳转到指定时间。
    /// </summary>
    /// <param name="position">目标播放位置。</param>
    public void Seek(TimeSpan position)
    {
        Session.Seek(position);
        _position = position;
    }

    /// <summary>
    /// 获取当前播放位置。
    /// </summary>
    /// <remarks>
    /// 在设备丢失恢复期间且新播放会话尚未打开完成前，返回恢复前缓存的播放位置。
    /// </remarks>
    public TimeSpan Position
    {
        get
        {
            if (_session != null && _recoveryCause != null && !_opened)
            {
                return _position;
            }

            return _position = Session.Position;
        }
    }

    /// <summary>
    /// 获取当前媒体的总时长；若时长未知或不可用，则返回 <see langword="null"/>。
    /// </summary>
    public TimeSpan? Duration => Session.Duration;

    /// <summary>
    /// 获取或设置音量，范围为 0.0 到 1.0。
    /// </summary>
    public double Volume
    {
        get => Session.Volume;
        set => _volume = Session.Volume = value;
    }

    /// <summary>
    /// 获取或设置一个值，指示当前是否静音。
    /// </summary>
    public bool IsMuted
    {
        get => Session.IsMuted;
        set => _muted = Session.IsMuted = value;
    }

    /// <summary>
    /// 获取或设置播放倍速。
    /// </summary>
    public double PlaybackRate
    {
        get => Session.PlaybackRate;
        set => _rate = Session.PlaybackRate = value;
    }

    private void OnOpened(object? sender, EventArgs e)
    {
        if (sender is not MediaEngineSession session || session != _session || _failed || _opened)
        {
            return;
        }

        try
        {
            if (_recoveryCause != null)
            {
                if (_muted)
                {
                    session.IsMuted = true;
                }

                if (_volume != 1)
                {
                    session.Volume = _volume;
                }

                if (_rate != 1)
                {
                    session.PlaybackRate = _rate;
                }

                if (_position > TimeSpan.Zero)
                {
                    session.Seek(_position);
                }

                if (_playing)
                {
                    session.Play();
                }
            }

            _opened = true;
            UpdateVideoSize();
        }
        catch (Exception error)
        {
            if (session == _session)
            {
                Fail(error);
            }

            return;
        }

        if (session != _session)
        {
            return;
        }

        if (!HasVideo)
        {
            _recoveryCause = null;
        }

        if (_notified)
        {
            return;
        }

        _notified = true;
        Opened?.Invoke(this, e);
    }

    private void OnEnded(object? sender, EventArgs e)
    {
        if (sender != _session || _failed)
        {
            return;
        }

        _playing = false;
        Ended?.Invoke(this, e);
    }

    /// <summary>
    /// 停止拉帧，解绑 <see cref="D3DImage"/> 后备缓冲区，并释放当前播放会话和共享视频表面。
    /// </summary>
    public void Close()
    {
        VerifyAccess();
        _source = null;
        _recoveryCause = null;
        _position = default;
        _volume = _rate = 1;
        _retryDelay?.Stop();
        _retryDelay = null;
        _audioRetries = 0;
        _muted = _playing = false;
        _notified = _presented = _failed = false;
        ReleaseResources();
    }

    private void ReleaseResources()
    {
        CompositionTarget.Rendering -= OnRendering;
        var session = _session;
        var surface = _surface;
        _session = null;
        _surface = null;
        _videoSize = default;
        _opened = false;

        List<Exception>? errors = null;
        try
        {
            if (surface is { Surface: not 0 })
            {
                _image.Lock();
                try
                {
                    _image.SetBackBuffer(D3DResourceType.IDirect3DSurface9, IntPtr.Zero);
                }
                finally
                {
                    _image.Unlock();
                }
            }
        }
        catch (Exception error)
        {
            (errors ??= []).Add(error);
        }

        try
        {
            session?.Dispose();
        }
        catch (Exception error)
        {
            (errors ??= []).Add(error);
        }

        try
        {
            surface?.Dispose();
        }
        catch (Exception error)
        {
            (errors ??= []).Add(error);
        }

        if (errors != null)
        {
            throw new AggregateException(nameof(Close), errors);
        }
    }

    /// <summary>
    /// 永久释放本视图持有的全部播放资源并取消事件订阅。
    /// </summary>
    public void Dispose()
    {
        VerifyAccess();
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _image.IsFrontBufferAvailableChanged -= OnFrontBufferChanged;
        Loaded -= OnLoaded;
        Unloaded -= OnUnloaded;
        Close();
    }
}
