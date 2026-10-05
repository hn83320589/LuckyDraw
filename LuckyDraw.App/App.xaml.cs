using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LuckyDraw.App.Infrastructure;
using LuckyDraw.App.Startup;
using LuckyDraw.App.ViewModels;
using LuckyDraw.App.Views;
using LuckyDraw.Core.Models;
using LuckyDraw.Core.Services;
using Point = System.Windows.Point;
using WinFormsScreen = System.Windows.Forms.Screen;

namespace LuckyDraw.App;

public partial class App : Application
{
    private GlobalHotKeyService? _hotKeys;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 絕不讓例外靜默消失。動畫層的錯誤如果被吞掉,現場只會看到「有個視窗沒出現」,
        // 完全無從查起。
        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(
                $"發生未預期的錯誤,請截圖告知工程人員:\n\n{args.Exception}",
                "抽獎系統錯誤",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        };

        // 資料夾固定在專案根目錄的 Data\(開發時)或 exe 旁的 Data\(發布後),不會躲在 bin 深處
        var paths = AppPaths.Resolve(e.Args);
        var excelService = new ExcelService();
        var dialog = new MessageBoxUserDialog();

        // 人員名單是必要檔案:讀不到就不讓系統跑起來
        IReadOnlyList<Participant> participants;
        try
        {
            participants = excelService.LoadParticipants(paths.ParticipantsFile);
        }
        catch (Exception ex)
        {
            FailFast("無法啟動抽獎系統", ex.Message);
            return;
        }

        // 獎項清單、中獎總表、設定檔都允許不存在,會自動產生;但格式壞掉仍要擋下來
        IReadOnlyList<Prize> prizes;
        AppSettings settings;
        try
        {
            prizes = excelService.LoadOrCreatePrizes(paths.PrizesFile);
            excelService.EnsureWinnerMasterFileExists(paths.WinnerMasterFile);
            AppSettings.EnsureExists(paths.SettingsFile);
            settings = AppSettings.Load(paths.SettingsFile);
        }
        catch (Exception ex)
        {
            FailFast("無法啟動抽獎系統", $"獎項清單、中獎總表或設定檔無法讀取:\n\n{ex.Message}");
            return;
        }

        // 列印預設關閉,由操作面板的開關切換。
        // 用點陣圖直接送印,不依賴系統上有沒有能列印 PDF 的應用程式。
        var printService = new PrintService(new WindowsRasterPrinter(), paths);

        // 音樂是可選的:資料夾是空的就不播。建立資料夾失敗也不擋啟動,只提示現場
        var music = new MusicPlayer(paths);
        try
        {
            MusicLibrary.EnsureDirectories(paths);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            dialog.ShowInformation("無法建立音樂資料夾", $"這次啟動不會播放音樂,抽獎功能不受影響:\n\n{ex.Message}");
        }

        // 操作面板與展示畫面共用同一個 DrawFlowService,兩邊都只是它的事件訂閱者
        var flow = new DrawFlowService(
            new DrawService(participants),
            new PrizeService(prizes),
            excelService,
            printService,
            paths);

        var controlPanelViewModel = new ControlPanelViewModel(flow, printService, music, dialog);
        var displayViewModel = new DisplayViewModel(flow, new AnimationTimingService(), settings.Title);
        var controlPanel = new ControlPanelView { DataContext = controlPanelViewModel };
        var displayWindow = new DisplayWindow { DataContext = displayViewModel };
        displayWindow.CandidatesRevealed += music.PlayWinningSound;

        var screens = WinFormsScreen.AllScreens;
        var decision = ScreenModeResolver.Resolve(e.Args, settings.ForceSingleScreen, screens.Length);

        Window hotKeyHost;
        Action togglePanel;

        if (decision.Mode == ScreenMode.DualScreen)
        {
            var operatorWindow = new OperatorWindow();
            operatorWindow.AttachControlPanel(controlPanel);

            ShowFullScreenOn(displayWindow, SecondaryScreen(screens));

            PlaceOnScreen(operatorWindow, PrimaryScreen(screens), fullScreen: false);
            operatorWindow.Show();

            MainWindow = operatorWindow;
            dialog.Owner = operatorWindow;
            hotKeyHost = operatorWindow;

            // 雙螢幕不需要切換面板,面板本來就一直在主螢幕上
            togglePanel = () => { };
        }
        else
        {
            // 單螢幕:不建立 OperatorWindow,同一個 ControlPanelView 改掛成懸浮面板
            displayWindow.AttachControlPanel(controlPanel);
            ShowFullScreenOn(displayWindow, PrimaryScreen(screens));

            MainWindow = displayWindow;
            dialog.Owner = displayWindow;
            hotKeyHost = displayWindow;
            togglePanel = displayWindow.ToggleControlPanel;
        }

