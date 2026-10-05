using System.IO;

namespace LuckyDraw.App.Startup;

/// <summary>
/// <c>Data\設定.ini</c> 的內容。集中處理這支設定檔的讀取與預設產生 ——
/// 現場人員只要編這一支檔就能改「展示標題」與「螢幕模式」,不必動程式。
/// </summary>
/// <remarks>
/// 格式是最陽春的 <c>鍵=值</c>,一行一組;以 <c>#</c> 或 <c>;</c> 開頭的整行視為註解。
/// 值不做型別轉換,標題直接原字串呈現。
/// </remarks>
public sealed class AppSettings
{
    /// <summary>展示畫面最上方的活動標題。空字串代表不顯示標題。</summary>
    public string Title { get; init; } = DefaultTitle;

    /// <summary>強制單螢幕懸浮面板模式(即使接了兩個螢幕)。</summary>
    public bool ForceSingleScreen { get; init; }

    /// <summary>預設標題。設定檔不存在時會寫進去,現場再自行修改或清空。</summary>
    public const string DefaultTitle = "年終尾牙抽獎";

    private const string TitleKey = "標題";
    private const string ForceSingleScreenKey = "強制單螢幕";

    /// <summary>啟動參數:強制單螢幕。放這裡是為了讓預設檔的說明與 ScreenModeResolver 共用同一個字串。</summary>
    public const string SingleScreenArgument = "--single-screen";

    /// <summary>讀取設定檔。檔案不存在或缺某個鍵時,各欄位回落到預設值。</summary>
    public static AppSettings Load(string settingsFilePath)
    {
        var values = ReadKeyValues(settingsFilePath);

        return new AppSettings
        {
            // 鍵存在(即使值是空字串)就採用 —— 空標題代表現場刻意不顯示標題
            Title = values.TryGetValue(TitleKey, out var title) ? title : DefaultTitle,
            ForceSingleScreen = values.TryGetValue(ForceSingleScreenKey, out var force) && IsTruthy(force),
        };
    }

    /// <summary>設定檔不存在時自動產生一份帶說明的預設值,方便現場直接編輯。</summary>
    public static void EnsureExists(string settingsFilePath)
    {
        if (File.Exists(settingsFilePath))
        {
            return;
        }

        File.WriteAllText(settingsFilePath,
            $"""
            # 尾牙抽獎系統設定檔
            #
            # === 展示標題 ===
            # {TitleKey}=<文字>   展示畫面最上方的金邊標題。臨時要改、或換別的活動,改這一行即可。
            # {TitleKey}=          留空(等號後面不填)代表不顯示標題。
            #
            # === 螢幕模式 ===
            # {ForceSingleScreenKey}=是   強制使用單螢幕懸浮面板模式,即使接了兩個螢幕
            # {ForceSingleScreenKey}=否   依實際螢幕數量自動判斷(預設)
            # 也可以在啟動時加上 {SingleScreenArgument} 參數達到同樣效果,參數優先於本檔案。

            {TitleKey}={DefaultTitle}
            {ForceSingleScreenKey}=否
            """);
    }

    /// <summary>把設定檔解析成鍵/值字典。重複的鍵以最後一次為準。</summary>
    private static Dictionary<string, string> ReadKeyValues(string settingsFilePath)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);

        if (!File.Exists(settingsFilePath))
        {
            return values;
        }

        foreach (var rawLine in File.ReadAllLines(settingsFilePath))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';'))
            {
                continue;
            }

            var separator = line.IndexOf('=');
            if (separator <= 0)
            {
                continue;
            }

            var key = line[..separator].Trim();
            var value = line[(separator + 1)..].Trim();
            values[key] = value;
        }

        return values;
    }

    private static bool IsTruthy(string value) => value is "是" or "TRUE" or "true" or "1" or "Y" or "y";
}
