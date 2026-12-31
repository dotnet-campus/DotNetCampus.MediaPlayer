# 播放设计

## 绝对门禁：Media Foundation 禁止引入 FFmpeg

`MediaFoundation`、`MediaFoundation.Wpf`、`MediaFoundationDemo`、`SparkChecks` 及其独立测试禁止直接或间接依赖、加载或调用 FFmpeg，涵盖源码、托管绑定、原生库、依赖 FFmpeg 的解码组件、外部进程、预处理以及故障回退。隔离的对照测试可使用 FFmpeg 读取原始样本进行比对，但不得将转换结果提供给 Media Foundation 播放。

仅统一播放器控件 `MediaPlayerControl` 允许在自动模式下显式回退到独立的 FFmpeg 引擎。`AllInOneWpf` 合并编译不改变该边界；显式指定 Media Foundation 时，仅 FFmpeg 能播放的样本仍记为 Media Foundation 失败。违反此门禁的变更不得合并。

## 组合边界

两个 WPF 播放视图库各自独立管理播放会话、时钟、渲染与资源释放。`MediaPlayerControl` 承载当前视图，转发操作与已确认的状态；各引擎之间共享的是操作语义，具体类型由各库自行定义。

本地文件优先按原始路径打开。系统无法识别字节流时，`MediaEngineSession` 与 `MfPlaySession` 共用兼容输入处理：按内容特征识别动画 GIF 及包含 Sorenson Spark 视频的 FLV、SWF，在后台转码生成临时 MP4 后交回原引擎播放。为尽量保留可播放内容，允许由此带来的额外打开耗时、临时磁盘占用与有损编码开销；关闭或释放会话时取消转码并清理临时文件。

`HwndView`（MediaEngine）在失败时还可通过新会话尝试以文件字节流打开。自动模式下跨引擎回退至多触发一次，期间保留播放位置与播放/暂停意图；主动取消、关闭以及过期回调不触发回退。

## 公共操作

| 操作 | 可观察结果 |
| --- | --- |
| `Open` | 打开媒体。`Opened` 表示已可控制播放，与开始播放、首帧呈现（`FirstFramePresented`）分别确认。 |
| `Play` / `Pause` | 从当前位置开始或继续播放；`Pause` 保留当前播放位置。 |
| `Seek` | 对可定位媒体跳转，保留当前的播放或暂停意图；播放位置以实际反馈为准。 |
| `Stop` | 保留媒体源并回到起点，再次播放无需重新打开。 |
| `Close` | 释放当前媒体资源，之后仍可再次调用 `Open`。 |
| `Dispose` | 结束生命周期并释放全部自有资源。 |

音量（`Volume`）、静音（`IsMuted`）与倍速（`PlaybackRate`）属于播放设置。播放位置（`Position`）、媒体时长（`Duration`）与状态均以当前会话为准，未知时长（`null`）与零时长（`TimeSpan.Zero`）必须区分；自然结束（`Ended`）、主动停止（`Stop`）与播放失败（`Failed`）分别通知。

## 失败与诊断

原生回调、后台任务和界面事件均在各自的业务边界内捕获异常。局部故障通过 `Warning` 通知，尽量维持可用的音视频流；兼容尝试或回退均失败时通过 `Failed` 一次性上报，并保留各阶段失败的异常链。

在操作发生处记录实际参数与结果；原始输入与原生调用参数不同时分别保留，完整记录本地媒体路径、字幕路径与异常文本。日志统一采用 `[模块][操作]` 前缀和 PascalCase 字段，避免在写日志时引入额外文件访问或字符串特征分析。
