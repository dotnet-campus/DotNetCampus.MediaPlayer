using System.Diagnostics;
using System.Runtime.InteropServices;
using DotNetCampus.MediaPlayer.MediaFoundation.Interop;
using static DotNetCampus.MediaPlayer.MediaFoundation.Interop.MfPlayNative;

namespace DotNetCampus.MediaPlayer.MediaFoundation;

/// <summary>
/// 基于 Media Foundation MFPlay 的单媒体源播放会话。
/// </summary>
/// <remarks>
/// 所有操作与 <see cref="Dispose"/> 均必须在创建会话的 STA 线程上执行，播放窗口由调用方持有并管理生命周期。
/// </remarks>
public sealed partial class MfPlaySession : IMediaSession
{
    private readonly Thread _owner = Thread.CurrentThread;
    private readonly SynchronizationContext _context;
    private IMFPMediaPlayer _player;
    private readonly nint _hwnd;
    private readonly CompatibilityOpen _compatibility;
    private volatile bool _disposed;
    private string? _source;
    private bool _opened;
    private bool _failed;

    /// <summary>
    /// 初始化 <see cref="MfPlaySession"/> 实例。
    /// </summary>
    /// <param name="hwnd">用于呈现视频的有效播放窗口句柄（HWND），由调用方持有并管理生命周期。</param>
    /// <param name="context">能够将异步通知投递回当前 STA 线程的同步上下文。</param>
    /// <remarks>
    /// 必须在 STA 线程上调用此构造函数。
    /// </remarks>
    public MfPlaySession(nint hwnd, SynchronizationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (hwnd == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(hwnd), hwnd, null);
        }

        if (_owner.GetApartmentState() != ApartmentState.STA)
        {
            throw new InvalidOperationException(nameof(ApartmentState.STA));
        }

