namespace BigDrawer.Services;

/// <summary>
/// 按「名称关键词 + 安装路径特征」把已安装应用归到一级分类。
/// 只做启发式判断，判断不出来就返回 null（留在「全部」里）。
/// </summary>
public static class AppClassifier
{
    private static readonly string[] Games =
    {
        "steam", "epic games", "battle.net", "战网", "wegame", "uplay", "ubisoft connect",
        "ea app", "ea desktop", "gog galaxy", "游戏", "game",
        "英雄联盟", "league of legends", "守望先锋", "overwatch", "apex", "暗黑破坏神", "diablo",
        "魔兽", "warcraft", "星际争霸", "starcraft", "炉石", "hearthstone", "原神", "genshin",
        "崩坏", "绝区零", "王者荣耀", "和平精英", "pubg", "csgo", "cs2", "counter-strike", "dota",
        "minecraft", "我的世界", "warframe", "星际战甲", "destiny", "命运2", "解限机", "喋血复仇",
        "human fall flat", "人类一败涂地", "dead cells", "死亡细胞", "胡闹厨房", "overcooked",
        "黎明杀机", "dead by daylight", "艾尔登法环", "elden ring", "赛博朋克", "cyberpunk",
        "极限竞速", "forza", "微软飞行", "flight simulator", "最终幻想", "剑网3", "天涯明月刀",
        "逆水寒", "永劫无间", "naraka", "加速器", "迅游", "雷神", "uu加速", "奇游", "小黑盒",
        "3dm", "游侠", "steam++", "watt toolkit",
    };

    private static readonly string[] Chats =
    {
        "微信", "wechat", "weixin", "钉钉", "dingtalk", "telegram", "discord", "slack",
        "飞书", "feishu", "lark", "企业微信", "whatsapp", "skype", "teams", "zoom",
        "腾讯会议", "voov", "yy语音", "kook", "开黑啦",
    };

    /// <summary>太短的关键词容易误伤（如 "tim" 命中 "optimize"），要求出现在名称开头。</summary>
    private static readonly string[] ChatsShort = { "qq", "yy", "tim", "line" };

    private static readonly string[] Works =
    {
        "word", "excel", "powerpoint", "office", "wps", "outlook", "onenote", "visio",
        "acrobat", "pdf", "notepad++", "sublime", "vscode", "visual studio", "jetbrains",
        "intellij", "pycharm", "webstorm", "eclipse", "android studio", "sourcetree",
        "tortoisegit", "postman", "xshell", "putty", "finalshell", "navicat", "dbeaver",
        "mysql", "redis", "docker", "adobe", "photoshop", "illustrator", "premiere",
        "after effects", "autocad", "solidworks", "matlab", "嘉立创", "eda", "keil",
        "altium", "proteus", "multisim", "modbus", "串口", "python", "node.js", "typora",
        "obsidian", "notion", "语雀", "邮件", "foxmail", "网易邮箱", "winrar", "7-zip",
        "bandizip", "坚果云", "百度网盘", "阿里云盘",
    };

    public static string? Classify(InstalledApp app)
    {
        var name = app.Name.ToLowerInvariant();
        var launch = (app.ExePath ?? app.LaunchPath ?? "").ToLowerInvariant();

        // 安装/启动路径本身就带平台特征，最可靠
        if (launch.StartsWith("steam:")
            || launch.Contains("steamapps")
            || launch.Contains("\\steam\\")
            || launch.Contains("\\epic games\\")
            || launch.Contains("\\battle.net\\")
            || launch.Contains("\\wegame\\")
            || launch.Contains("\\ubisoft")
            || launch.Contains("\\electronic arts\\"))
        {
            return "games";
        }

        if (Matches(name, Games)) return "games";

        foreach (var shortKeyword in ChatsShort)
        {
            if (name == shortKeyword
                || name.StartsWith(shortKeyword + " ", StringComparison.Ordinal)
                || name.StartsWith(shortKeyword + "(", StringComparison.Ordinal)
                || name.StartsWith(shortKeyword + "（", StringComparison.Ordinal))
            {
                return "chat";
            }
        }

        if (Matches(name, Chats)) return "chat";
        if (Matches(name, Works)) return "work";

        return null;
    }

    private static bool Matches(string name, string[] keywords)
        => keywords.Any(k => name.Contains(k, StringComparison.Ordinal));
}
