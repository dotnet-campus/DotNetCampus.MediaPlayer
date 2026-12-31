# 播放设计

## Media Foundation 与 FFmpeg 的边界

`MediaFoundation`、`MediaFoundation.Wpf`、`MediaFoundationDemo`、`SparkChecks` 及它们各自的测试不允许以任何方式依赖或调用 FFmpeg（包括托管绑定、原生库、外部进程或回退逻辑）。跨引擎对照测试可以用 FFmpeg 读取原始样本来比对结果，但不能把 FFmpeg 的输出交给 Media Foundation 播放。

只有 `MediaPlayerControl` 在 `Automatic` 模式下会回退到 FFmpeg。`AllInOneWpf` 只是把源码合到一个程序集里编译，不改变这个边界；手动指定 `MediaFoundation` 时，只有 FFmpeg 能播的文件依然按失败处理。

## 引擎组合与回退

Media Foundation 和 FFmpeg 各自独立管理会话、时钟、渲染和资源，`MediaPlayerControl` 只负责承载当前视图并转发调用与状态。

本地文件优先直接按原路径交给系统打开。Media Foundation 识别不了字节流时，会进入兼容处理：按文件内容识别动画 GIF 和包含 Sorenson Spark 视频的 FLV、SWF，在后台转成临时 MP4 后交回原引擎播放；会话关闭或释放时取消转码并删掉临时文件。

`HwndView`（MediaEngine）在失败时还会尝试用文件字节流重开一次。`MediaPlayerControl` 的跨引擎自动回退每次打开最多触发一次，切换时会保留播放位置和播放/暂停意图；主动取消、关闭或过期会话的回调不会触发回退。

## 关键行为约定

- `Opened` 表示媒体已就绪可以控制，与开始播放、首帧呈现（`FirstFramePresented`）各自独立触发。
- `Stop` 保留当前媒体源并回到起点，再次 `Play` 不需要重新 `Open`。
- `Duration` 为 `null` 表示未知时长，与 `TimeSpan.Zero` 区分。
- 自然结束（`Ended`）、主动停止（`Stop`）与失败（`Failed`）分别处理。
- 局部操作出错或可降级故障通过 `Warning` 通知，尽量让可播的音视频流继续；所有兼容尝试或回退都失败时通过 `Failed` 一次性抛出，保留完整的异常链。
- 诊断日志通过 `Trace` 输出，统一用 `[模块][操作]` 前缀和 PascalCase 字段，记录实际参数与结果，不在写日志时做额外的文件读写。
