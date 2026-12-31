namespace DotNetCampus.MediaPlayer.MediaFoundation.Wpf;

/// <summary>
/// 表示 HWND 播放视图使用的 Media Foundation 播放引擎。
/// </summary>
public enum HwndPlaybackEngine
{
    /// <summary>
    /// 使用 MediaEngine 播放引擎。
    /// </summary>
    MediaEngine,

    /// <summary>
    /// 使用 MFPlay 播放引擎。
    /// </summary>
    MfPlay
}
