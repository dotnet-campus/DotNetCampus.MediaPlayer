using DotNetCampus.Localizations;

namespace FFmpegDemo;

/// <summary>
/// 提供 FFmpegDemo 的本地化文本配置。
/// </summary>
[LocalizedConfiguration(Default = "zh-Hans", EnsureKeysIdentical = true, NotificationMode = NotificationMode.InitOnly)]
internal static partial class Lang;
