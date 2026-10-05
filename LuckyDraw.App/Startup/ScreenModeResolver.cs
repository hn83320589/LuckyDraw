namespace LuckyDraw.App.Startup;

public enum ScreenMode
{
    /// <summary>雙螢幕:ControlPanelView 放進獨立的 OperatorWindow,DisplayWindow 投影到副螢幕。</summary>
    DualScreen,

    /// <summary>單螢幕:不建立 OperatorWindow,ControlPanelView 改成懸浮面板疊在 DisplayWindow 上。</summary>
    SingleScreen,
}

public sealed record ScreenModeDecision(ScreenMode Mode, int ScreenCount, string Reason);

/// <summary>
/// 決定要用哪一種螢幕模式。優先順序:啟動參數 &gt; 設定檔 &gt; 實際偵測到的螢幕數量。
/// </summary>
/// <remarks>
/// 設定檔本身的讀取與預設產生交給 <see cref="AppSettings"/>;這裡只負責「三個來源怎麼取捨」。
/// </remarks>
public static class ScreenModeResolver
{
    /// <summary>啟動參數:強制單螢幕。</summary>
    public const string SingleScreenArgument = AppSettings.SingleScreenArgument;

    /// <param name="forceSingleScreen">設定檔的「強制單螢幕」值,由 <see cref="AppSettings"/> 讀出。</param>
    public static ScreenModeDecision Resolve(string[] args, bool forceSingleScreen, int screenCount)
    {
        if (args.Any(a => string.Equals(a, SingleScreenArgument, StringComparison.OrdinalIgnoreCase)))
        {
            return new ScreenModeDecision(ScreenMode.SingleScreen, screenCount, $"啟動參數 {SingleScreenArgument}");
        }

        if (forceSingleScreen)
        {
            return new ScreenModeDecision(ScreenMode.SingleScreen, screenCount, "設定檔 強制單螢幕=是");
        }

        return screenCount >= 2
            ? new ScreenModeDecision(ScreenMode.DualScreen, screenCount, $"偵測到 {screenCount} 個螢幕")
            : new ScreenModeDecision(ScreenMode.SingleScreen, screenCount, "只偵測到 1 個螢幕,自動降級");
    }
}