        _context = context;
        _hwnd = hwnd;
        _compatibility = new(context, RetryOpen, Fail);
        Trace.WriteLine($"[MfPlay][Create] Hwnd={hwnd}");
        // MFPlay 内部自行配对调用 MFStartup 与 MFShutdown，并默认在创建线程上触发回调。
        Check
        (
            MFPCreateMediaPlayer(null, 0, 0, new Callback(this, false), hwnd, out _player), nameof(MFPCreateMediaPlayer)
        );
    }

    /// <summary>
    /// 异步打开本地文件路径或媒体 URI。
    /// </summary>
    /// <param name="source">本地文件路径或媒体 URI。</param>
    /// <remarks>
    /// 每个播放会话仅允许打开一次；若本地字节流不受原生支持，会话将按需触发兼容输入转码并重试打开。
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
            if (!_opened && _compatibility.TryPrepare(error))
            {
                return;
            }

            _failed = true;
            throw;
        }
    }

    private void OpenNative(string address)
    {
        Trace.WriteLine($"[MfPlay][Open] Source={_source} NativeSource={address}");
        Check(_player.CreateMediaItemFromURL(address, 0, 0, 0), nameof(IMFPMediaPlayer.CreateMediaItemFromURL));
    }

    private void RetryOpen(string address)
    {
        VerifyAccess();
        Check
        (
            MFPCreateMediaPlayer(null, 0, 0, new Callback(this, true), _hwnd, out var player),
            nameof(MFPCreateMediaPlayer)
        );
        var previous = _player;
        _player = player;
        ReleasePlayer(previous);
        OpenNative(address);
    }

    /// <summary>
    /// 开始或继续播放。
    /// </summary>
    public void Play() => Change(nameof(Play), null, static p => p.Play());

    /// <summary>
    /// 暂停播放。
    /// </summary>
    public void Pause() => Change(nameof(Pause), null, static p => p.Pause());

    /// <summary>
    /// 请求将播放位置跳转到指定时间。
    /// </summary>
    /// <param name="position">目标播放位置。</param>
    public void Seek(TimeSpan position) => Change
    (
        nameof(IMFPMediaPlayer.SetPosition), position,
        p => p.SetPosition(Guid.Empty, new PropVariant { Type = (ushort)VarEnum.VT_I8, Ticks = position.Ticks })
    );

    /// <summary>
    /// 获取当前播放位置。
    /// </summary>
    public TimeSpan Position => ReadTime(false) ?? TimeSpan.Zero;

    /// <summary>
    /// 获取媒体时长；若时长未知则返回 <see langword="null"/>。
    /// </summary>
    public TimeSpan? Duration => ReadTime(true);

    /// <summary>
    /// 获取或设置音量。
    /// </summary>
    public double Volume
    {
        get
        {
            VerifyAccess();
            Check(_player.GetVolume(out var value), nameof(IMFPMediaPlayer.GetVolume));
            return value;
        }
        set => Change(nameof(IMFPMediaPlayer.SetVolume), value, p => p.SetVolume((float)value));
    }

    /// <summary>
    /// 获取或设置是否静音。
    /// </summary>
    public bool IsMuted
    {
        get
        {
            VerifyAccess();
            Check(_player.GetMute(out var value), nameof(IMFPMediaPlayer.GetMute));
            return value != 0;
        }
        set => Change(nameof(IMFPMediaPlayer.SetMute), value, p => p.SetMute(value ? 1 : 0));
    }

    /// <summary>
    /// 获取或设置倍速。
    /// </summary>
    public double PlaybackRate
    {
        get
        {
            VerifyAccess();
            Check(_player.GetRate(out var value), nameof(IMFPMediaPlayer.GetRate));
            return value;
        }
        set => Change(nameof(IMFPMediaPlayer.SetRate), value, p => p.SetRate((float)value));
    }

    /// <summary>
    /// 按播放窗口客户区的物理像素尺寸刷新视频显示。
    /// </summary>
    /// <param name="width">客户区宽度（物理像素）。</param>
    /// <param name="height">客户区高度（物理像素）。</param>
    /// <remarks>
    /// 当任一维度为 0 或媒体尚未打开时忽略更新。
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

        if (width == 0 || height == 0 || !_opened)
        {
            return;
        }

        Change(nameof(IMFPMediaPlayer.UpdateVideo), (width, height), static p => p.UpdateVideo());
    }

    /// <summary>
    /// 停止事件通知并关闭释放 MFPlay 播放器及兼容输入资源，不销毁借用的播放窗口。
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        VerifyAccess();
        _disposed = true;
        try
        {
            ReleasePlayer(_player);
        }
        finally
        {
            _compatibility.Dispose();
        }

        Trace.WriteLine($"[MfPlay][Dispose] Source={_source}");
    }

    private void ReleasePlayer(IMFPMediaPlayer player)
    {
        try
        {
            Check(player.Shutdown(), nameof(IMFPMediaPlayer.Shutdown));
        }
        finally
        {
            Marshal.ReleaseComObject(player);
        }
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

    private void Check(int hr, string operation)
    {
        if (hr >= 0)
        {
            return;
        }

        Trace.WriteLine($"[MfPlay][{operation}] Source={_source} HResult=0x{hr:X8}");
        throw Error(operation, hr);
    }

    private static COMException Error(string operation, int hr) => new($"{operation}: 0x{hr:X8}", hr);

    private void Change(string operation, object? value, Func<IMFPMediaPlayer, int> apply)
    {
        VerifyAccess();
        Trace.WriteLine($"[MfPlay][{operation}] Source={_source} Value={value}");
        Check(apply(_player), operation);
    }

    private TimeSpan? ReadTime(bool duration)
    {
        VerifyAccess();
        if (!_opened)
        {
            return null;
        }

        const int AttributeNotFound = unchecked((int)0xC00D36E6);
        var operation = duration ? nameof(IMFPMediaPlayer.GetDuration) : nameof(IMFPMediaPlayer.GetPosition);
        // MFP_POSITIONTYPE_100NS 对应 GUID_NULL，单位为 100 纳秒，与 TimeSpan.Ticks 相同。
        var hr = duration ? _player.GetDuration(Guid.Empty, out var value) : _player.GetPosition(Guid.Empty, out value);
        try
        {
            if (duration && hr == AttributeNotFound)
            {
                return null;
            }

            Check(hr, operation);
            if (value.Type == (ushort)VarEnum.VT_EMPTY)
            {
                return null;
            }

            if (value.Type != (ushort)VarEnum.VT_I8 && value.Type != (ushort)VarEnum.VT_UI8)
            {
                throw Error(operation, unchecked((int)0x80020005));
            }

            return duration && value.Ticks < 0 ? null : TimeSpan.FromTicks(value.Ticks);
        }
        finally
        {
            Check(PropVariantClear(ref value), nameof(PropVariantClear));
        }
    }
}
