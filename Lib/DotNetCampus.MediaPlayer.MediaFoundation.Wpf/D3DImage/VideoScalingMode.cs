namespace DotNetCampus.MediaPlayer.MediaFoundation.Wpf;

/// <summary>
/// 表示 D3DImage 播放视图中共享视频表面的视频缩放模式。
/// </summary>
public enum VideoScalingMode
{
    /// <summary>
    /// 使用视频原始像素尺寸创建共享视频表面。
    /// </summary>
    NativeSize,

    /// <summary>
    /// 按视图显示区域的物理像素尺寸等比缩放共享视频表面。
    /// </summary>
    PresentationSize
}
