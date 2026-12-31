using System.Runtime.InteropServices;

namespace DotNetCampus.MediaPlayer.MediaFoundation;

/// <summary>
/// 表示 MediaEngine 报告的原生媒体错误，保留 <c>MF_MEDIA_ENGINE_EVENT_ERROR</c> 的媒体错误码与原始 HRESULT。
/// </summary>
public sealed class MediaEngineException : COMException
{
    internal MediaEngineException(uint mediaErrorCode, int hResult)
        : base($"MF_MEDIA_ENGINE_EVENT_ERROR: {mediaErrorCode}, 0x{hResult:X8}", hResult)
    {
        MediaErrorCode = mediaErrorCode;
    }

    /// <summary>
    /// 获取 MediaEngine 报告的 <c>MF_MEDIA_ENGINE_ERR</c> 媒体错误码。
    /// </summary>
    public uint MediaErrorCode { get; }

    /// <summary>
    /// 获取一个值，指示该错误是否表示媒体加载或播放被中止（<c>MF_MEDIA_ENGINE_ERR_ABORTED</c>）。
    /// </summary>
    public bool IsAborted => MediaErrorCode == 1;
}
