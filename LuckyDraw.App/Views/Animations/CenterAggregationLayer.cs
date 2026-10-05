using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using LuckyDraw.Core.Models;

namespace LuckyDraw.App.Views.Animations;

/// <summary>依人數決定的五種聚合呈現方式。這是 View 層的判斷,Service 只給秒數。</summary>
public enum AggregationStyle
{
    /// <summary>1 人:單獨慢速回彈聚合到中央,卡片放大到最大。</summary>
    Single,

    /// <summary>2 人:逐一慢速聚合。</summary>
    Sequential,

    /// <summary>3~7 人:扇形排列。</summary>
    Arc,

    /// <summary>8~12 人:環繞成一圈。扇形塞到 10 人時卡片會被壓得太窄,改用圓形才留得住字級。</summary>
    Circle,

    /// <summary>13 人以上:網格飛入,超過可用寬度時自動輪播並提供捲軸。</summary>
    Grid,
}

/// <summary>
/// 中央聚合層。抽出的姓名從畫面邊緣飛入並聚合成指定排列,確認後轉為金色並帶呼吸感。
/// </summary>
/// <remarks>
/// 秒數一律由 AnimationTimingService 提供,這裡只決定「怎麼排、怎麼飛」。
/// 所有位移都走 RenderTransform,不動 Canvas.Left/Top,避免每幀重新 layout。
/// </remarks>
public sealed partial class CenterAggregationLayer : Canvas
{
    private const double StageLeft = 100;
    private const double StageTop = 250;
    private const double StageWidth = 1720;
    private const double StageHeight = 660;

    /// <summary>一般卡片的排版尺寸(已含間距)。</summary>
    private const double ItemWidth = 240;

    private const double ItemHeight = 124;

    /// <summary>姓名的最小顯示寬度,用來換算可用寬度能塞下幾欄。</summary>
    private const double MinNameWidth = 220;

    /// <summary>中獎卡片金色光暈的靜態值。確認脈衝結束後光暈回到這裡,之後靜止不再重繪。</summary>
    private const double WinnerGlowBlurRadius = 26;

    private const double WinnerGlowOpacity = 0.85;

    /// <summary>確認脈衝時光暈放大到的尖峰,製造一記閃光後再收回。</summary>
    private const double GlowFlareBlurRadius = 60;

    /// <summary>網格超寬時,每一頁停留多久才捲到下一頁。</summary>
    private static readonly TimeSpan AutoScrollInterval = TimeSpan.FromSeconds(3);

    private static readonly TimeSpan AutoScrollDuration = TimeSpan.FromSeconds(0.9);

    /// <summary>現場有人手動拖捲軸/滾滾輪之後,暫停自動輪播這麼久,讓他把那一頁看完。</summary>
    private static readonly TimeSpan ManualScrollPause = TimeSpan.FromSeconds(8);

    private readonly ScrollViewer _scroll;
    private readonly Canvas _stage;
    private readonly Random _random = new();
    private readonly List<Storyboard> _activeStoryboards = [];
    private readonly DispatcherTimer _autoScrollTimer;
    private readonly DispatcherTimer _resumeAutoScrollTimer;

    /// <summary>
    /// 目前畫面上的卡片。這三個清單是平行的:第 i 張卡片、第 i 個人、第 i 個位置。
    /// 缺席重抽時靠它們把新人塞回被作廢者原本的位置,而不是整批重排。
    /// </summary>
    private readonly List<CardVisual> _cardVisuals = [];

    private readonly List<Participant> _shownParticipants = [];

    private readonly List<Point> _shownPositions = [];

    private CardMetrics? _shownMetrics;

    private bool _shownAsWinners;

    /// <summary>
    /// 候選人姓名全部飛入定位時發出(僅限抽獎候選,不含確認中獎)。
    /// 由 DisplayWindow 接住,用來放煙火 —— 這一層不認識煙火層。
    /// </summary>
    public event Action? CandidatesSettled;

    public CenterAggregationLayer()
    {
        IsHitTestVisible = true;

        _stage = new Canvas { Width = StageWidth, Height = StageHeight };

        _scroll = new ScrollViewer
        {
            Width = StageWidth,
            Height = StageHeight,
            // 網格超過可用寬度時會自動輪播,同時保留可以直接拖拉的捲軸
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Content = _stage,
        };

        SetLeft(_scroll, StageLeft);
        SetTop(_scroll, StageTop);
        Children.Add(_scroll);

        _autoScrollTimer = new DispatcherTimer { Interval = AutoScrollInterval };
        _autoScrollTimer.Tick += (_, _) => ScrollToNextPage();

        _resumeAutoScrollTimer = new DispatcherTimer { Interval = ManualScrollPause };
        _resumeAutoScrollTimer.Tick += (_, _) => ResumeAutoScroll();

        // 只要現場動手碰了捲軸,就先把輪播讓開。用 Preview 事件才攔得到捲軸自己吃掉的滑鼠訊息。
        _scroll.PreviewMouseLeftButtonDown += (_, _) => PauseAutoScrollForManualInput();
        _scroll.PreviewMouseWheel += (_, _) => PauseAutoScrollForManualInput();
        _scroll.PreviewKeyDown += (_, _) => PauseAutoScrollForManualInput();
    }

