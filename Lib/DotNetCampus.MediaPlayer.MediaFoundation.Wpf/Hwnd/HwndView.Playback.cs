using System.Windows.Threading;

namespace DotNetCampus.MediaPlayer.MediaFoundation.Wpf;

public sealed partial class HwndView
{
    /// <summary>
    /// 表示单次打开媒体所对应的播放会话状态与恢复上下文。
    /// </summary>
    /// <remarks>
    /// 每次打开媒体时固定播放引擎，后续恢复播放会话时不再重新读取视图上的 <see cref="PlaybackEngine"/> 配置。
    /// </remarks>
    private sealed class Playback(string source, HwndPlaybackEngine playbackEngine)
    {
        internal readonly string Source = source;
        internal readonly HwndPlaybackEngine PlaybackEngine = playbackEngine;
        internal IMediaSession? Session;
        internal DispatcherTimer? Delay;
        internal List<Exception>? Errors;
        internal string? StreamPath;
        internal Exception? PrimaryError;
        internal bool Ready, Notified, Playing, Muted;
        internal double Volume = 1, Rate = 1;
        internal TimeSpan Position;
        internal TimeSpan? SeekTarget;
        internal TimeSpan? Duration;
    }

    private Playback? _playback;

    private Playback Current
    {
        get
        {
            VerifyAccess();
            return _playback ?? throw new InvalidOperationException(nameof(Open));
        }
    }

    private void OpenSession(Playback playback)
    {
        try
        {
            var context = new DispatcherSynchronizationContext(Dispatcher);
            IMediaSession session = playback.PlaybackEngine == HwndPlaybackEngine.MfPlay
                ? new MfPlaySession(Handle, context)
                : new MediaEngineSession(Handle, context);
            if (playback != _playback)
            {
                session.Dispose();
                return;
            }

            playback.Session = session;
            session.Opened += OnOpened;
            session.Ended += OnEnded;
            session.Failed += OnFailed;
            session.Warning += OnWarning;
            if (session is MediaEngineSession engine)
            {
                engine.VideoSizeChanged += OnVideoSizeChanged;
            }

            if (playback.StreamPath is { } path)
            {
                ((MediaEngineSession)session).OpenFileStream(path);
            }
            else
            {
                session.Open(playback.Source);
            }
        }
        catch (Exception error)
        {
            if (TryRecover(playback, error))
            {
                return;
            }

            throw;
        }
    }

    private void ReleaseSession(Playback playback)
    {
        var session = playback.Session;
        playback.Session = null;
        playback.Ready = false;
        try
        {
            session?.Dispose();
        }
        catch (Exception error)
        {
            ReportWarning(nameof(Close), error);
        }
    }

    private void SetPlaying(bool playing)
    {
        var playback = Current;
        playback.Playing = playing;
        if (!playback.Ready || playback.Session is not { } session)
        {
            return;
        }

        try
        {
            if (playing)
            {
                session.Play();
            }
            else
            {
                session.Pause();
            }
        }
        catch (Exception error) when (IsEndpointBusy(error))
        {
            OnFailed(session, error);
        }
    }

    /// <summary>
    /// 处理底层播放会话打开完成事件，并在恢复场景下回放已缓存的播放状态。
    /// </summary>
    /// <remarks>
    /// 播放会话在 <see cref="Dispatcher"/> 上派发事件，并将订阅者抛出的异常转换为局部故障警告（Warning）。
    /// </remarks>
    private void OnOpened(object? sender, EventArgs e)
    {
        if (_playback is not { Session: { } session } playback || sender != session)
        {
            return;
        }

        playback.Ready = true;
        playback.PrimaryError = null;
        ResizeVideo();
        if (session != _playback?.Session)
        {
            return;
        }

        try
        {
            if (playback.Muted)
            {
                RestoreSetting(session, () => session.IsMuted = true);
            }

            if (playback.Volume != 1)
            {
                RestoreSetting(session, () => session.Volume = playback.Volume);
            }

            if (playback.Rate != 1)
            {
                RestoreSetting(session, () => session.PlaybackRate = playback.Rate);
            }

            if (playback.Position > TimeSpan.Zero)
            {
                RestoreSetting(session, () => session.Seek(playback.Position));
            }

            if (session != _playback?.Session)
            {
                return;
            }

            if (playback.Playing)
            {
                session.Play();
            }
        }
        catch (Exception error)
        {
            OnFailed(session, error);
            return;
        }

        if (session != _playback?.Session || playback.Notified)
        {
            return;
        }

        playback.Notified = true;
        Opened?.Invoke(this, e);
    }

    private void RestoreSetting(IMediaSession session, Action restore)
    {
        if (session != _playback?.Session)
        {
            return;
        }

        try
        {
            restore();
        }
        catch (Exception error) when (!IsEndpointBusy(error))
        {
            ReportWarning(nameof(RestoreSetting), error);
        }
    }

    private void OnEnded(object? sender, EventArgs e)
    {
        if (_playback is not { } playback || sender != playback.Session)
        {
            return;
        }

        playback.Playing = false;
        Ended?.Invoke(this, e);
    }
}
