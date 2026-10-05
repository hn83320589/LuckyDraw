using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace LuckyDraw.App.Infrastructure;

/// <summary>系統層級熱鍵的識別碼,同時作為 RegisterHotKey 的 id。</summary>
public enum AppHotKey
{
    /// <summary>F1:切換操作面板顯示/隱藏(單螢幕懸浮模式使用)。</summary>
    TogglePanel = 1,

    /// <summary>F2:開始抽獎。</summary>
    StartDraw = 2,

    /// <summary>F3:確認。</summary>
    Confirm = 3,

    /// <summary>F4:重抽。</summary>
    Redraw = 4,
}

/// <summary>
/// 用 Win32 RegisterHotKey 註冊系統層級熱鍵。
/// </summary>
/// <remarks>
/// 刻意不使用視窗內的 KeyDown:現場燈光昏暗,焦點很可能意外落到桌面或工作列,
/// 那時 WPF 的 KeyDown 完全收不到按鍵。系統層級熱鍵不受焦點影響。
/// 代價是這些鍵在整台機器上都會被本程式攔截,所以只註冊 F1~F4,不註冊 Esc
/// (全域攔截 Esc 會讓現場其他程式無法正常操作)。
/// </remarks>
public sealed class GlobalHotKeyService : IDisposable
{
    private const int WmHotKey = 0x0312;

    /// <summary>沒有任何輔助鍵(Ctrl/Alt/Shift)。</summary>
    private const uint ModNone = 0x0000;

    /// <summary>長按不重複觸發,避免現場手按著不放連續抽獎。</summary>
    private const uint ModNoRepeat = 0x4000;

    private readonly IntPtr _windowHandle;
    private readonly HwndSource _source;
    private readonly List<AppHotKey> _registered = [];
    private bool _disposed;

    /// <summary>宿主視窗必須已經 SourceInitialized(有 HWND)才能建立。</summary>
    public GlobalHotKeyService(Window hostWindow)
    {
        ArgumentNullException.ThrowIfNull(hostWindow);

        _windowHandle = new WindowInteropHelper(hostWindow).Handle;
        if (_windowHandle == IntPtr.Zero)
        {
            throw new InvalidOperationException(
                "宿主視窗尚未建立 HWND,請在 SourceInitialized 之後再註冊全域熱鍵。");
        }

        _source = HwndSource.FromHwnd(_windowHandle)
            ?? throw new InvalidOperationException("無法取得宿主視窗的 HwndSource。");

        _source.AddHook(HwndHook);
    }

    public event EventHandler<AppHotKey>? HotKeyPressed;

    /// <summary>
    /// 註冊一組熱鍵,回傳「註冊失敗」的清單(通常是被其他程式佔用)。
    /// 失敗不拋例外:少一個熱鍵不該讓抽獎系統無法啟動,但呼叫端必須把失敗告訴現場人員。
    /// </summary>
    public IReadOnlyList<AppHotKey> Register(IReadOnlyDictionary<AppHotKey, Key> hotKeys)
    {
        ArgumentNullException.ThrowIfNull(hotKeys);

        var failed = new List<AppHotKey>();

        foreach (var (hotKey, key) in hotKeys)
        {
            var virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);

            if (RegisterHotKey(_windowHandle, (int)hotKey, ModNone | ModNoRepeat, virtualKey))
            {
                _registered.Add(hotKey);
            }
            else
            {
                failed.Add(hotKey);
            }
        }

        return failed;
    }

    private IntPtr HwndHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmHotKey)
        {
            return IntPtr.Zero;
        }

        var id = wParam.ToInt32();
        if (Enum.IsDefined(typeof(AppHotKey), id))
        {
            HotKeyPressed?.Invoke(this, (AppHotKey)id);
            handled = true;
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _source.RemoveHook(HwndHook);

        foreach (var hotKey in _registered)
        {
            UnregisterHotKey(_windowHandle, (int)hotKey);
        }

        _registered.Clear();
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
