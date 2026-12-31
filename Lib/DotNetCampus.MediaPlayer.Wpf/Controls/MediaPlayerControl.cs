using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using DotNetCampus.MediaPlayer.MediaFoundation.Wpf;
using DotNetCampus.MediaPlayer.WpfFFmpeg;

namespace DotNetCampus.MediaPlayer.Wpf;

/// <summary>
/// 表示统一播放器控件所使用的播放引擎。
/// </summary>
public enum PlaybackEngine
{
    /// <summary>
    /// 自动模式。优先使用 Media Foundation 播放引擎，在满足回退条件时自动回退到 FFmpeg 播放引擎。
    /// </summary>
    Automatic,

    /// <summary>
    /// 使用 Media Foundation 播放引擎。
    /// </summary>
    MediaFoundation,

    /// <summary>
    /// 使用 FFmpeg 播放引擎。
    /// </summary>
    FFmpeg,
}

/// <summary>
/// 统一播放器控件，用于在 UI 线程上管理当前媒体的播放视图与播放引擎切换。
/// </summary>
/// <remarks>
/// 在自动模式下会优先使用 Media Foundation 播放引擎，并在满足回退条件时自动回退到 FFmpeg 播放引擎。
/// 切换或关闭播放视图时，会保留音量、静音与倍速设置。所有公共成员均应在 UI 线程上调用。
/// </remarks>
public sealed class MediaPlayerControl : Grid, IDisposable
{
    private sealed record Player
    (
        FrameworkElement View,
        Action Play,
        Action Pause,
        Action<TimeSpan> Seek,
        Func<TimeSpan> Position,
        Func<TimeSpan?> Duration,
        Action<double> Volume,
        Action<bool> Mute,
        Action<double> Rate,
        Action Unsubscribe
    );

    private Player? _player;
    private string? _source;
    private bool _disposed;
    private bool _ready;
    private bool _opened;
    private bool _playing;
    private TimeSpan _position;
    private double _volume = 1;
    private bool _muted;
    private double _rate = 1;
    private bool _automatic;
    private Exception? _originalError;

    /// <summary>
    /// 获取或设置下次打开媒体时使用的播放引擎。
    /// </summary>
    /// <remarks>
    /// 修改该属性不会立即切换已打开的播放视图，而是在下次调用 <see cref="Open(string)"/> 时生效。
    /// 默认值为 <see cref="PlaybackEngine.Automatic"/>。
    /// </remarks>
    public PlaybackEngine Engine { get; set; } = PlaybackEngine.Automatic;

    /// <summary>
    /// 获取当前播放视图实际使用的播放引擎；未打开媒体或已关闭时为 <see langword="null"/>。
    /// </summary>
    public PlaybackEngine? ActiveEngine => _player?.View switch
    {
        HwndView => PlaybackEngine.MediaFoundation,
        FFmpegView => PlaybackEngine.FFmpeg,
        _ => null
    };

    /// <summary>
    /// 在自动模式下发生回退并切换到备用播放引擎后、打开媒体前触发。
    /// </summary>
    /// <remarks>
    /// 事件参数为导致本次回退的原始异常。
    /// </remarks>
    public event EventHandler<Exception>? Fallback;

    /// <summary>
    /// 当媒体打开并就绪时触发。
    /// </summary>
    /// <remarks>
    /// 自动模式下发生回退时不会重复触发该事件，以避免调用方重复执行打开后的初始化或自动播放逻辑。
    /// </remarks>
    public event EventHandler? Opened;

    /// <summary>
    /// 当媒体播放到达结尾时触发。
    /// </summary>
    public event EventHandler? Ended;

    /// <summary>
    /// 当媒体打开或播放失败且无法继续时触发。
    /// </summary>
    /// <remarks>
    /// 若自动模式下回退到备用播放引擎后仍发生播放失败，事件参数将为包含原始异常与回退异常的 <see cref="AggregateException"/>。
    /// </remarks>
    public event EventHandler<Exception>? Failed;

    /// <summary>
    /// 当发生不中断整体播放的局部故障警告或非法参数调用时触发。
    /// </summary>
    public event EventHandler<Exception>? Warning;

