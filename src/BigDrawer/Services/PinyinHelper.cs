using System.Reflection;
using System.Text;

namespace BigDrawer.Services;

/// <summary>
/// 生成中文文件名的拼音首字母，用于「ydb → 月度报表」这类快速搜索。
/// 用 GB2312 一级汉字按拼音排序的特性反推，不依赖任何第三方库。
/// 若系统拿不到 GB2312（极少见），自动降级为不做拼音匹配。
/// </summary>
public static class PinyinHelper
{
    private static readonly Encoding? Gbk = CreateGbkEncoding();

    // 一级汉字区（0xB0A1 起）的拼音段边界，单位：((高字节-160)*100 + (低字节-160))
    private static readonly int[] Boundaries =
    {
        1601, 1637, 1833, 2078, 2274, 2302, 2433, 2594, 2787, 3106, 3212, 3472,
        3635, 3722, 3730, 3858, 4027, 4086, 4390, 4558, 4684, 4925, 5249, 5600,
    };

    private const string Letters = "abcdefghjklmnopqrstwxyz";

    public static bool Available => Gbk != null;

    public static string GetInitials(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (ch is >= 'a' and <= 'z') { sb.Append(ch); continue; }
            if (ch is >= 'A' and <= 'Z') { sb.Append(char.ToLowerInvariant(ch)); continue; }
            if (ch is >= '0' and <= '9') { sb.Append(ch); continue; }

            if (ch > 0x7F)
            {
                var initial = GetChineseInitial(ch);
                if (initial != '\0') sb.Append(initial);
            }
        }
        return sb.ToString();
    }

    private static char GetChineseInitial(char ch)
    {
        if (Gbk == null) return '\0';
        if (ch is < '\u4E00' or > '\u9FA5') return '\0';

        byte[] bytes;
        try
        {
            bytes = Gbk.GetBytes(ch.ToString());
        }
        catch
        {
            return '\0';
        }

        if (bytes.Length < 2) return '\0';

        var code = (bytes[0] - 160) * 100 + (bytes[1] - 160);
        if (code < Boundaries[0] || code > Boundaries[^1]) return '\0';

        for (var i = Boundaries.Length - 2; i >= 0; i--)
        {
            if (code >= Boundaries[i]) return Letters[i];
        }
        return '\0';
    }

    private static Encoding? CreateGbkEncoding()
    {
        try
        {
            // 通过反射注册代码页提供程序：可用则用，不可用就降级，不引入任何 NuGet 依赖。
            var providerType = Type.GetType("System.Text.CodePagesEncodingProvider, System.Text.Encoding.CodePages", throwOnError: false);
            if (providerType != null)
            {
                var instance = providerType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
                if (instance is EncodingProvider provider)
                {
                    Encoding.RegisterProvider(provider);
                }
            }

            return Encoding.GetEncoding(936);
        }
        catch
        {
            return null;
        }
    }
}
