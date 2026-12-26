using System.IO;

namespace BigDrawer.Services;

/// <summary>仅在设置了 BIGDRAWER_TRACE=1 时写日志，正式运行零开销、零文件。</summary>
public static class DebugLog
{
    private static readonly object Gate = new();
    private static readonly string? FilePath = Resolve();

    public static void Write(string message)
    {
        if (FilePath == null) return;

        try
        {
            lock (Gate)
            {
                File.AppendAllText(FilePath, $"{DateTime.Now:HH:mm:ss.fff}  {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // 日志失败不能影响主流程
        }
    }

    private static string? Resolve()
    {
        if (Environment.GetEnvironmentVariable("BIGDRAWER_TRACE") != "1") return null;

        var dir = Environment.GetEnvironmentVariable("BIGDRAWER_HOME") ?? AppContext.BaseDirectory;
        try
        {
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "trace.log");
        }
        catch
        {
            return null;
        }
    }
}
