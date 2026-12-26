using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using BigDrawer.Models;

namespace BigDrawer.Services;

/// <summary>收纳库的加载 / 原子保存。数据落在本机，不发任何网络请求。</summary>
public sealed class LibraryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
        PropertyNameCaseInsensitive = true,
    };

    public LibraryStore(string? rootDir = null)
    {
        RootDir = rootDir ?? ResolveRootDirectory();
        Directory.CreateDirectory(RootDir);
        DebugLog.Write("数据目录: " + RootDir);
    }

    public string RootDir { get; }

    public string DataFile => Path.Combine(RootDir, "library.json");

    public string IconCacheDir => Path.Combine(RootDir, "icons");

    public LibraryData Data { get; private set; } = new();

    private static string ResolveRootDirectory()
    {
        // 1) 开发 / 沙箱环境下允许指定目录
        var custom = Environment.GetEnvironmentVariable("BIGDRAWER_HOME");
        if (!string.IsNullOrWhiteSpace(custom))
        {
            Directory.CreateDirectory(custom);
            return custom;
        }

        // 2) 便携模式：程序目录放了 portable.flag，数据就跟着程序走，整个文件夹可拷走
        var portableFlag = Path.Combine(AppContext.BaseDirectory, "portable.flag");
        if (File.Exists(portableFlag))
        {
            var portableDir = Path.Combine(AppContext.BaseDirectory, "data");
            Directory.CreateDirectory(portableDir);
            return portableDir;
        }

        // 3) 安装版：用户目录
        foreach (var candidate in new[]
                 {
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "大抽屉"),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "大抽屉"),
                 })
        {
            try
            {
                Directory.CreateDirectory(candidate);
                return candidate;
            }
            catch
            {
                // 换下一个候选位置。
            }
        }

        // 4) 兜底：程序目录（例如从只读位置启动）
        var fallback = Path.Combine(AppContext.BaseDirectory, "data");
        Directory.CreateDirectory(fallback);
        return fallback;
    }

    public void Load()
    {
        Data = new LibraryData();
        if (!File.Exists(DataFile)) return;

        try
        {
            var json = File.ReadAllText(DataFile);
            Data = JsonSerializer.Deserialize<LibraryData>(json, JsonOptions) ?? new LibraryData();
        }
        catch
        {
            // 索引损坏时保留坏文件备份，避免用户整理成果被静默清除。
            try
            {
                File.Copy(DataFile, DataFile + ".broken", overwrite: true);
            }
            catch
            {
                // 备份失败也不影响启动。
            }
        }
    }

    public void Save()
    {
        var temp = DataFile + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(Data, JsonOptions));
        File.Move(temp, DataFile, overwrite: true);
    }
}