    /// <summary>
    /// 捲動位置。ScrollViewer.HorizontalOffset 是唯讀的,沒辦法直接動畫,
    /// 所以用這個可動畫的 DependencyProperty 當代理。
    /// </summary>
    private static readonly DependencyProperty ScrollOffsetProperty = DependencyProperty.Register(
        nameof(ScrollOffset),
        typeof(double),
        typeof(CenterAggregationLayer),
        new PropertyMetadata(0.0, OnScrollOffsetChanged));

    private double ScrollOffset
    {
        get => (double)GetValue(ScrollOffsetProperty);
        set => SetValue(ScrollOffsetProperty, value);
    }

    /// <summary>依人數決定聚合方式。1 / 2 / 3~7 / 8~12 / 13+。</summary>
    public static AggregationStyle StyleFor(int count) => count switch
    {
        <= 1 => AggregationStyle.Single,
        <= 2 => AggregationStyle.Sequential,
        <= 7 => AggregationStyle.Arc,
        <= 12 => AggregationStyle.Circle,
        _ => AggregationStyle.Grid,
    };

    /// <summary>待確定名單:霓虹色卡片飛入聚合。</summary>
    public void ShowCandidates(IReadOnlyList<Participant> participants, AnimationTiming timing) =>
        Present(participants, timing, isWinner: false);

    /// <summary>被作廢的卡片淡出脫隊要多久。</summary>
    private static readonly TimeSpan CancelledFadeOutDuration = TimeSpan.FromSeconds(0.5);

    /// <summary>遞補的新卡片什麼時候開始飛入(等舊卡片先讓開)。</summary>
    private static readonly TimeSpan NewcomerFlyInDelay = TimeSpan.FromSeconds(0.35);

    private static readonly TimeSpan NewcomerFlyInDuration = TimeSpan.FromSeconds(0.85);

    /// <summary>多位遞補者之間錯開的時間。</summary>
    private static readonly TimeSpan NewcomerStagger = TimeSpan.FromSeconds(0.15);

    /// <summary>
    /// 缺席重抽:只抽換掉被作廢的那幾張卡片,其他人留在原位不動。
    /// </summary>
    /// <remarks>
    /// 整批重播完整的聚合動畫要 8~11 秒,現場核對名單時每重抽一次就等一次,很拖。
    /// 這裡讓被作廢者淡出脫隊、遞補者飛進他原本的位置,總長不到 1.5 秒。
    /// 只有在畫面與名單對不上時(理論上不會)才退回重播完整動畫。
    /// </remarks>
    public void ReplaceCandidates(
        IReadOnlyList<Participant> candidates,
        IReadOnlyList<Participant> cancelled,
        IReadOnlyList<Participant> newcomers,
        AnimationTiming timing)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(cancelled);
        ArgumentNullException.ThrowIfNull(newcomers);

        var slots = FindReplaceableSlots(candidates, cancelled, newcomers);
        if (slots is null)
        {
            Present(candidates, timing, isWinner: false);
            return;
        }

        var replacement = new Storyboard();

        for (var i = 0; i < slots.Count; i++)
        {
            var slot = slots[i];
            var stagger = NewcomerStagger * i;
            var beginTime = NewcomerFlyInDelay + stagger;

            FadeOutAndRemove(_cardVisuals[slot].Card, stagger);

            var newcomer = newcomers[i];
            var target = _shownPositions[slot];
            var visual = CreateCard(newcomer, isWinner: false, _shownMetrics!);

            SetLeft(visual.Card, target.X);
            SetTop(visual.Card, target.Y);

            var entry = RandomEntryPoint(_stage.Width);
            visual.Card.RenderTransformOrigin = new Point(0.5, 0.5);
            visual.Card.RenderTransform = new TransformGroup
            {
                Children = { new ScaleTransform(0.6, 0.6), new TranslateTransform(entry.X - target.X, entry.Y - target.Y) },
            };
            visual.Card.Opacity = 0;

            _stage.Children.Add(visual.Card);
            _cardVisuals[slot] = visual;
            _shownParticipants[slot] = newcomer;

            AddNewcomerAnimations(replacement, visual.Card, beginTime);
        }