    /// <summary>
    /// 获取当前媒体的播放位置。
    /// </summary>
    /// <remarks>
    /// 当播放视图尚未就绪时返回最近一次记录的播放位置；读取底层播放位置失败时会触发 <see cref="Warning"/> 并返回缓存值。
    /// </remarks>
    public TimeSpan Position
    {
        get
        {
            if (_ready && _player is { } player)
            {
                try
                {
                    _position = player.Position();
                }
                catch (Exception error)
                {
                    Warn(nameof(Position), error);
                }
            }

            return _position;
        }
    }

    /// <summary>
    /// 获取当前媒体的媒体时长；若尚未就绪、时长未知或获取失败，则为 <see langword="null"/>。
    /// </summary>
    public TimeSpan? Duration
    {
        get
        {
            try
            {
                return _ready ? _player?.Duration() : null;
            }
            catch (Exception error)
            {
                Warn(nameof(Duration), error);
                return null;
            }
        }
    }

    /// <summary>
    /// 获取或设置当前音量，有效范围为 <c>0</c> 到 <c>1</c>。
    /// </summary>
    /// <remarks>
    /// 超出范围的有限值会被钳制到 <c>[0, 1]</c>；传入 <see cref="double.NaN"/> 或无穷大时会触发 <see cref="Warning"/> 并忽略本次设置。
    /// </remarks>
    public double Volume
    {
        get => _volume;
        set
        {
            if (!double.IsFinite(value))
            {
                Warn(nameof(Volume), new ArgumentOutOfRangeException(nameof(Volume), value, nameof(Volume)));
                return;
            }

            _volume = Math.Clamp(value, 0, 1);
            Apply(nameof(Volume), p => p.Volume(_volume));
        }
    }

    /// <summary>
    /// 获取或设置是否静音。
    /// </summary>
    public bool IsMuted
    {
        get => _muted;
        set
        {
            _muted = value;
            Apply(nameof(IsMuted), p => p.Mute(value));
        }
    }

    /// <summary>
    /// 获取或设置播放倍速，必须为大于 <c>0</c> 的有限数值。
    /// </summary>
    /// <remarks>
    /// 传入非正数、<see cref="double.NaN"/> 或无穷大时会触发 <see cref="Warning"/> 并忽略本次设置。
    /// </remarks>
    public double PlaybackRate
    {
        get => _rate;
        set
        {
            if (!double.IsFinite(value) || value <= 0)
            {
                Warn
                (
                    nameof(PlaybackRate),
                    new ArgumentOutOfRangeException(nameof(PlaybackRate), value, nameof(PlaybackRate))
                );
                return;
            }

            _rate = value;
            Apply(nameof(PlaybackRate), p => p.Rate(value));
        }
    }

    /// <summary>
    /// 释放上一个播放视图，并异步打开指定媒体。
    /// </summary>
    /// <param name="source">媒体的本地文件路径或 URI 字符串。</param>
    /// <remarks>
    /// 必须在 UI 线程上调用。若控件已释放，将抛出 <see cref="ObjectDisposedException"/>；
    /// 若 <paramref name="source"/> 为空或仅包含空白字符，将触发 <see cref="Warning"/> 并忽略本次调用。
    /// </remarks>
    public void Open(string source)
    {
        VerifyAccess();
        if (_disposed)
        {
            throw new ObjectDisposedException(GetType().FullName);
        }
        if (string.IsNullOrWhiteSpace(source))
        {
            Warn(nameof(Open), new ArgumentException(nameof(source), nameof(source)));
            return;
        }

        Close();
        if (_disposed || _player != null)
        {
            return;
        }

        _source = source;
        Trace.WriteLine($"[MediaPlayerControl][Open] Source={source} Engine={Engine}");
        try
        {
            _automatic = Engine == PlaybackEngine.Automatic;
            if (Engine == PlaybackEngine.FFmpeg)
            {
                OpenFFmpeg(LocalPath(source) ?? source);
                return;
            }
            AttachView(new HwndView());
        }
        catch (Exception error)
        {
            Fail(error);
        }
    }

