using MediaPlayerDemo.Subtitles;

namespace FFmpegDemo;

/// <summary>
/// 提供按播放位置查询字幕条目的辅助方法。
/// </summary>
internal static class SubtitleCue
{
    /// <summary>
    /// 在按开始时间排序的字幕条目列表中查找指定播放位置对应的字幕文本。
    /// </summary>
    /// <param name="cues">按开始时间升序排列的字幕条目列表。</param>
    /// <param name="position">当前播放位置。</param>
    /// <returns>命中的字幕文本；若当前位置无有效字幕，则返回 <see cref="string.Empty"/>。</returns>
    internal static string At(IReadOnlyList<Cue> cues, TimeSpan position)
    {
        int left = 0, right = cues.Count;
        while (left < right)
        {
            int middle = left + (right - left) / 2;
            if (cues[middle].Start <= position)
            {
                left = middle + 1;
            }
            else
            {
                right = middle;
            }
        }

        return left > 0 && position < cues[left - 1].End ? cues[left - 1].Text : string.Empty;
    }
}
