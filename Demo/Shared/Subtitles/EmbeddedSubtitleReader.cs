using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace MediaPlayerDemo.Subtitles;

/// <summary>
/// 表示媒体容器中的一条内嵌字幕轨道及其字幕条目集合。
/// </summary>
/// <param name="Name">字幕轨道名称；若容器未提供名称，则回退为编解码器标识。</param>
/// <param name="Language">字幕轨道的语言代码；若未知则为 <see langword="null"/>。</param>
/// <param name="Cues">按开始时间升序排列的字幕条目列表。</param>
internal sealed record SubtitleTrack(string Name, string? Language, IReadOnlyList<Cue> Cues);

/// <summary>
/// 从 Matroska（MKV/WebM）与 MP4 媒体容器中提取文本型内嵌字幕轨道。
/// </summary>
internal static partial class EmbeddedSubtitleReader
{
    private static readonly Regex Markup = new
    (
        @"</?(?:b|i|u|s|font|c|v|lang|ruby|rt)(?:[.\s][^<>]*)?>|<[0-9:.]+>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking
    );

    private static readonly Regex Overrides = new(@"\{\\[^{}]*\}", RegexOptions.NonBacktracking);

    /// <summary>
    /// 异步读取指定媒体文件中的所有受支持内嵌字幕轨道。
    /// </summary>
    /// <param name="path">本地媒体文件路径。</param>
    /// <param name="cancellationToken">用于取消读取操作的令牌。</param>
    /// <returns>包含已解析内嵌字幕轨道的只读列表；若容器不受支持或不含受支持轨道，则返回空列表。</returns>
    internal static Task<IReadOnlyList<SubtitleTrack>> LoadAsync
        (string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Task.Run<IReadOnlyList<SubtitleTrack>>
        (
            () =>
            {
                Trace.WriteLine($"[EmbeddedSubtitleReader][Load] Path={path}");
                using var file = new FileStream
                (
                    path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 16384,
                    FileOptions.RandomAccess
                );
                var reader = new Reader(file, cancellationToken);
                var tracks = reader.Load();
                cancellationToken.ThrowIfCancellationRequested();
                Trace.WriteLine($"[EmbeddedSubtitleReader][Loaded] Path={path} Tracks={tracks.Count}");
                return tracks;
            }, cancellationToken
        );
    }

    private static string Clean(string text, bool ass = false)
    {
        if (ass)
        {
            var fields = text.Split(',', text.StartsWith("Dialogue:", StringComparison.OrdinalIgnoreCase) ? 10 : 9);
            text = Overrides.Replace(fields[^1], "").Replace(@"\N", "\n").Replace(@"\n", "\n").Replace(@"\h", " ");
        }
        else
        {
            text = WebUtility.HtmlDecode(Markup.Replace(text, ""));
        }

        return text.Trim('\uFEFF', '\0').ReplaceLineEndings("\n").Trim();
    }

    private readonly record struct Element(long Id, long Start, long End)
    {
        internal long Size => End - Start;
    }

    private sealed partial class Reader(FileStream file, CancellationToken token)
    {
        private readonly List<SubtitleTrack> _tracks = [];
        private readonly long _length = file.Length;
        private const int MaxTextBytes = 1024 * 1024;

        internal IReadOnlyList<SubtitleTrack> Load()
        {
            if (_length < 8)
            {
                return _tracks;
            }

            if (Number(0, 4, _length) == 0x1A45DFA3)
            {
                ReadMatroska();
            }
            else if (FourCC(4, _length) is "ftyp" or "moov" or "mdat" or "free" or "wide" or "skip")
            {
                ReadMp4();
            }

            return _tracks;
        }

        private void AddTrack(string name, string? language, string codec, List<Cue> cues)
        {
            if (cues.Count == 0)
            {
                return;
            }

            token.ThrowIfCancellationRequested();
            Trace.WriteLine
            (
                $"[EmbeddedSubtitleReader][ReadTrack] Codec={codec} Name={name} Language={language} Cues={cues.Count}"
            );
            _tracks.Add
            (
                new SubtitleTrack
                (
                    string.IsNullOrWhiteSpace(name) ? codec : name, language,
                    cues.OrderBy(c => c.Start).ToArray()
                )
            );
        }

        private static InvalidDataException Invalid(long offset, string field) =>
            new($"[EmbeddedSubtitleReader][Read] Offset={offset} Field={field}");

        private void Seek(long offset, long count, long end)
        {
            token.ThrowIfCancellationRequested();
            if (offset < 0 || count < 0 || end > _length || offset > end - count)
            {
                throw Invalid(offset, "Range");
            }

            if (file.Position != offset)
            {
                file.Position = offset;
            }
        }

        private long Number(long offset, int width, long end)
        {
            if (width is < 1 or > 8)
            {
                throw Invalid(offset, "IntegerWidth");
            }

            Seek(offset, width, end);
            Span<byte> bytes = stackalloc byte[8];
            file.ReadExactly(bytes[..width]);
            long value = 0;
            foreach (var b in bytes[..width])
            {
                value = (value << 8) | b;
            }

            return value;
        }

        private string Text(long offset, long count, long end, bool timedText = false)
        {
            if (count > MaxTextBytes)
            {
                throw Invalid(offset, "TextSize");
            }

            Seek(offset, count, end);
            var bytes = new byte[(int)count];
            file.ReadExactly(bytes);
            if (timedText && bytes.AsSpan().StartsWith(Encoding.BigEndianUnicode.Preamble))
            {
                return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            }

            if (timedText && bytes.AsSpan().StartsWith(Encoding.Unicode.Preamble))
            {
                return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            }

            return Encoding.UTF8.GetString(bytes).TrimEnd('\0');
        }
    }
}
