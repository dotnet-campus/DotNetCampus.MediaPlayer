using System;
using System.Runtime.InteropServices;

namespace DotNetCampus.MediaPlayer.WpfFFmpeg;

/// <summary>
/// 表示本地音频输出设备的抽象基类。
/// </summary>
/// <remarks>
/// 实例仅供单线程使用；所有帧计数单位均为设备帧，且 <see cref="Write(ReadOnlySpan{short})"/> 返回前必须完成输入数据的复制。
/// </remarks>
internal abstract class AudioDevice : IDisposable
{
    internal const int Rate = 48000;
    internal const int BlockFrames = Rate / 50;
    protected const int BlockAlign = 2 * sizeof(short);
    protected const int BufferCount = 4;

    internal abstract int WritableFrames { get; }
    internal abstract long PlayedFrames { get; }
    internal abstract void Write(ReadOnlySpan<short> samples);
    internal abstract void Start();
    internal abstract void Stop();
    internal abstract void Reset();

    /// <summary>
    /// 在创建设备的线程上释放音频设备及其缓冲资源。
    /// </summary>
    public abstract void Dispose();

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    protected struct WaveFormat
    {
        internal ushort FormatTag, Channels;
        internal uint SamplesPerSecond, BytesPerSecond;
        internal ushort FrameBytes, BitsPerSample, ExtraSize;
    }

    protected static WaveFormat Format => new()
    {
        FormatTag = 1, Channels = 2, SamplesPerSecond = Rate, BytesPerSecond = Rate * BlockAlign,
        FrameBytes = BlockAlign, BitsPerSample = 16
    };
}