    private void AttachView(HwndView view)
    {
        AttachView
        (
            new Player
            (
                view, view.Play, view.Pause, view.Seek, () => view.Position, () => view.Duration,
                v => view.Volume = v, v => view.IsMuted = v, v => view.PlaybackRate = v, Unsubscribe
            ), Subscribe
        );

        void Subscribe()
        {
            view.Loaded += OnLoaded;
            view.Opened += OnOpened;
            view.Ended += OnEnded;
            view.Failed += OnFailed;
            view.Warning += OnWarning;
        }

        void Unsubscribe()
        {
            view.Loaded -= OnLoaded;
            view.Opened -= OnOpened;
            view.Ended -= OnEnded;
            view.Failed -= OnFailed;
            view.Warning -= OnWarning;
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender != _player?.View || sender is not HwndView view || _source is null)
        {
            return;
        }

        view.Loaded -= OnLoaded;
        try
        {
            view.Open(_source);
        }
        catch (Exception error)
        {
            OnFailed(view, error);
        }
    }

    private void OpenFFmpeg(string path)
    {
        var view = new FFmpegView();
        AttachView(view);
        if (_player?.View != view)
        {
            return;
        }

        if (_originalError != null)
        {
            OnFallback(_originalError);
        }

        if (_player?.View == view)
        {
            view.Open(path);
        }
    }

    private void AttachView(FFmpegView view)
    {
        AttachView
        (
            new Player
            (
                view, view.Play, view.Pause, view.Seek, () => view.Position, () => view.Duration,
                v => view.Volume = v, v => view.IsMuted = v, v => view.PlaybackRate = v, Unsubscribe
            ), Subscribe
        );

        void Subscribe()
        {
            view.Opened += OnOpened;
            view.Ended += OnEnded;
            view.Failed += OnFailed;
            view.Warning += OnWarning;
        }

        void Unsubscribe()
        {
            view.Opened -= OnOpened;
            view.Ended -= OnEnded;
            view.Failed -= OnFailed;
            view.Warning -= OnWarning;
        }
    }

    private static string? LocalPath(string source)
    {
        if (!Uri.TryCreate(source, UriKind.Absolute, out var uri))
        {
            return source;
        }

        return uri.IsFile ? uri.LocalPath : null;
    }

    /// <summary>
    /// 开始或继续播放当前媒体；当播放视图尚未就绪时记录播放意图，并在就绪后自动开始播放。
    /// </summary>
    public void Play()
    {
        _playing = true;
        if (!_ready || _player is not { } player)
        {
            return;
        }

        try
        {
            player.Play();
        }
        catch (Exception error)
        {
            OnFailed(player.View, error);
        }
    }

    /// <summary>
    /// 暂停播放当前媒体。
    /// </summary>
    public void Pause()
    {
        _playing = false;
        Apply(nameof(Pause), static p => p.Pause());
    }

    /// <summary>
    /// 跳转到指定的播放位置，并保留当前的播放或暂停状态。
    /// </summary>
    /// <param name="position">目标播放位置；小于 <see cref="TimeSpan.Zero"/> 时会被钳制为 <see cref="TimeSpan.Zero"/>。</param>
    public void Seek(TimeSpan position)
    {
        _position = position < TimeSpan.Zero ? TimeSpan.Zero : position;
        Apply(nameof(Seek), p => p.Seek(_position));
    }

    /// <summary>
    /// 暂停播放并将播放位置重置到起点。
    /// </summary>
    public void Stop()
    {
        var player = _player;
        Pause();
        if (player == _player)
        {
            Seek(TimeSpan.Zero);
        }
    }

    private void Apply(string action, Action<Player> change)
    {
        if (!_ready || _player is not { } player)
        {
            return;
        }

        try
        {
            change(player);
        }
        catch (Exception error)
        {
            Warn(action, error);
        }
    }

    private void OnOpened(object? sender, EventArgs e)
    {
        if (_player is not { } player || sender != player.View)
        {
            return;
        }

        _ready = true;
        Volume = _volume;
        if (player != _player)
        {
            return;
        }

        IsMuted = _muted;
        if (player != _player)
        {
            return;
        }

        PlaybackRate = _rate;
        if (player != _player)
        {
            return;
        }

        if (_position > TimeSpan.Zero)
        {
            Seek(_position);
        }

        if (player != _player)
        {
            return;
        }

        if (_playing)
        {
            Play();
        }

        // 回退到备用播放引擎时不重复触发 Opened，避免调用方自动播放已暂停的媒体。
        if (player != _player || _opened)
        {
            return;
        }

        _opened = true;
        try
        {
            Opened?.Invoke(this, e);
        }
        catch (Exception error)
        {
            Warn(nameof(Opened), error);
        }
    }

