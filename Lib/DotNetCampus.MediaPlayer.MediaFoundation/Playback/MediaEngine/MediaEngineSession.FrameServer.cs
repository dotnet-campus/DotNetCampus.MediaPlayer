using System.Diagnostics;
using DotNetCampus.MediaPlayer.MediaFoundation.Interop;
using static DotNetCampus.MediaPlayer.MediaFoundation.Interop.MediaEngineNative;

namespace DotNetCampus.MediaPlayer.MediaFoundation;

public sealed partial class MediaEngineSession
{
    /// <summary>
    /// 创建帧服务器模式的 <see cref="MediaEngineSession"/> 实例。
    /// </summary>
    /// <param name="d3d11Device">宿主持有的线程安全 <c>ID3D11Device</c> 指针。</param>
    /// <param name="context">能够将异步通知投递回当前 STA 线程的同步上下文。</param>
    /// <returns>帧服务器模式的 <see cref="MediaEngineSession"/> 实例。</returns>
    /// <remarks>
    /// 播放会话仅借用该 D3D11 设备，宿主应在会话释放后再释放设备。必须在 STA 线程上调用。
    /// </remarks>
    public static MediaEngineSession CreateFrameServer(nint d3d11Device, SynchronizationContext context)
    {
        if (d3d11Device == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(d3d11Device), d3d11Device, null);
        }

        return new MediaEngineSession(0, d3d11Device, context);
    }

    /// <summary>
    /// 在帧服务器模式下，将当前待呈现的视频帧传输到指定的 <c>ID3D11Texture2D</c>。
    /// </summary>
    /// <param name="texture">与创建会话时同一 <c>ID3D11Device</c> 关联的目标 <c>ID3D11Texture2D</c> 指针。</param>
    /// <param name="width">目标渲染区域宽度（像素）。</param>
    /// <param name="height">目标渲染区域高度（像素）。</param>
    /// <returns>若存在新视频帧并成功传输则返回 <see langword="true"/>；若当前没有新帧则返回 <see langword="false"/>。</returns>
    /// <remarks>
    /// 必须在创建播放会话的 STA 线程上调用。
    /// </remarks>
    public bool TransferFrame(nint texture, int width, int height)
    {
        VerifyAccess();
        if (!_frameServer)
        {
            throw new InvalidOperationException(nameof(TransferFrame));
        }

        if (texture == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(texture), texture, null);
        }

        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), width, null);
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), height, null);
        }

        if (!_opened || _failed)
        {
            return false;
        }

        try
        {
            if (_engine.HasVideo() == 0)
            {
                return false;
            }

            var hr = _engine.OnVideoStreamTick(out _);
            Check(hr, nameof(IMFMediaEngine.OnVideoStreamTick));
            if (hr != 0)
            {
                return false;
            }

            var destination = new VideoRect(0, 0, width, height);
            Check(_engine.TransferVideoFrame(texture, 0, destination, 0), nameof(IMFMediaEngine.TransferVideoFrame));
            return true;
        }
        catch (Exception error)
        {
            Trace.WriteLine
            (
                $"[MediaEngine][TransferFrame] Source={_source} Texture={texture} Width={width} Height={height} {error}"
            );
            throw;
        }
    }
}
