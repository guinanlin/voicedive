using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using static VoiceDive.Lang;

namespace VoiceDive;

/// <summary>What has to be in place before the first session: a greeting, the model, and how to start.</summary>
sealed class Welcome : Window
{
    /// <summary>Said wherever the key is asked for. Keep in step with the privacy section of the README.</summary>
    string Notice => agent.Brain.Home == ModelHome.Bailian ? L("你说的话、屏幕上的文字和记忆文档，有时还有截图，会发给阿里云百炼上的模型。录音不上传。", "What you say, the text on your screen and your memory document, and sometimes a screenshot, go to models on Alibaba Cloud Bailian. Recordings are never uploaded.") : L("你说的话、屏幕上的文字和记忆文档，有时还有截图，会发给 OpenRouter 上的模型。录音不上传。", "What you say, the text on your screen and your memory document, and sometimes a screenshot, go to models on OpenRouter. Recordings are never uploaded.");
    readonly Link link; readonly Agent agent; readonly Action done; readonly Action<Tongue> speak; readonly Action<ModelHome> choose; readonly Action<string> remember; readonly Grid stage = new(); readonly StackPanel marks = Look.Row(0); int page; bool pasting; string workspace; readonly SolidColorBrush white = Brushes.White; static SolidColorBrush Pale(double a) => Look.Brush(0xFFFFFF, a);

