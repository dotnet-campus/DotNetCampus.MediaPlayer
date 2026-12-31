namespace DotNetCampus.MediaPlayer.MediaFoundation;

/// <summary>
/// 表示基于 Media Foundation 的单媒体源播放会话。
/// </summary>
/// <remarks>
/// 播放会话借用调用方提供的播放窗口，不负责窗口的生命周期管理。
/// 所有成员调用及 <see cref="IDisposable.Dispose"/> 均必须在创建会话的 STA 线程上执行。
/// </remarks>
public interface IMediaSession : IDisposable
{
    /// <summary>
    /// 媒体加载完成并可开始播放时发生。
    /// </summary>
    event EventHandler? Opened;

    /// <summary>
    /// 媒体播放到达末尾时发生。
    /// </summary>
    event EventHandler? Ended;

    /// <summary>
    /// 媒体打开失败或播放过程中发生不可恢复的播放失败时发生。
    /// </summary>
    event EventHandler<Exception>? Failed;

    /// <summary>
    /// 发生不影响整体播放会话继续运行的局部故障警告时发生。
    /// </summary>
    event EventHandler<Exception>? Warning;

    /// <summary>
    /// 获取当前播放位置。
    /// </summary>
    TimeSpan Position { get; }

    /// <summary>
    /// 获取媒体时长；若时长未知或为无限流，则返回 <see langword="null"/>。
    /// </summary>
    TimeSpan? Duration { get; }

    /// <summary>
    /// 获取或设置音量。
    /// </summary>
    double Volume { get; set; }

    /// <summary>
    /// 获取或设置是否静音。
    /// </summary>
    bool IsMuted { get; set; }

    /// <summary>
    /// 获取或设置倍速。
    /// </summary>
    double PlaybackRate { get; set; }

    /// <summary>
    /// 异步打开指定媒体源。
    /// </summary>
    /// <param name="source">本地文件路径或媒体 URI。</param>
    /// <remarks>
    /// 每个播放会话仅允许打开一次；如需切换媒体源，应释放当前会话并创建新会话。
    /// </remarks>
    void Open(string source);

    /// <summary>
    /// 开始或继续播放。
    /// </summary>
    void Play();

    /// <summary>
    /// 暂停播放。
    /// </summary>
    void Pause();

    /// <summary>
    /// 将播放位置跳转到指定时间。
    /// </summary>
    /// <param name="position">目标播放位置。</param>
    void Seek(TimeSpan position);

    /// <summary>
    /// 按播放窗口客户区的物理像素尺寸更新视频显示区域。
    /// </summary>
    /// <param name="width">客户区宽度（物理像素）。</param>
    /// <param name="height">客户区高度（物理像素）。</param>
    void Resize(int width, int height);
}