        ShutdownMode = ShutdownMode.OnMainWindowClose;

        // 讓剛訂閱的兩個畫面立刻拿到目前進度
        flow.PublishCurrentState();

        music.Start();
        Exit += (_, _) => music.Stop();

        // 熱鍵放最後:註冊失敗時會跳出模態提示,停在這裡等現場按確定。
        // 排在前面的話,背景音樂要等到有人關掉提示才會開始。
        RegisterHotKeys(hotKeyHost, new HotKeyRouter(controlPanelViewModel, togglePanel), decision.Mode, dialog);
    }

    private void RegisterHotKeys(Window host, HotKeyRouter router, ScreenMode mode, IUserDialog dialog)
    {
        var hotKeys = new Dictionary<AppHotKey, Key>
        {
            [AppHotKey.StartDraw] = Key.F2,
            [AppHotKey.Confirm] = Key.F3,
            [AppHotKey.Redraw] = Key.F4,
        };

        // F1 只在單螢幕懸浮模式有意義,雙螢幕不去佔用整台機器的 F1
        if (mode == ScreenMode.SingleScreen)
        {
            hotKeys[AppHotKey.TogglePanel] = Key.F1;
        }

        _hotKeys = new GlobalHotKeyService(host);
        _hotKeys.HotKeyPressed += (_, hotKey) => router.Handle(hotKey);

        var failed = _hotKeys.Register(hotKeys);
        if (failed.Count > 0)
        {
            // 熱鍵註冊失敗不該讓系統無法啟動,但現場必須知道那幾個鍵按下去不會有反應。
            // 提示延到啟動完成、畫面閒置後才顯示:在 OnStartup 裡直接跳模態對話框,
            // 背景音樂要等現場按下確定才會開始出聲。
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => dialog.ShowInformation(
                "部分快捷鍵註冊失敗",
                $"以下快捷鍵已被其他程式佔用,現場請改用滑鼠操作:\n\n" +
                string.Join("、", failed.Select(f => $"{f}({hotKeys[f]})"))));
        }
    }

    /// <summary>
    /// 全螢幕顯示在指定螢幕上。
    /// 必須先定位、Show 之後才最大化:一開始就 Maximized 的視窗會忽略 Left/Top,永遠停在主螢幕。
    /// </summary>
    private static void ShowFullScreenOn(Window window, WinFormsScreen screen)
    {
        PlaceOnScreen(window, screen, fullScreen: true);
        window.Show();
        window.WindowState = WindowState.Maximized;
    }

    /// <summary>
    /// 把視窗定位到目標螢幕。Screen.Bounds 是實體像素,而 WPF 的 Left/Top 是與 DPI 無關的單位,
    /// 兩者在非 100% 縮放的機器上並不相等,必須換算,否則視窗會落到錯誤的螢幕。
    /// </summary>
    private static void PlaceOnScreen(Window window, WinFormsScreen screen, bool fullScreen)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.WindowState = WindowState.Normal;

        window.SourceInitialized += (_, _) =>
        {
            var bounds = screen.Bounds;
            var transform = PresentationSource.FromVisual(window)?.CompositionTarget?.TransformFromDevice
                ?? Matrix.Identity;

            var topLeft = transform.Transform(new Point(bounds.Left, bounds.Top));
            window.Left = topLeft.X;
            window.Top = topLeft.Y;

            if (fullScreen)
            {
                var size = transform.Transform(new Point(bounds.Width, bounds.Height));
                window.Width = size.X;
                window.Height = size.Y;
            }
        };
    }

    private static WinFormsScreen PrimaryScreen(WinFormsScreen[] screens) =>
        WinFormsScreen.PrimaryScreen ?? screens[0];

    private static WinFormsScreen SecondaryScreen(WinFormsScreen[] screens) =>
        screens.FirstOrDefault(s => !s.Primary) ?? screens[0];

    private void FailFast(string title, string message)
    {
        MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);
        Shutdown(1);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _hotKeys?.Dispose();
        base.OnExit(e);
    }
}
