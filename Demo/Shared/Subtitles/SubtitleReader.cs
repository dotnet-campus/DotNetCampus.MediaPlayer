using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MediaPlayerDemo.Subtitles;

/// <summary>
/// 表示单条字幕条目的时间范围与纯文本内容。
/// </summary>
/// <param name="Start">字幕显示的开始时间。</param>
/// <param name="End">字幕显示的结束时间。</param>
/// <param name="Text">去除格式标记后的字幕纯文本。</param>
internal sealed record Cue(TimeSpan Start, TimeSpan End, string Text);

/// <summary>
/// 提供外挂字幕文件的编码检测、读取与解析功能。
/// </summary>
internal static class SubtitleReader
{
    private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    private static readonly Encoding Utf16Le = new UnicodeEncoding(false, false, true);
    private static readonly Encoding Utf16Be = new UnicodeEncoding(true, false, true);

    /// <summary>
    /// 异步读取并解析指定路径的外挂字幕文件。
    /// </summary>
    /// <param name="path">外挂字幕文件的完整路径。</param>
    /// <param name="cancellationToken">用于取消读取与解析操作的令牌。</param>
    /// <returns>按开始时间升序排列的字幕条目列表。</returns>
    internal static async Task<IReadOnlyList<Cue>> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Trace.WriteLine($"[SubtitleReader][Load] Path={path}");
        var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var text = Decode(bytes);
        return new SubtitleParser(text, Path.GetExtension(path), cancellationToken).Parse();
    }

    /// <summary>
    /// 按指定格式扩展名解析外挂字幕文本。
    /// </summary>
    /// <param name="text">字幕全文内容。</param>
    /// <param name="extension">用于识别字幕格式的文件扩展名或格式名称。</param>
    /// <returns>按开始时间升序排列的字幕条目列表。</returns>
    internal static IReadOnlyList<Cue> Parse(string text, string extension)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(extension);
        return new SubtitleParser(text, extension, CancellationToken.None).Parse();
    }

    private static string Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith(Encoding.UTF8.Preamble))
        {
            return Utf8.GetString(bytes[3..]);
        }

        if (bytes.StartsWith(Encoding.Unicode.Preamble))
        {
            return Utf16Le.GetString(bytes[2..]);
        }

        if (bytes.StartsWith(Encoding.BigEndianUnicode.Preamble))
        {
            return Utf16Be.GetString(bytes[2..]);
        }

        // 即使缺少 BOM，UTF-16 编码下的 ASCII 时间轴也会呈现交替出现的零字节。
        var evenZeros = 0;
        var oddZeros = 0;
        for (var i = 0; i + 1 < Math.Min(bytes.Length, 4096); i += 2)
        {
            if (bytes[i] == 0)
            {
                evenZeros++;
            }

            if (bytes[i + 1] == 0)
            {
                oddZeros++;
            }
        }

        if (oddZeros >= 4 && oddZeros > evenZeros * 3)
        {
            return Utf16Le.GetString(bytes);
        }

        if (evenZeros >= 4 && evenZeros > oddZeros * 3)
        {
            return Utf16Be.GetString(bytes);
        }

        if (System.Text.Unicode.Utf8.IsValid(bytes))
        {
            return Utf8.GetString(bytes);
        }

        var gb18030 = CodePagesEncodingProvider.Instance.GetEncoding
                      (
                          54936,
                          EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback
                      )
                      ?? throw new NotSupportedException("GB18030");
        return gb18030.GetString(bytes);
    }
}
