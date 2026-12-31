using System.Diagnostics;
using System.Runtime.InteropServices;
using DotNetCampus.MediaPlayer.MediaFoundation.Interop;
using static DotNetCampus.MediaPlayer.MediaFoundation.Interop.MediaEngineNative;

namespace DotNetCampus.MediaPlayer.MediaFoundation;

public sealed partial class MediaEngineSession
{
    private volatile Notify? _notify;
    private volatile Exception? _notificationError;

    /// <summary>
    /// 首次收到 <c>MF_MEDIA_ENGINE_EVENT_CANPLAY</c> 通知时发生，表示媒体已就绪，可开始播放。
    /// </summary>
    public event EventHandler? Opened;

    /// <summary>
    /// 媒体播放到达末尾时发生。
    /// </summary>
    public event EventHandler? Ended;

    /// <summary>
    /// 原生视频尺寸或视频格式发生变化时发生。
    /// </summary>
    public event EventHandler? VideoSizeChanged;

    /// <summary>
    /// 发生原生媒体播放失败时发生，交由调用方决定后续处理或引擎切换策略。
    /// </summary>
    public event EventHandler<Exception>? Failed;

    /// <summary>
    /// 发生局部流渲染故障、事件通知异常或订阅者异常时发生，不代表播放会话失败。
    /// </summary>
    public event EventHandler<Exception>? Warning;

    /// <summary>
    /// 获取同步上下文拒绝投递或 <see cref="Warning"/> 事件处理器抛出异常时保留的最近一次异常。
    /// </summary>
    /// <remarks>
    /// 此属性可从任意线程读取。
    /// </remarks>
    public Exception? NotificationError => _notificationError;

    private enum EngineEvent : uint
    {
        Error = 5,
        CanPlay = 14,
        Ended = 19,
        FormatChange = 1000,
        StreamRenderingError = 1014
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class Notify(MediaEngineSession session) : IMFMediaEngineNotify
    {
        int IMFMediaEngineNotify.EventNotify(uint code, nuint param1, uint param2)
        {
            var kind = (EngineEvent)code;
            if (session._disposed || session._notify != this || kind is not (EngineEvent.Error or EngineEvent.CanPlay
                    or EngineEvent.Ended or EngineEvent.FormatChange or EngineEvent.StreamRenderingError))
            {
                return 0;
            }

            try
            {
                session._context.Post
                (
                    static state =>
                    {
                        var (owner, notify, kind, first, second) =
                            ((MediaEngineSession, Notify, EngineEvent, nuint, uint))state!;
                        if (owner._notify == notify)
                        {
                            owner.Dispatch(kind, first, second);
                        }
                    }, (session, this, kind, param1, param2)
                );
                return 0;
            }
            catch (Exception error)
            {
                session._notificationError = new InvalidOperationException
                    ($"SynchronizationContext.Post: {kind}, {param1}, 0x{param2:X8}", error);
                Trace.WriteLine
                (
                    $"[MediaEngine][EventNotify] Source={session._source} Event={kind} Param1={param1} Param2={param2} {error}"
                );
                return error.HResult < 0 ? error.HResult : unchecked((int)0x80004005);
            }
        }
    }

    private void Dispatch(EngineEvent kind, nuint param1, uint param2)
    {
        if (_disposed || _failed)
        {
            return;
        }

        try
        {
            VerifyAccess();
            Trace.WriteLine($"[MediaEngine][{kind}] Source={_source} Param1={param1} Param2={param2}");
            switch (kind)
            {
                case EngineEvent.CanPlay when !_opened:
                    _opened = true;
                    _audioErrors = null;
                    Opened?.Invoke(this, EventArgs.Empty);
                    break;
                case EngineEvent.Ended:
                    Ended?.Invoke(this, EventArgs.Empty);
                    break;
                case EngineEvent.FormatChange when param1 == 0:
                    VideoSizeChanged?.Invoke(this, EventArgs.Empty);
                    break;
                case EngineEvent.Error:
                    var failure = new MediaEngineException(unchecked((uint)param1), unchecked((int)param2));
                    if (!TryRecoverOpen(failure))
                    {
                        Fail(_opened ? failure : _compatibility.Combine(failure));
                    }

                    break;
                case EngineEvent.StreamRenderingError:
                    ReportWarning
                    (
                        new InvalidOperationException($"MF_MEDIA_ENGINE_EVENT_STREAMRENDERINGERROR: {param1}, {param2}")
                    );
                    break;
            }
        }
        catch (Exception error)
        {
            ReportWarning(error);
        }
    }

    private void Fail(Exception error)
    {
        if (_disposed || _failed)
        {
            return;
        }

        _failed = true;
        if (_audioErrors != null)
        {
            error = new AggregateException([.. _audioErrors, error]);
        }

        Trace.WriteLine($"[MediaEngine][Failed] Source={_source} NativeSource={_nativeSource} {error}");
        try
        {
            Failed?.Invoke(this, error);
        }
        catch (Exception handlerError)
        {
            ReportWarning(handlerError);
        }
    }

    private void ReportWarning(Exception error)
    {
        Trace.WriteLine($"[MediaEngine][Warning] Source={_source} {error}");
        var handler = Warning;
        if (handler == null)
        {
            _notificationError = error;
            return;
        }

        try
        {
            handler(this, error);
        }
        catch (Exception handlerError)
        {
            _notificationError = new AggregateException(nameof(Warning), error, handlerError);
            Trace.WriteLine($"[MediaEngine][Warning] Source={_source} {handlerError}");
        }
    }
}