    public Welcome(Link link, Agent agent, int page, Action<Tongue> speak, Action done, Action<ModelHome> choose, Action<string> remember, string? workspace)
    {
        this.link = link; this.agent = agent; this.page = page; this.speak = speak; this.done = done; this.choose = choose; this.remember = remember; this.workspace = workspace ?? "";
        Title = "VoiceDive"; Width = 640; Height = 640; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterScreen; FontFamily = Look.Words; Foreground = white; Background = Look.Brush(0x06264C); UseLayoutRounding = true; Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/VoiceDive;component/VoiceDive.ico"));
        var all = new Grid(); all.Children.Add(new Ocean()); all.Children.Add(stage); marks.HorizontalAlignment = HorizontalAlignment.Center; marks.VerticalAlignment = VerticalAlignment.Bottom; marks.Margin = new(0, 0, 0, 18); all.Children.Add(marks); Content = all;
        var close = Look.Dot("\uE8BB", L("关闭", "Close"), Pale(0.8), Close); close.Width = 34; close.Height = 30; close.HorizontalAlignment = HorizontalAlignment.Right; close.VerticalAlignment = VerticalAlignment.Top; close.Margin = new(0, 8, 8, 0); all.Children.Add(close);
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) try { DragMove(); } catch (InvalidOperationException) { } };
        SourceInitialized += (_, _) => { unsafe { var round = 2; Native.DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 33, &round, 4); var dark = 1; Native.DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, &dark, 4); } };
        link.Changed = () => { if (this.page == 1) Fill(false); }; link.Returned = () => { Activate(); Native.Front(new WindowInteropHelper(this).Handle); };
        Fill(false);
    }
    void Go(int p) { page = p; Fill(true); }
    /// <summary>Everything anew, for example in another language.</summary>
    public void Again() => Fill(false);
    void Fill(bool move)
    {
        stage.Children.Clear(); var p = page switch { 0 => Hello(), 1 => Model(), _ => Ready() }; p.Margin = new(56, 46, 56, 56); stage.Children.Add(p);
        if (move && !Look.Steady) { var t = new TranslateTransform(); p.RenderTransform = t; var e = new CubicEase { EasingMode = EasingMode.EaseOut }; t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(26, 0, TimeSpan.FromSeconds(0.4)) { EasingFunction = e }); p.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.35))); }
        marks.Children.Clear();
        for (int i = 0; i < 3; i++) { var n = i; var b = Look.Press(new Border { Width = n == page ? 20 : 7, Height = 7, CornerRadius = new(3.5), Background = Pale(n == page ? 0.95 : 0.35) }, 22, 8, new(4, 0, 4, 0), Brushes.Transparent, white, L($"第 {n + 1} 步", $"Step {n + 1}"), () => Go(n)); b.IsHitTestVisible = b.Focusable = n < page; marks.Children.Add(b); }
        if (page == 0) { var o = Lang.Current == Tongue.Zh ? Tongue.En : Tongue.Zh; var b = Look.Plain(o == Tongue.Zh ? "中文" : "English", 13, 0.78, () => speak(o)); b.HorizontalAlignment = HorizontalAlignment.Left; b.VerticalAlignment = VerticalAlignment.Top; b.Margin = new(14, 9, 0, 0); stage.Children.Add(b); }
    }
    /// <summary>Parts one below the other, with the free space shared out between them.</summary>
    static Grid Spread(params (FrameworkElement E, double Before)[] l)
    {
        var g = new Grid(); foreach (var (e, before) in l) { g.RowDefinitions.Add(new() { Height = before < 0 ? new(-before, GridUnitType.Star) : new(before) }); g.RowDefinitions.Add(new() { Height = GridLength.Auto }); Grid.SetRow(e, g.RowDefinitions.Count - 1); e.HorizontalAlignment = HorizontalAlignment.Center; g.Children.Add(e); }
        return g;
    }
    FrameworkElement Head(string s, string sub) { var t = Look.Text(s, 32, white, FontWeights.SemiBold); t.FontFamily = Look.Titles; t.HorizontalAlignment = HorizontalAlignment.Center; AutomationProperties.SetHeadingLevel(t, AutomationHeadingLevel.Level1); var u = Look.Text(sub, 15, Pale(0.8), null, true); u.TextAlignment = TextAlignment.Center; u.LineHeight = 24; u.HorizontalAlignment = HorizontalAlignment.Center; return Look.Column(10, t, u); }
    static Wave Sea(double size, Wave.Motions m) => new(size, size, true, m) { HorizontalAlignment = HorizontalAlignment.Center, Effect = new DropShadowEffect { BlurRadius = size / 5, ShadowDepth = size / 15, Direction = 270, Opacity = 0.25 } };
    Button Main(string s, Action f) { var b = Look.Pill(s, false, f); b.IsDefault = true; return b; }
    FrameworkElement Private(string s) { var lk = Look.Sign("\uE72E", 12); lk.Foreground = Pale(0.75); lk.VerticalAlignment = VerticalAlignment.Top; lk.Margin = new(0, 3, 0, 0); var t = Look.Text(s, 12, Pale(0.75), null, true); t.LineHeight = 18; t.MaxWidth = 470; return Look.Row(8, lk, t); }

    Grid Hello() => Spread((Sea(150, Wave.Motions.Calm), -1), (Head(L("说句话，电脑就动起来", "Say it. Your PC does it."), L("按一次 Q + 空格，之后不用再碰键盘。\n它看着屏幕，听你说，替你点。", "Press Q + Space once, then leave the keyboard alone.\nIt sees your screen, hears you, and clicks for you.")), 36), (Main(L("开始设置", "Set Up"), () => Go(1)), -1));
    Button Choice(string s, bool on, Action f) => on ? Look.Pill(s, true, f) : Look.Plain(s, 14, 0.78, f);
    Grid Field(string hint, string value, out TextBox box)
    {
        box = new TextBox { Width = 300, Height = 36, FontSize = 14, Background = Brushes.Transparent, Foreground = white, CaretBrush = white, BorderThickness = default, VerticalContentAlignment = VerticalAlignment.Center, Padding = new(12, 0, 12, 0), Text = value }; AutomationProperties.SetName(box, hint);
        var ghost = Look.Text(hint, 14, Pale(0.6)); ghost.Margin = new(15, 0, 0, 0); ghost.IsHitTestVisible = false; ghost.Show(value.Length == 0);
        var typed = box; typed.TextChanged += (_, _) => ghost.Show(typed.Text.Length == 0);
        var hold = new Grid(); hold.Children.Add(box); hold.Children.Add(ghost); return hold;
    }
    Grid Secret(string hint, out PasswordBox box)
    {
        box = new PasswordBox { Width = 300, Height = 36, FontSize = 14, Background = Brushes.Transparent, Foreground = white, CaretBrush = white, BorderThickness = default, VerticalContentAlignment = VerticalAlignment.Center, Padding = new(12, 0, 12, 0) }; AutomationProperties.SetName(box, hint);
        var ghost = Look.Text(hint, 14, Pale(0.6)); ghost.Margin = new(15, 0, 0, 0); ghost.IsHitTestVisible = false;
        var typed = box; typed.PasswordChanged += (_, _) => ghost.Show(typed.Password.Length == 0);
        var hold = new Grid(); hold.Children.Add(box); hold.Children.Add(ghost); return hold;
    }
    Grid Model()
    {
        var bailian = agent.Brain.Home == ModelHome.Bailian; var busy = link.Step is Link.Steps.Waiting or Link.Steps.Checking; var middle = new StackPanel { MinHeight = 168 }; void Add(FrameworkElement e, double above = 0) { e.HorizontalAlignment = HorizontalAlignment.Center; e.Margin = new(0, above, 0, 0); middle.Children.Add(e); }
        Add(Look.Row(8, Choice(L("百炼", "Bailian"), bailian, () => { if (!bailian) { pasting = false; choose(ModelHome.Bailian); } }), Choice("OpenRouter", !bailian, () => { if (bailian) { pasting = false; choose(ModelHome.OpenRouter); } })));
        if (bailian)
        {
            switch (link.Step == Link.Steps.Done && pasting ? Link.Steps.Idle : link.Step)
            {
                case Link.Steps.Done: var tick = Look.Sign("\uE73E", 17); tick.Foreground = white; Add(Look.Row(9, tick, Look.Text(L("已连接百炼", "Bailian connected"), 18, white, FontWeights.SemiBold)), 8); Add(Look.Plain(L("换一个密钥", "Use another key"), 13, 0.72, () => { link.Show(ModelHome.Bailian, workspace); pasting = true; Fill(false); }), 12); break;
                case Link.Steps.Checking: Add(Look.Text(L("正在核对…", "Checking…"), 15, white, FontWeights.Medium), 10); break;
                default:
                    if (link.Step == Link.Steps.Failed) Add(new Border { CornerRadius = new(15), Background = Look.Brush(0, 0.28), Padding = new(14, 6, 14, 7), Child = Look.Text(link.Problem, 13, white, FontWeights.Medium) });
                    var spaceHold = Field(L("业务空间 ID", "Workspace ID"), workspace, out var space); var keyHold = Secret(L("百炼 API Key", "Bailian API key"), out var key);
                    void Keep() { workspace = space.Text.Trim(); remember(workspace); var k = key.Password; if (k.Trim().Length == 0 || workspace.Length == 0) return; key.Clear(); _ = link.PasteBailian(k, workspace); }
                    space.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Return) { e.Handled = true; key.Focus(); } };
                    key.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Return) { e.Handled = true; Keep(); } };
                    Add(new Border { CornerRadius = new(18), Background = Look.Brush(0, 0.24), Child = spaceHold }, 12); Add(new Border { CornerRadius = new(18), Background = Look.Brush(0, 0.24), Child = keyHold }, 8); Add(Look.Pill(L("保存", "Save"), true, Keep), 10);
                    Add(Look.Plain(L("打开百炼控制台", "Open the Bailian console"), 13, 0.78, () => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://bailian.console.aliyun.com/cn-beijing/?tab=model#/api-key") { UseShellExecute = true }); } catch (Exception) { } }), 6);
                    Dispatcher.BeginInvoke(() => { if (workspace.Length == 0) space.Focus(); else key.Focus(); }, System.Windows.Threading.DispatcherPriority.Input); break;
            }
        }
        else switch (link.Step)
        {
            case Link.Steps.Done: var tick = Look.Sign("\uE73E", 17); tick.Foreground = white; Add(Look.Row(9, tick, Look.Text(L("已连接 OpenRouter", "OpenRouter connected"), 18, white, FontWeights.SemiBold)), 8); Add(Look.Plain(L("换一个账号", "Use another account"), 13, 0.72, () => _ = link.Start()), 12); break;
            case Link.Steps.Checking: Add(Look.Text(L("正在核对…", "Checking…"), 15, white, FontWeights.Medium), 10); break;
            case Link.Steps.Waiting: Add(Look.Text(L("请在浏览器里登录并授权，完成后会自动回来", "Sign in and approve in the browser. You’ll come back here by itself"), 15, white, FontWeights.Medium), 10); Add(Look.Pill(L("取消", "Cancel"), true, link.Cancel), 16); break;
            default:
                if (link.Step == Link.Steps.Failed) Add(new Border { CornerRadius = new(15), Background = Look.Brush(0, 0.28), Padding = new(14, 6, 14, 7), Child = Look.Text(link.Problem, 13, white, FontWeights.Medium) });
                Add(Look.Pill(L("在浏览器里连接", "Connect in the Browser"), false, () => _ = link.Start()), link.Step == Link.Steps.Failed ? 12 : 8);
                if (!pasting) { Add(Look.Plain(L("我已经有密钥", "I already have a key"), 13, 0.78, () => { pasting = true; Fill(false); }), 10); break; }
                var box = new PasswordBox { Width = 300, Height = 36, FontSize = 14, Background = Brushes.Transparent, Foreground = white, CaretBrush = white, BorderThickness = default, VerticalContentAlignment = VerticalAlignment.Center, Padding = new(12, 0, 12, 0) }; AutomationProperties.SetName(box, L("粘贴密钥，sk-or-…", "Paste a key, sk-or-…"));
                var ghost = Look.Text(L("粘贴密钥，sk-or-…", "Paste a key, sk-or-…"), 14, Pale(0.6)); ghost.Margin = new(15, 0, 0, 0); ghost.IsHitTestVisible = false; box.PasswordChanged += (_, _) => ghost.Show(box.Password.Length == 0); var hold = new Grid(); hold.Children.Add(box); hold.Children.Add(ghost);
                void Keep() { var k = box.Password; if (k.Trim().Length == 0) return; box.Clear(); _ = link.Paste(k); }
                box.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Return) { e.Handled = true; Keep(); } };
                Add(Look.Row(8, new Border { CornerRadius = new(18), Background = Look.Brush(0, 0.24), Child = hold }, Look.Pill(L("保存", "Save"), true, Keep)), 12); Dispatcher.BeginInvoke(() => box.Focus(), System.Windows.Threading.DispatcherPriority.Input); break;
        }
        FrameworkElement next = link.Step == Link.Steps.Done ? Main(L("继续", "Continue"), () => Go(2)) : Look.Plain(L("以后再说", "Later"), 13, 0.68, () => Go(2));
        var sub = bailian ? L("听和看都在本机完成，想下一步怎么做要请教模型。\n默认用阿里云百炼，也可以改回 OpenRouter。", "Hearing and seeing happen on this PC. Deciding what to do takes a model.\nBailian is the default. OpenRouter is still here if you want it.") : L("听和看都在本机完成，想下一步怎么做要请教模型。\n用你自己的 OpenRouter 账号，按用量付费。", "Hearing and seeing happen on this PC. Deciding what to do takes a model.\nUse your own OpenRouter account and pay for what you use.");
        return Spread((Head(L("接上大脑", "Give it a brain"), sub), 0), (Sea(72, busy ? Wave.Motions.Run : Wave.Motions.Calm), -1), (middle, -1), (Private(Notice + L("密钥只存进这台电脑的凭据管理器。", " Your key stays in this PC’s Credential Manager.")), 0), (new Border { Height = 42, Child = next }, 14));
    }
    Grid Ready()
    {
        var plus = Look.Text("+", 20, Pale(0.6)); var say = Look.Column(9, [.. new[] { L("往下滑", "Scroll down"), L("打开记事本，写上明天要买牛奶", "Open Notepad and write: buy milk tomorrow"), L("他刚才说了什么？", "What did they just say?"), agent.Example }.Select(s => new Border { CornerRadius = new(17), Background = Pale(0.13), Height = 34, Padding = new(18, 0, 18, 1), HorizontalAlignment = HorizontalAlignment.Center, Child = Look.Text($"“{s}”", 15, white, FontWeights.Medium) })]);
        List<(FrameworkElement, double)> l = [(Head(L("可以开口了", "Just talk"), L("按住 Q，点一下空格，就开始听。再按一次结束。", "Hold Q and tap Space to start. Do it again to stop.")), 0), (Look.Row(14, Look.Key("Q", white, true), plus, Look.Key(L("空格", "Space"), white, true)), -1), (say, -1)];
        if (agent.Agents.Count > 0) l.Add((Look.Text(L("也能替你跟它们说话：", "It talks to these for you, too: ") + string.Join(L("、", ", "), agent.Agents.Take(5).Select(Relay.Shown)), 13, Pale(0.78)), -0.7));
        l.Add((Main(L("开始说话", "Start Talking"), done), -1)); return Spread([.. l]);
    }
}
