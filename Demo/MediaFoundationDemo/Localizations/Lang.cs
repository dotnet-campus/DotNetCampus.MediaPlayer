using DotNetCampus.Localizations;

namespace MediaPlayerDemo;

/// <summary>
/// 提供 MediaFoundationDemo 的本地化文本配置。
/// </summary>
[LocalizedConfiguration(Default = "zh-Hans", EnsureKeysIdentical = true, NotificationMode = NotificationMode.InitOnly)]
internal static partial class Lang;
