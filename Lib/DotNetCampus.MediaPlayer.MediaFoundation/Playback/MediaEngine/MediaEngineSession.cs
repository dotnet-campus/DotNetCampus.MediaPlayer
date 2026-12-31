using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using DotNetCampus.MediaPlayer.MediaFoundation.Interop;
using static DotNetCampus.MediaPlayer.MediaFoundation.Interop.MediaEngineNative;

namespace DotNetCampus.MediaPlayer.MediaFoundation;

/// <summary>
/// 基于 Media Foundation MediaEngine 的单媒体源播放会话。
/// </summary>
/// <remarks>
/// 所有操作与 <see cref="Dispose"/> 均必须在创建会话的 STA 线程上执行。
/// 窗口模式借用调用方持有的窗口句柄；帧服务器模式借用调用方持有的 D3D11 设备。
/// </remarks>
public sealed partial class MediaEngineSession : IMediaSession
{
    private readonly Thread _owner = Thread.CurrentThread;
    private readonly SynchronizationContext _context;
    private IMFMediaEngine _engine;
    private string? _nativeSource;
    private bool _fileStream;
    private Timer? _retryDelay;
    private List<Exception>? _audioErrors;
    private readonly nint _hwnd;
    private readonly nint _device;
    private readonly CompatibilityOpen _compatibility;
    private readonly bool _frameServer;
    private volatile bool _disposed;
    private string? _source;
    private bool _opened;
    private bool _failed;

    /// <summary>
    /// 初始化窗口渲染模式的 <see cref="MediaEngineSession"/> 实例。
    /// </summary>
    /// <param name="hwnd">用于呈现视频的有效播放窗口句柄（HWND），由调用方持有并管理生命周期。</param>
    /// <param name="context">能够将异步通知投递回当前 STA 线程的同步上下文。</param>
    /// <remarks>
    /// 必须在 STA 线程上调用此构造函数。
    /// </remarks>
    public MediaEngineSession(nint hwnd, SynchronizationContext context) : this(hwnd, 0, context)
    {
    }

    private MediaEngineSession(nint hwnd, nint d3d11Device, SynchronizationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _frameServer = d3d11Device != 0;
        if (!_frameServer && hwnd == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(hwnd), hwnd, null);
        }

        if (_owner.GetApartmentState() != ApartmentState.STA)
        {
            throw new InvalidOperationException(nameof(ApartmentState.STA));
        }