    private void OnEnded(object? sender, EventArgs e)
    {
        if (sender != _player?.View)
        {
            return;
        }

        _playing = false;
        try
        {
            Ended?.Invoke(this, e);
        }
        catch (Exception error)
        {
            Warn(nameof(Ended), error);
        }
    }

    private void OnFailed(object? sender, Exception error)
    {
        if (_player is not { } player || sender != player.View)
        {
            return;
        }
        if (_automatic && sender is HwndView && HwndView.CanRetry(error) && _source != null &&
            LocalPath(_source) is { } path && File.Exists(path))
        {
            var position = Position;
            if (player != _player)
            {
                return;
            }

            Trace.WriteLine
            (
                $"[MediaPlayerControl][Fallback] Source={_source} Position={position} Playing={_playing} Error={error}"
            );
            _originalError = error;
            ReleaseView();
            if (_originalError != error)
            {
                return;
            }

            try
            {
                OpenFFmpeg(path);
            }
            catch (Exception fallbackError)
            {
                Fail(fallbackError);
            }

            return;
        }
        Fail(error);
    }

    private void OnFallback(Exception error)
    {
        try
        {
            Fallback?.Invoke(this, error);
        }
        catch (Exception handlerError)
        {
            Warn(nameof(Fallback), handlerError);
        }
    }

    private void Fail(Exception error)
    {
        if (_originalError != null)
        {
            error = new AggregateException(_originalError, error);
        }
        Trace.WriteLine($"[MediaPlayerControl][Failed] Source={_source} Error={error}");
        Close();
        if (_player != null || _disposed)
        {
            return;
        }

        try
        {
            Failed?.Invoke(this, error);
        }
        catch (Exception handlerError)
        {
            Warn(nameof(Failed), handlerError);
        }
    }

    private void OnWarning(object? sender, Exception error)
    {
        if (sender == _player?.View)
        {
            Warn(nameof(Warning), error);
        }
    }

    private void Warn(string action, Exception error)
    {
        Trace.WriteLine($"[MediaPlayerControl][{action}] Source={_source} Error={error}");
        try
        {
            Warning?.Invoke(this, error);
        }
        catch (Exception handlerError)
        {
            Trace.WriteLine($"[MediaPlayerControl][WarningHandler] Source={_source} Error={handlerError}");
        }
    }

    private void AttachView(Player player, Action subscribe)
    {
        _player = player;
        subscribe();
        Children.Add(player.View);
    }

    private void ReleaseView()
    {
        if (_player is not { } player)
        {
            return;
        }

        _player = null;
        _ready = false;
        var view = player.View;
        try
        {
            player.Unsubscribe();
        }
        catch (Exception error)
        {
            Warn(nameof(Player.Unsubscribe), error);
        }

        try
        {
            ((IDisposable)view).Dispose();
        }
        catch (Exception error)
        {
            Warn(nameof(Dispose), error);
        }

        try
        {
            Children.Remove(view);
        }
        catch (Exception error)
        {
            Warn(nameof(Children.Remove), error);
        }
    }

    /// <summary>
    /// 释放当前播放视图并重置播放状态，同时保留音量、静音和倍速设置。
    /// </summary>
    /// <remarks>
    /// 必须在 UI 线程上调用。
    /// </remarks>
    public void Close()
    {
        VerifyAccess();
        _source = null;
        _opened = _playing = false;
        _position = TimeSpan.Zero;
        _originalError = null;
        ReleaseView();
    }

    /// <summary>
    /// 永久释放统一播放器控件的播放资源。
    /// </summary>
    /// <remarks>
    /// 必须在 UI 线程上调用。重复调用无副作用。
    /// </remarks>
    public void Dispose()
    {
        VerifyAccess();
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Close();
    }
}
