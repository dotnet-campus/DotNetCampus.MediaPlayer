using System.Diagnostics;
using System.IO;
using System.Runtime.ExceptionServices;

namespace MediaPlayerDemo;

/// <summary>
/// 将当前运行会话的 <see cref="Trace"/> 输出写入本地文件的会话日志监听器。
/// </summary>
/// <param name="fileName">会话日志文件的完整路径。</param>
internal sealed class SessionLog(string fileName) : TraceListener
{
    private readonly StreamWriter _writer = new
        (new FileStream(fileName, FileMode.CreateNew, FileAccess.Write, FileShare.Read));

    private ExceptionDispatchInfo? _failure;

    /// <summary>
    /// 获取会话日志文件的完整路径。
    /// </summary>
    internal string FileName => fileName;

    /// <inheritdoc />
    public override void Write(string? message) => Append(message, false);

    /// <inheritdoc />
    public override void WriteLine(string? message) => Append(message, true);

    private void Append(string? message, bool line)
    {
        lock (_writer)
        {
            if (_failure != null)
            {
                return;
            }

            try
            {
                if (line)
                {
                    _writer.WriteLine(message);
                }
                else
                {
                    _writer.Write(message);
                }
            }
            catch (Exception error) when
                (error is IOException or ObjectDisposedException or UnauthorizedAccessException)
            {
                // 不在 Trace 回调中递归写日志，用户查看日志时再报告写入失败。
                _failure = ExceptionDispatchInfo.Capture(error);
            }
        }
    }

    /// <inheritdoc />
    public override void Flush()
    {
        lock (_writer)
        {
            _failure?.Throw();
            _writer.Flush();
        }
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            lock (_writer)
            {
                _writer.Dispose();
            }

            _failure?.Throw();
        }

        base.Dispose(disposing);
    }
}