        _context = context;
        _hwnd = hwnd;
        _device = d3d11Device;
        _compatibility = new(context, RetryOpen, Fail);
        try
        {
            Check(MFStartup(), nameof(MFStartup));
            try
            {
                _notify = new Notify(this);
                _engine = Create(hwnd, d3d11Device, _notify);
            }
            catch (Exception creationError)
            {
                _disposed = true;
                try
                {
                    Check(MFShutdown(), nameof(MFShutdown));
                }
                catch (Exception shutdownError)
                {
                    throw new AggregateException(creationError, shutdownError);
                }

                throw;
            }

            Trace.WriteLine($"[MediaEngine][Create] Hwnd={hwnd} D3D11Device={d3d11Device}");
        }
        catch (Exception error)
        {
            Trace.WriteLine($"[MediaEngine][Create] Hwnd={hwnd} D3D11Device={d3d11Device} {error}");
            throw;
        }
    }

    /// <summary>
    /// 异步打开指定媒体源。
    /// </summary>
    /// <param name="source">本地文件路径或媒体 URI。</param>
    /// <remarks>
    /// 每个播放会话仅允许打开一次；如需切换媒体源，应释放当前会话并新建会话。
    /// 若本地字节流不受原生支持，会话将按需触发兼容输入转码并重试打开。
    /// </remarks>
    public void Open(string source)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(source);
        if (string.IsNullOrWhiteSpace(source))
        {
            throw new ArgumentException(null, nameof(source));
        }

        if (_source != null)
        {
            throw new InvalidOperationException(nameof(Open));
        }

        _source = source;
        try
        {
            OpenNative(_compatibility.Resolve(source));
        }
        catch (Exception error)
        {
            Trace.WriteLine($"[MediaEngine][Open] Source={source} {error}");
            if (TryRecoverOpen(error))
            {
                return;
            }

            _failed = true;
            throw;
        }
    }

    /// <summary>
    /// 以本地文件字节流方式异步打开媒体源。
    /// </summary>
    /// <param name="path">本地媒体文件路径。</param>
    /// <remarks>
    /// 适用于常规路径打开失败后，由调用方在新播放会话中改用字节流方式加载的场景。
    /// </remarks>
    public void OpenFileStream(string path)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(path);
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException(null, nameof(path));
        }

        if (_source != null)
        {
            throw new InvalidOperationException(nameof(OpenFileStream));
        }

        _source = path;
        try
        {
            OpenNative(_compatibility.Resolve(Path.GetFullPath(path)), fileStream: true);
        }
        catch (Exception error)
        {
            Trace.WriteLine($"[MediaEngine][OpenFileStream] Source={path} {error}");
            if (TryRecoverOpen(error))
            {
                return;
            }

            _failed = true;
            throw;
        }
    }

    private void OpenNative(string address, bool fileStream = false)
    {
        _nativeSource = address;
        _fileStream = fileStream;
        if (fileStream)
        {
            Trace.WriteLine($"[MediaEngine][OpenFileStream] Source={_source} NativeSource={address}");
            MediaEngineVideo.OpenFileStream(_engine, address);
            return;
        }

        Trace.WriteLine($"[MediaEngine][Open] Source={_source} NativeSource={address}");
        Check(_engine.SetSource(address), nameof(IMFMediaEngine.SetSource));
        Check(_engine.Load(), nameof(IMFMediaEngine.Load));
    }

    private bool TryRecoverOpen(Exception error)
    {
        if (_disposed || _failed || _opened || _nativeSource == null)
        {
            return false;
        }

        if (_compatibility.TryPrepare(error))
        {
            _notify = null;
            return true;
        }

        if (error.HResult != unchecked((int)0xC00D4E85) || _audioErrors is { Count: >= 4 })
        {
            return false;
        }

        _notify = null;
        _audioErrors ??= [];
        var delay = 250 << _audioErrors.Count;
        _audioErrors.Add(error);
        Trace.WriteLine
        (
            $"[MediaEngine][RetryAudioEndpoint] Source={_source} NativeSource={_nativeSource} Attempt={_audioErrors.Count} DelayMs={delay} {error}"
        );
        _retryDelay = new Timer(PostRetry, null, delay, Timeout.Infinite);
        return true;
    }

    private void PostRetry(object? state)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _context.Post
            (
                _ =>
                {
                    if (_disposed || _failed || _opened || _retryDelay == null || _nativeSource == null)
                    {
                        return;
                    }

                    _retryDelay.Dispose();
                    _retryDelay = null;
                    RetryOpen(_nativeSource, _fileStream);
                }, null
            );
        }
        catch (Exception error)
        {
            _notificationError = error;
            Trace.WriteLine($"[MediaEngine][PostRetry] Source={_source} NativeSource={_nativeSource} {error}");
        }
    }

    private void RetryOpen(string address) => RetryOpen(address, fileStream: false);

    private void RetryOpen(string address, bool fileStream)
    {
        if (_disposed || _failed || _opened)
        {
            return;
        }

        try
        {
            VerifyAccess();
            _nativeSource = address;
            _fileStream = fileStream;
            var previous = _engine;
            _notify = new Notify(this);
            _engine = Create(_hwnd, _device, _notify);
            try
            {
                Check(previous.Shutdown(), nameof(IMFMediaEngine.Shutdown));
            }
            finally
            {
                Marshal.ReleaseComObject(previous);
            }

            OpenNative(address, fileStream);
        }
        catch (Exception error)
        {
            if (!TryRecoverOpen(error))
            {
                Fail(_compatibility.Combine(error));
            }
        }
    }

    /// <summary>
    /// 异步打开绝对 URI 或相对文件路径表示的媒体源。
    /// </summary>
    /// <param name="source">媒体源 URI。</param>
    public void Open(Uri source)
    {
        ArgumentNullException.ThrowIfNull(source);
        Open(source.OriginalString);
    }

    /// <summary>
    /// 开始或继续播放。
    /// </summary>
    public void Play() => Change(nameof(Play), 0, static (e, _) => e.Play());

    /// <summary>
    /// 暂停播放。
    /// </summary>
    public void Pause() => Change(nameof(Pause), 0, static (e, _) => e.Pause());

    /// <summary>
    /// 请求将播放位置跳转到指定时间。
    /// </summary>
    /// <param name="position">目标播放位置。</param>
    public void Seek(TimeSpan position) => Change
        (nameof(IMFMediaEngine.SetCurrentTime), position, static (e, p) => e.SetCurrentTime(p.TotalSeconds));

    /// <summary>
    /// 获取当前播放位置。
    /// </summary>
    public TimeSpan Position => Read
        (nameof(IMFMediaEngine.GetCurrentTime), static e => TimeSpan.FromSeconds(e.GetCurrentTime()));

    /// <summary>
    /// 获取媒体时长；若时长未知或为无限流，则返回 <see langword="null"/>。
    /// </summary>
    public TimeSpan? Duration => Read<TimeSpan?>
    (
        nameof(IMFMediaEngine.GetDuration), static e =>
        {
            var seconds = e.GetDuration();
            return double.IsFinite(seconds) && seconds >= 0 ? TimeSpan.FromSeconds(seconds) : null;
        }
    );

    /// <summary>
    /// 获取或设置音量。
    /// </summary>
    public double Volume
    {
        get => Read(nameof(IMFMediaEngine.GetVolume), static e => e.GetVolume());
        set => Change(nameof(IMFMediaEngine.SetVolume), value, static (e, v) => e.SetVolume(v));
    }

    /// <summary>
    /// 获取或设置是否静音。
    /// </summary>
    public bool IsMuted
    {
        get => Read(nameof(IMFMediaEngine.GetMuted), static e => e.GetMuted() != 0);
        set => Change(nameof(IMFMediaEngine.SetMuted), value, static (e, v) => e.SetMuted(v ? 1 : 0));
    }

    /// <summary>
    /// 获取或设置倍速。
    /// </summary>
    public double PlaybackRate
    {
        get => Read(nameof(IMFMediaEngine.GetPlaybackRate), static e => e.GetPlaybackRate());
        set => Change
        (
            nameof(IMFMediaEngine.SetPlaybackRate), value, static (engine, rate) =>
            {
                // MediaEngine 在调用 Play 时会重新应用默认倍速，因此需要同步更新默认倍速。
                Check(engine.SetPlaybackRate(rate), nameof(IMFMediaEngine.SetPlaybackRate));
                engine.SetDefaultPlaybackRate(rate);
                return 0;
            }
        );
    }

    /// <summary>
    /// 获取当前媒体的原生视频尺寸（像素）；若无视频流则返回 <c>(0, 0)</c>。
    /// </summary>
    public (uint Width, uint Height) VideoSize => Read
    (
        nameof(IMFMediaEngine.GetNativeVideoSize), static e =>
        {
            if (e.HasVideo() == 0)
            {
                return (0u, 0u);
            }

            Check(e.GetNativeVideoSize(out var width, out var height), nameof(IMFMediaEngine.GetNativeVideoSize));
            return (width, height);
        }
    );

    /// <summary>
    /// 按播放窗口客户区的物理像素尺寸设置视频显示目标矩形。
    /// </summary>
    /// <param name="width">客户区宽度（物理像素）。</param>
    /// <param name="height">客户区高度（物理像素）。</param>
    /// <remarks>
    /// 在帧服务器模式下或任一维度为 0 时不执行更新。
    /// </remarks>
    public void Resize(int width, int height)
    {
        VerifyAccess();
        if (width < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), width, null);
        }

        if (height < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), height, null);
        }

        if (_frameServer || width == 0 || height == 0)
        {
            return;
        }

        Change
        (
            "UpdateVideoStream", new VideoRect(0, 0, width, height), static (e, rect) =>
            {
                MediaEngineVideo.Resize(e, rect);
                return 0;
            }
        );
    }

    private void VerifyAccess()
    {
        if (Thread.CurrentThread != _owner)
        {
            throw new InvalidOperationException(nameof(VerifyAccess));
        }

        if (_disposed)
        {
            throw new ObjectDisposedException(GetType().FullName);
        }
    }

    private T Read<T>(string operation, Func<IMFMediaEngine, T> read)
    {
        VerifyAccess();
        try
        {
            return read(_engine);
        }
        catch (Exception error)
        {
            Trace.WriteLine($"[MediaEngine][{operation}] Source={_source} {error}");
            throw;
        }
    }

    private void Change<T>(string operation, T value, Func<IMFMediaEngine, T, int> apply)
    {
        VerifyAccess();
        try
        {
            Check(apply(_engine, value), operation);
            Trace.WriteLine($"[MediaEngine][{operation}] Source={_source} Value={value}");
        }
        catch (Exception error)
        {
            Trace.WriteLine($"[MediaEngine][{operation}] Source={_source} Value={value} {error}");
            throw;
        }
    }

    /// <summary>
    /// 释放播放会话占用的 Media Foundation 与兼容输入资源。
    /// </summary>
    /// <remarks>
    /// 先停止接收原生事件，再关闭并释放 MediaEngine 实例，最后调用 <c>MFShutdown</c> 与构造时的 <c>MFStartup</c> 配对。
    /// </remarks>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        VerifyAccess();
        _disposed = true;
        _notify = null;
        _retryDelay?.Dispose();
        _retryDelay = null;
        List<Exception>? errors = null;
        try
        {
            Check(_engine.Shutdown(), nameof(IMFMediaEngine.Shutdown));
        }
        catch (Exception error)
        {
            (errors ??= []).Add(error);
        }

        try
        {
            Marshal.ReleaseComObject(_engine);
        }
        catch (Exception error)
        {
            (errors ??= []).Add(error);
        }

        try
        {
            Check(MFShutdown(), nameof(MFShutdown));
        }
        catch (Exception error)
        {
            (errors ??= []).Add(error);
        }

        try
        {
            _compatibility.Dispose();
        }
        catch (Exception error)
        {
            (errors ??= []).Add(error);
        }

        if (errors != null)
        {
            var failure = new AggregateException(nameof(Dispose), errors);
            Trace.WriteLine($"[MediaEngine][Dispose] Source={_source} {failure}");
            throw failure;
        }

        Trace.WriteLine($"[MediaEngine][Dispose] Source={_source}");
    }
}