        _activeStoryboards.Add(replacement);
        replacement.Begin(this, isControllable: true);
    }

    /// <summary>
    /// 找出被作廢者在畫面上的位置。任何一項對不上就回傳 <c>null</c>,由呼叫端退回重播完整動畫。
    /// </summary>
    private List<int>? FindReplaceableSlots(
        IReadOnlyList<Participant> candidates,
        IReadOnlyList<Participant> cancelled,
        IReadOnlyList<Participant> newcomers)
    {
        // 已經轉成金色、人數對不上、或補抽人數與作廢人數不等,都不能就地抽換
        if (_shownAsWinners
            || _shownMetrics is null
            || _cardVisuals.Count != candidates.Count
            || cancelled.Count != newcomers.Count
            || cancelled.Count == 0)
        {
            return null;
        }

        var slots = new List<int>(cancelled.Count);
        foreach (var participant in cancelled)
        {
            var index = _shownParticipants.IndexOf(participant);
            if (index < 0)
            {
                return null;
            }

            slots.Add(index);
        }

        // 抽換後畫面上的人必須正好等於 Service 給的名單
        var afterReplace = _shownParticipants.Except(cancelled).Concat(newcomers).ToHashSet();
        return afterReplace.SetEquals(candidates) ? slots : null;
    }

    /// <summary>被作廢的卡片淡出、縮小、往上飄走 —— 脫隊的感覺。</summary>
    private void FadeOutAndRemove(Border card, TimeSpan beginTime)
    {
        var fadeOut = new Storyboard();

        Add(new DoubleAnimation(0, CancelledFadeOutDuration), "Opacity");
        Add(new DoubleAnimation(0.55, CancelledFadeOutDuration), "RenderTransform.Children[0].ScaleX");
        Add(new DoubleAnimation(0.55, CancelledFadeOutDuration), "RenderTransform.Children[0].ScaleY");
        Add(new DoubleAnimation(-70, CancelledFadeOutDuration), "RenderTransform.Children[1].Y");

        // 動畫跑完才真的從畫面上移除,否則會瞬間消失
        fadeOut.Completed += (_, _) => _stage.Children.Remove(card);

        _activeStoryboards.Add(fadeOut);
        fadeOut.Begin(this, isControllable: true);

        void Add(DoubleAnimation animation, string propertyPath)
        {
            animation.BeginTime = beginTime;
            animation.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn };
            Storyboard.SetTarget(animation, card);
            Storyboard.SetTargetProperty(animation, new PropertyPath(propertyPath));
            fadeOut.Children.Add(animation);
        }
    }

    /// <summary>遞補者飛進被作廢者原本的位置。</summary>
    private static void AddNewcomerAnimations(Storyboard storyboard, Border card, TimeSpan beginTime)
    {
        var easing = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 };

        Add(new DoubleAnimation(0, NewcomerFlyInDuration) { EasingFunction = easing }, "RenderTransform.Children[1].X");
        Add(new DoubleAnimation(0, NewcomerFlyInDuration) { EasingFunction = easing }, "RenderTransform.Children[1].Y");
        Add(new DoubleAnimation(1, NewcomerFlyInDuration) { EasingFunction = easing }, "RenderTransform.Children[0].ScaleX");
        Add(new DoubleAnimation(1, NewcomerFlyInDuration) { EasingFunction = easing }, "RenderTransform.Children[0].ScaleY");
        Add(new DoubleAnimation(1, TimeSpan.FromSeconds(0.4)), "Opacity");

        void Add(DoubleAnimation animation, string propertyPath)
        {
            animation.BeginTime = beginTime;
            Storyboard.SetTarget(animation, card);
            Storyboard.SetTargetProperty(animation, new PropertyPath(propertyPath));
            storyboard.Children.Add(animation);
        }
    }

    /// <summary>
    /// 中獎名單:金色/亮白 + 輕微呼吸感縮放。
    /// </summary>
    /// <remarks>
    /// 確認只是把結果寫進檔案,現場不需要再看一次完整的聚合動畫 —— 那會拖很久。
    /// 待確定名單本來就是最終的中獎名單(缺席者早在重抽時換掉了),
    /// 所以直接把畫面上現有的卡片就地轉成金色即可。
    /// 只有在名單對不上時(理論上不會發生)才退回重播完整動畫。
    /// </remarks>
    public void ShowWinners(IReadOnlyList<Participant> participants, AnimationTiming timing)
    {
        ArgumentNullException.ThrowIfNull(participants);

        if (CanPromoteInPlace(participants))
        {
            PromoteToWinners();
            return;
        }

        Present(participants, timing, isWinner: true);
    }

    /// <summary>
    /// 畫面上正顯示著同一批人、而且還沒轉成金色時,才能就地升級。
    /// </summary>
    /// <remarks>
    /// 比的是集合而不是順序 —— 缺席重抽會把新人塞進被作廢者原本的位置,
    /// 畫面上的排列順序因此和 Service 給的名單順序不同,但人是同一批。
    /// </remarks>
    private bool CanPromoteInPlace(IReadOnlyList<Participant> winners) =>
        !_shownAsWinners
        && _cardVisuals.Count == winners.Count
        && _shownParticipants.ToHashSet().SetEquals(winners);

    public void Clear()
    {
        _autoScrollTimer.Stop();
        _resumeAutoScrollTimer.Stop();
        StopScrollAnimation();

        foreach (var storyboard in _activeStoryboards)
        {
            storyboard.Stop(this);
        }

        _activeStoryboards.Clear();
        _stage.Children.Clear();
        _stage.Width = StageWidth;

        _cardVisuals.Clear();
        _shownParticipants.Clear();
        _shownPositions.Clear();
        _shownMetrics = null;
        _shownAsWinners = false;

        ScrollOffset = 0;
        _scroll.ScrollToHorizontalOffset(0);
    }

    private void Present(IReadOnlyList<Participant> participants, AnimationTiming timing, bool isWinner)
    {
        ArgumentNullException.ThrowIfNull(participants);
        ArgumentNullException.ThrowIfNull(timing);

        Clear();

        if (participants.Count == 0)
        {
            return;
        }

        var style = StyleFor(participants.Count);
        var layout = ComputeLayout(style, participants.Count);

        _stage.Width = layout.StageWidth;

        var flyIn = new Storyboard();

        for (var i = 0; i < participants.Count; i++)
        {
            var target = layout.Positions[i];
            var visual = CreateCard(participants[i], isWinner, layout.Metrics);
            var card = visual.Card;

            SetLeft(card, target.X);
            SetTop(card, target.Y);

            var entry = RandomEntryPoint(layout.StageWidth);
            var scale = new ScaleTransform(0.6, 0.6);
            var translate = new TranslateTransform(entry.X - target.X, entry.Y - target.Y);

            card.RenderTransformOrigin = new Point(0.5, 0.5);
            card.RenderTransform = new TransformGroup { Children = { scale, translate } };
            card.Opacity = 0;

            _stage.Children.Add(card);
            _cardVisuals.Add(visual);
            _shownPositions.Add(target);

            AddFlyInAnimations(flyIn, card, i, timing, style);
        }

        _shownParticipants.AddRange(participants);
        _shownMetrics = layout.Metrics;
        _shownAsWinners = isWinner;

        flyIn.Completed += (_, _) =>
        {
            if (isWinner)
            {
                StartBreathing([.. _cardVisuals.Select(v => v.Card)]);
            }

            // 全部就定位之後才開始輪播,否則邊飛邊捲會很亂
            TryStartAutoScroll();

            // 候選人定位完成 → 通知外層放煙火(確認中獎走的是就地轉金,不在此列)
            if (!isWinner)
            {
                CandidatesSettled?.Invoke();
            }
        };

        _activeStoryboards.Add(flyIn);
        flyIn.Begin(this, isControllable: true);

        // 捲軸必須回到最左。這件事得等 _stage 的新寬度套用進 layout 之後才有效,
        // 在 Clear() 裡先歸零沒有用 —— extent 一改變,舊的捲動位置又會被沿用,第一欄就被切掉。
        _scroll.Dispatcher.BeginInvoke(
            () => _scroll.ScrollToHorizontalOffset(0),
            DispatcherPriority.Loaded);
    }

    // ---------- 自動輪播 ----------

    private static void OnScrollOffsetChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((CenterAggregationLayer)d)._scroll.ScrollToHorizontalOffset((double)e.NewValue);

    /// <summary>只有網格排列且真的超出可用寬度時才需要輪播。</summary>
    private void TryStartAutoScroll()
    {
        _scroll.UpdateLayout();

        if (_scroll.ScrollableWidth > 1)
        {
            _autoScrollTimer.Start();
        }
    }

    /// <summary>現場動手捲動時,先停下輪播,過一段時間沒人再碰才自己接手回去。</summary>
    private void PauseAutoScrollForManualInput()
    {
        _autoScrollTimer.Stop();
        StopScrollAnimation();

        // 重新計時:連續操作期間不會中途恢復
        _resumeAutoScrollTimer.Stop();
        _resumeAutoScrollTimer.Start();
    }

    private void ResumeAutoScroll()
    {
        _resumeAutoScrollTimer.Stop();
        TryStartAutoScroll();
    }

    /// <summary>
    /// 停掉進行中的捲動動畫,並且不讓畫面跳回去。
    /// 移除動畫時 DP 會回到 base value,所以要先把 base value 對齊目前的實際捲動位置。
    /// </summary>
    private void StopScrollAnimation()
    {
        var current = _scroll.HorizontalOffset;

        ScrollOffset = current;
        BeginAnimation(ScrollOffsetProperty, null);
    }

    private void ScrollToNextPage()
    {
        var scrollable = _scroll.ScrollableWidth;
        if (scrollable <= 1)
        {
            _autoScrollTimer.Stop();
            return;
        }

        // 已經捲到底就繞回最左,否則往前推一個可視寬度 —— 但不能超過底。
        // 注意不能拿「current + viewport」去跟 scrollable 比大小:
        // scrollable 是「可捲動的距離」而非內容總寬,最後一頁的推進量本來就小於一個 viewport,
        // 直接比會誤判成「已經到底」,結果永遠停在原地。
        var current = _scroll.HorizontalOffset;
        var next = current >= scrollable - 1
            ? 0
            : Math.Min(current + _scroll.ViewportWidth, scrollable);

        var animation = new DoubleAnimation
        {
            From = _scroll.HorizontalOffset,
            To = next,
            Duration = AutoScrollDuration,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
        };

        BeginAnimation(ScrollOffsetProperty, animation);
    }

    // ---------- 動畫 ----------

    private void AddFlyInAnimations(
        Storyboard storyboard, Border card, int index, AnimationTiming timing, AggregationStyle style)
    {
        var beginTime = TimeSpan.FromSeconds(timing.HeadBufferSeconds + (index * timing.PerItemIntervalSeconds));

        // 間隔很短時(人數多)仍給每張卡片足夠的飛行時間,否則會像瞬移
        var duration = TimeSpan.FromSeconds(Math.Max(0.45, timing.PerItemIntervalSeconds));
        var easing = EasingFor(style);

        Add(new DoubleAnimation(0, duration) { EasingFunction = easing }, "RenderTransform.Children[1].X");
        Add(new DoubleAnimation(0, duration) { EasingFunction = easing }, "RenderTransform.Children[1].Y");
        Add(new DoubleAnimation(1, duration) { EasingFunction = easing }, "RenderTransform.Children[0].ScaleX");
        Add(new DoubleAnimation(1, duration) { EasingFunction = easing }, "RenderTransform.Children[0].ScaleY");
        Add(new DoubleAnimation(1, TimeSpan.FromSeconds(Math.Max(0.3, duration.TotalSeconds * 0.6))), "Opacity");

        void Add(DoubleAnimation animation, string propertyPath)
        {
            animation.BeginTime = beginTime;
            Storyboard.SetTarget(animation, card);
            Storyboard.SetTargetProperty(animation, new PropertyPath(propertyPath));
            storyboard.Children.Add(animation);
        }
    }

    /// <summary>
    /// 把畫面上現有的候選卡片就地換成中獎樣式,不重排也不重播飛入動畫。
    /// 只用一次短促的放大脈衝(約 0.36 秒)標示「確認了」,接著進入呼吸感。
    /// </summary>
    private void PromoteToWinners()
    {
        var goldBrush = NeonPalette.FrozenBrush(NeonPalette.Gold);
        var nameBrush = NeonPalette.FrozenBrush(NeonPalette.BrightWhite);
        var backgroundBrush = NeonPalette.FrozenBrush(Color.FromRgb(0x2A, 0x20, 0x08));

        foreach (var visual in _cardVisuals)
        {
            visual.Card.BorderBrush = goldBrush;
            visual.Card.Background = backgroundBrush;
            visual.Card.BorderThickness = new Thickness(3);
            visual.Card.CornerRadius = new CornerRadius(14);
            visual.Card.Effect = new DropShadowEffect
            {
                Color = NeonPalette.Gold,
                BlurRadius = WinnerGlowBlurRadius,
                ShadowDepth = 0,
                Opacity = WinnerGlowOpacity,
            };

            visual.Name.Foreground = nameBrush;
            visual.Department.Foreground = goldBrush;

            if (visual.Tag is not null && visual.TagText is not null)
            {
                visual.Tag.Background = NeonPalette.FrozenBrush(
                    Color.FromArgb(0x33, NeonPalette.Gold.R, NeonPalette.Gold.G, NeonPalette.Gold.B));
                visual.Tag.BorderBrush = NeonPalette.FrozenBrush(
                    Color.FromArgb(0x88, NeonPalette.Gold.R, NeonPalette.Gold.G, NeonPalette.Gold.B));
                visual.TagText.Foreground = goldBrush;
            }
        }

        _shownAsWinners = true;

        var cards = _cardVisuals.Select(v => v.Card).ToList();
        var pulse = new Storyboard();

        foreach (var card in cards)
        {
            var beginTime = TimeSpan.FromSeconds(_random.NextDouble() * 0.12);

            foreach (var path in new[] { "RenderTransform.Children[0].ScaleX", "RenderTransform.Children[0].ScaleY" })
            {
                var animation = new DoubleAnimation
                {
                    To = 1.12,
                    Duration = TimeSpan.FromSeconds(0.18),
                    AutoReverse = true,
                    BeginTime = beginTime,
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                };

                Storyboard.SetTarget(animation, card);
                Storyboard.SetTargetProperty(animation, new PropertyPath(path));
                pulse.Children.Add(animation);
            }

            AddGlowFlare(pulse, card, beginTime);
        }

        // 脈衝與呼吸都動 ScaleX/ScaleY,必須等前者收尾才接手,否則兩個動畫會互相打架
        pulse.Completed += (_, _) => StartBreathing(cards);

        _activeStoryboards.Add(pulse);
        pulse.Begin(this, isControllable: true);
    }

    /// <summary>
    /// 確認時把金色光暈放大再收回,一記「確認了」的閃光。
    /// </summary>
    /// <remarks>
    /// 原本想用粒子炸裂,但現場機器扛不住每幀重繪上百顆粒子。
    /// 改成動既有 <see cref="DropShadowEffect"/> 的 BlurRadius/Opacity —— 只是一次性的屬性動畫,
    /// 收尾後光暈回到靜態值(靜態 effect 會被快取,不吃效能),遠比粒子便宜。
    /// 呼吸階段刻意不碰光暈,否則 effect 會持續重繪,又回到卡頓。
    /// </remarks>
    private static void AddGlowFlare(Storyboard storyboard, Border card, TimeSpan beginTime)
    {
        Add("Effect.BlurRadius", GlowFlareBlurRadius, WinnerGlowBlurRadius);
        Add("Effect.Opacity", 1.0, WinnerGlowOpacity);

        void Add(string path, double peak, double rest)
        {
            // 放大到 peak 再回到靜態值。用 From/To 明確指定,避免收尾停在 peak
            var animation = new DoubleAnimation
            {
                From = rest,
                To = peak,
                Duration = TimeSpan.FromSeconds(0.28),
                AutoReverse = true,
                BeginTime = beginTime,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            };

            Storyboard.SetTarget(animation, card);
            Storyboard.SetTargetProperty(animation, new PropertyPath(path));
            storyboard.Children.Add(animation);
        }
    }

    /// <summary>中獎後的輕微呼吸感。相位刻意錯開,免得整排卡片像節拍器一起跳。</summary>
    private void StartBreathing(IReadOnlyList<Border> cards)
    {
        foreach (var card in cards)
        {
            var breathing = new Storyboard();
            var beginTime = TimeSpan.FromSeconds(_random.NextDouble() * 0.9);

            foreach (var path in new[] { "RenderTransform.Children[0].ScaleX", "RenderTransform.Children[0].ScaleY" })
            {
                var animation = new DoubleAnimation
                {
                    From = 1.0,
                    To = 1.045,
                    Duration = TimeSpan.FromSeconds(1.6),
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    BeginTime = beginTime,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
                };

                Storyboard.SetTarget(animation, card);
                Storyboard.SetTargetProperty(animation, new PropertyPath(path));
                breathing.Children.Add(animation);
            }

            _activeStoryboards.Add(breathing);
            breathing.Begin(this, isControllable: true);
        }
    }

    private static IEasingFunction EasingFor(AggregationStyle style) => style switch
    {
        // 單人:明顯的回彈,慢慢定位
        AggregationStyle.Single => new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.6 },

        // 少數人:輕微回彈
        AggregationStyle.Sequential => new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.28 },

        AggregationStyle.Arc => new CubicEase { EasingMode = EasingMode.EaseOut },

        AggregationStyle.Circle => new CubicEase { EasingMode = EasingMode.EaseOut },

        _ => new QuadraticEase { EasingMode = EasingMode.EaseOut },
    };

    // ---------- 排列計算 ----------

    /// <summary>卡片的尺寸與字級。單人時整個放大,人多時隨欄寬收縮。</summary>
    private sealed record CardMetrics(
        double CardWidth, double CardHeight, double NameFontSize, double DepartmentFontSize, double TagFontSize);

    private sealed record Layout(IReadOnlyList<Point> Positions, double StageWidth, CardMetrics Metrics);

    /// <summary>只有一位中獎者時,把卡片放到最大,獨佔畫面中央。</summary>
    private static readonly CardMetrics SingleMetrics = new(700, 300, 108, 34, 30);

    /// <summary>
    /// 兩位中獎者時的尺寸。扇形接走了 3 人以上,逐一聚合現在只服務 2 人,
    /// 兩張卡片獨佔整個舞台,沒有理由還用一般大小的字。
    /// </summary>
    private static readonly CardMetrics PairMetrics = new(480, 220, 72, 26, 22);

    /// <summary>兩張大卡片之間的間距。</summary>
    private const double PairGap = 60;

    private static CardMetrics MetricsFor(double slotWidth)
    {
        var nameFontSize = slotWidth >= 200 ? 38.0 : slotWidth >= 160 ? 30.0 : 24.0;
        var departmentFontSize = slotWidth >= 200 ? 17.0 : 14.0;

        return new CardMetrics(Math.Max(120, slotWidth - 20), ItemHeight - 20, nameFontSize, departmentFontSize, 13);
    }

    private static Layout ComputeLayout(AggregationStyle style, int count) => style switch
    {
        AggregationStyle.Single => SingleLayout(),
        AggregationStyle.Sequential => SequentialLayout(count),
        AggregationStyle.Arc => ArcLayout(count),
        AggregationStyle.Circle => CircleLayout(count),
        _ => GridLayout(count),
    };

    private static Layout SingleLayout()
    {
        var position = new Point(
            (StageWidth - SingleMetrics.CardWidth) / 2,
            (StageHeight - SingleMetrics.CardHeight) / 2);

        return new Layout([position], StageWidth, SingleMetrics);
    }

    /// <summary>逐一聚合。目前只有 2 人會走到這裡,所以卡片用放大的尺寸。</summary>
    private static Layout SequentialLayout(int count)
    {
        // 萬一之後把區間調回涵蓋 3~4 人,卡片會自動退回一般尺寸,不會擠成一團
        var isPair = count <= 2;
        var metrics = isPair ? PairMetrics : MetricsFor(ItemWidth);
        var slotWidth = isPair ? metrics.CardWidth + PairGap : ItemWidth;

        var totalWidth = count * slotWidth;
        var startX = (StageWidth - totalWidth) / 2;
        var y = (StageHeight - metrics.CardHeight) / 2;

        var positions = Enumerable.Range(0, count)
            .Select(i => new Point(startX + (i * slotWidth) + ((slotWidth - metrics.CardWidth) / 2), y))
            .ToList();

        return new Layout(positions, StageWidth, metrics);
    }

    /// <summary>
    /// 弧形排列:水平均分,再用拋物線把中間抬高、兩端壓低。
    /// 刻意不用真正的圓弧 —— 圓弧的水平跨度由半徑與角度決定,10 個人時卡片必定互相重疊,
    /// 這裡改成先保證水平不重疊,再加上弧度。人數多到塞不下時卡片會等比變窄。
    /// </summary>
    private static Layout ArcLayout(int count)
    {
        const double arcDepth = 150;
        const double sideMargin = 40;

        // 10 個人 × 240 = 2400 早就超出可用寬度,所以卡片寬度必須隨人數收縮
        var slotWidth = Math.Min(ItemWidth, (StageWidth - sideMargin) / count);
        var metrics = MetricsFor(slotWidth);

        var totalWidth = count * slotWidth;
        var startX = (StageWidth - totalWidth) / 2;
        var baseY = ((StageHeight - metrics.CardHeight) / 2) - (arcDepth / 2);

        var positions = new List<Point>(count);
        for (var i = 0; i < count; i++)
        {
            // t 由 -1 掃到 1,y 偏移 = arcDepth × t²,中間最高、兩端最低
            var t = count == 1 ? 0 : ((double)i / (count - 1) * 2) - 1;

            positions.Add(new Point(startX + (i * slotWidth), baseY + (arcDepth * t * t)));
        }

        return new Layout(positions, StageWidth, metrics);
    }

    /// <summary>
    /// 圓形排列:8~12 人環繞成一圈,從正上方起順時針分布。
    /// </summary>
    /// <remarks>
    /// 實際上是橢圓 —— 正圓要放得下 12 張 220px 寬的卡片,半徑得超過 430,
    /// 但舞台只有 660 高,上下會被切掉。橫向拉寬、縱向壓扁之後,相鄰卡片才不會互相重疊,
    /// 而且卡片能維持完整尺寸與字級(這正是 10 人用扇形會顯得太小的原因)。
    /// </remarks>
    private static Layout CircleLayout(int count)
    {
        const double radiusX = 650;
        const double radiusY = 248;

        var metrics = MetricsFor(ItemWidth);
        var centerX = StageWidth / 2;
        var centerY = StageHeight / 2;

        var positions = new List<Point>(count);
        for (var i = 0; i < count; i++)
        {
            // 從正上方(-90°)起順時針繞一圈
            var angle = (-Math.PI / 2) + (2 * Math.PI * i / count);

            positions.Add(new Point(
                centerX + (radiusX * Math.Cos(angle)) - (metrics.CardWidth / 2),
                centerY + (radiusY * Math.Sin(angle)) - (metrics.CardHeight / 2)));
        }

        return new Layout(positions, StageWidth, metrics);
    }

    /// <summary>
    /// 網格排列。欄數先以「可用寬度 ÷ 姓名最小顯示寬度」為上限,
    /// 若因此排出的列數超出可用高度,就改為固定列數、往橫向長出去 —— 此時舞台變寬,自動輪播與捲軸接手。
    /// </summary>
    private static Layout GridLayout(int count)
    {
        var columnsThatFit = Math.Max(1, (int)(StageWidth / MinNameWidth));
        var maxRows = Math.Max(1, (int)(StageHeight / ItemHeight));

        var columns = Math.Min(count, columnsThatFit);
        var rows = (int)Math.Ceiling((double)count / columns);

        if (rows > maxRows)
        {
            columns = (int)Math.Ceiling((double)count / maxRows);
            rows = maxRows;
        }

        var gridWidth = columns * ItemWidth;
        var stageWidth = Math.Max(StageWidth, gridWidth);
        var startX = Math.Max(0, (stageWidth - gridWidth) / 2);
        var startY = Math.Max(0, (StageHeight - (rows * ItemHeight)) / 2);

        var positions = new List<Point>(count);
        for (var i = 0; i < count; i++)
        {
            var column = i % columns;
            var row = i / columns;
            positions.Add(new Point(startX + (column * ItemWidth), startY + (row * ItemHeight)));
        }

        return new Layout(positions, stageWidth, MetricsFor(ItemWidth));
    }

    /// <summary>從舞台外的隨機一側進場,模擬姓名從背景飄流中脫隊。</summary>
    private Point RandomEntryPoint(double stageWidth)
    {
        const double overshoot = 320;

        return _random.Next(4) switch
        {
            0 => new Point(_random.NextDouble() * stageWidth, -overshoot),
            1 => new Point(_random.NextDouble() * stageWidth, StageHeight + overshoot),
            2 => new Point(-overshoot, _random.NextDouble() * StageHeight),
            _ => new Point(stageWidth + overshoot, _random.NextDouble() * StageHeight),
        };
    }

    // ---------- 卡片 ----------

    /// <summary>
    /// 抓出姓名尾端括號裡的註記,例如「張志豪(值班)」「李雅婷(夜診)」。
    /// 那是一種狀態標註而不是名字的一部分,跟姓名同樣大小會把卡片撐爆、還會被截斷,
    /// 所以拆出來用小標籤呈現。
    /// </summary>
    [GeneratedRegex(@"^(.+?)\s*[（(]\s*([^（）()]{1,8})\s*[）)]\s*$")]
    private static partial Regex NameTagPattern();

    private static (string Name, string? Tag) SplitNameAndTag(string fullName)
    {
        var match = NameTagPattern().Match(fullName);
        if (!match.Success)
        {
            return (fullName, null);
        }

        var name = match.Groups[1].Value.Trim();
        var tag = match.Groups[2].Value.Trim();

        return name.Length == 0 ? (fullName, null) : (name, tag);
    }

    /// <summary>
    /// 一張卡片的組成元素。留著參考是為了讓「確認」能就地把它換成金色,
    /// 不必整批重建、重播動畫。
    /// </summary>
    private sealed record CardVisual(
        Border Card, TextBlock Name, TextBlock Department, Border? Tag, TextBlock? TagText);

    private CardVisual CreateCard(Participant participant, bool isWinner, CardMetrics metrics)
    {
        var accent = isWinner
            ? NeonPalette.Gold
            : NeonPalette.Neon[_random.Next(NeonPalette.Neon.Length)];

        var (name, tag) = SplitNameAndTag(participant.Name);

        var nameText = new TextBlock
        {
            Text = name,
            FontSize = metrics.NameFontSize,
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = NeonPalette.FrozenBrush(isWinner ? NeonPalette.BrightWhite : Colors.White),
        };

        var nameRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        nameRow.Children.Add(nameText);

        Border? tagBorder = null;
        TextBlock? tagText = null;

        if (tag is not null)
        {
            tagText = new TextBlock
            {
                Text = tag,
                FontSize = metrics.TagFontSize,
                Foreground = NeonPalette.FrozenBrush(accent),
            };

            tagBorder = CreateTag(tagText, accent);
            nameRow.Children.Add(tagBorder);
        }

        var departmentText = new TextBlock
        {
            Text = participant.Department,
            FontSize = metrics.DepartmentFontSize,
            Margin = new Thickness(0, 4, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = NeonPalette.FrozenBrush(isWinner ? NeonPalette.Gold : Color.FromRgb(0x8A, 0x8A, 0xA0)),
        };

        var card = new Border
        {
            Width = metrics.CardWidth,
            Height = metrics.CardHeight,
            CornerRadius = new CornerRadius(isWinner ? 14 : 10),
            BorderThickness = new Thickness(isWinner ? 3 : 2),
            BorderBrush = NeonPalette.FrozenBrush(accent),
            Background = NeonPalette.FrozenBrush(
                isWinner ? Color.FromRgb(0x2A, 0x20, 0x08) : Color.FromRgb(0x14, 0x14, 0x1F)),
            Child = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children = { nameRow, departmentText },
            },
        };

        if (isWinner)
        {
            // 只有中獎卡片才加光暈:DropShadowEffect 很貴,不能撒在幾百個元素上
            card.Effect = new DropShadowEffect
            {
                Color = NeonPalette.Gold,
                BlurRadius = WinnerGlowBlurRadius,
                ShadowDepth = 0,
                Opacity = WinnerGlowOpacity,
            };
        }

        return new CardVisual(card, nameText, departmentText, tagBorder, tagText);
    }

    /// <summary>「值班」「夜診」這類註記用小標籤呈現,看得到有這個狀態就夠了。</summary>
    private static Border CreateTag(TextBlock tagText, Color accent) => new()
    {
        Margin = new Thickness(8, 2, 0, 0),
        Padding = new Thickness(6, 1, 6, 2),
        CornerRadius = new CornerRadius(4),
        VerticalAlignment = VerticalAlignment.Center,
        Background = NeonPalette.FrozenBrush(Color.FromArgb(0x33, accent.R, accent.G, accent.B)),
        BorderThickness = new Thickness(1),
        BorderBrush = NeonPalette.FrozenBrush(Color.FromArgb(0x88, accent.R, accent.G, accent.B)),
        Child = tagText,
    };
}
