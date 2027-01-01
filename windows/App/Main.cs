using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
using static VoiceDive.Lang;

namespace VoiceDive;

static class Entry
{
    [STAThread]
    static int Main(string[] args)
    {
        using var one = new Mutex(true, "VoiceDive.App", out var first); using var bell = new EventWaitHandle(false, EventResetMode.AutoReset, "VoiceDive.Show");
        if (!first) { bell.Set(); return 0; }   // it is running already, so its window comes back instead
        return new Program(args.Contains("--quiet"), bell).Run();
    }
}

sealed class Program : Application
{
    readonly bool quiet; readonly EventWaitHandle bell; readonly string home, logs; Settings settings = null!; PC pc = null!; Brain brain = null!; Agent agent = null!; Link link = null!; Panel panel = null!; Glow glow = null!; Forms.NotifyIcon tray = null!; Keyboard keyboard = null!; Welcome? welcome; bool on, pending;
    bool Finished { get => settings.Bool("setupDone"); set => settings.Set("setupDone", value); }

    public Program(bool quiet, EventWaitHandle bell)
    {
        this.quiet = quiet; this.bell = bell; ShutdownMode = ShutdownMode.OnExplicitShutdown;
        home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VoiceDive"); logs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VoiceDive");
#if TESTING
        if (Environment.GetEnvironmentVariable("VOICEDIVE_HOME") is { Length: > 0 } h) home = logs = h;
#endif
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e); Directory.CreateDirectory(home); Log.File = Path.Combine(logs, "VoiceDive.log"); Log.Aloud = false; Log.Note($"VoiceDive {typeof(Program).Assembly.GetName().Version?.ToString(3)} on Windows {Environment.OSVersion.Version}");
        DispatcherUnhandledException += (_, x) => { Log.Note("error: " + x.Exception); x.Handled = true; }; TaskScheduler.UnobservedTaskException += (_, x) => x.SetObserved(); AppDomain.CurrentDomain.UnhandledException += (_, x) => Log.Note("fatal: " + x.ExceptionObject);
        settings = new(Path.Combine(home, "settings.json")); Lang.Current = settings.Text("lang") switch { "zh" => Tongue.Zh, "en" => Tongue.En, _ => CultureInfo.InstalledUICulture.TwoLetterISOLanguageName == "zh" || CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh" ? Tongue.Zh : Tongue.En };
        try { var words = new Windows.Data.Text.WordsSegmenter("zh-CN"); Notebook.Edges = s => words.GetTokens(s).SelectMany(t => new[] { (int)t.SourceTextSegment.StartPosition, (int)(t.SourceTextSegment.StartPosition + t.SourceTextSegment.Length) }).ToHashSet(); } catch (Exception x) { Log.Note("word edges: " + x.GetType().Name); }

        IMicrophone microphone = new Microphone(); string? key = null, at = null;
#if TESTING
        at = Environment.GetEnvironmentVariable("VOICEDIVE_API"); key = Environment.GetEnvironmentVariable("VOICEDIVE_KEY"); if (Environment.GetEnvironmentVariable("VOICEDIVE_SAY") is { Length: > 0 } say) microphone = new Recordings(say); if (Environment.GetEnvironmentVariable("VOICEDIVE_KEEP") is { Length: > 0 } keep) microphone = new Keeping(microphone, keep);
#endif
        pc = new(microphone); var homeName = settings.Text("provider") == "openrouter" ? "openrouter" : "bailian"; var workspace = settings.Text("bailianWorkspace");
#if TESTING
        if (at != null) homeName = "openrouter";   // the made-up service in tests still speaks OpenRouter
#endif
        key ??= pc.Keys.Read(homeName); brain = at == null ? new(homeName == "bailian" ? ModelHome.Bailian : ModelHome.OpenRouter, key, workspace) : new(key, at); SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher));
        agent = new(pc, brain, settings, Memory.In(home), Path.Combine(home, "usage.json"), () => Recogniser.In(Path.Combine(AppContext.BaseDirectory, "model")));
        link = new(brain, pc.Keys, u => { using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(u) { UseShellExecute = true }); });
        pc.Reindexed = () => Dispatcher.BeginInvoke(agent.Reindexed); pc.Index();

        panel = new(agent, settings, Toggle, OpenSetup); glow = new(pc.Sight.Front, () => panel.IsVisible ? panel.Handle : -1, yes => pc.Sight.Lit = yes); pc.Sight.Own = () => panel.Own;
        agent.Changed = () => { if (pending) return; pending = true; Dispatcher.BeginInvoke(Refresh, DispatcherPriority.Render); };
        keyboard = new(() => Dispatcher.BeginInvoke(Toggle), escape => { if (on) Dispatcher.BeginInvoke(() => agent.Touched(escape)); });
        tray = new() { Text = "VoiceDive", Visible = true }; tray.MouseClick += (_, x) => { if (x.Button == Forms.MouseButtons.Left) Reopen(); }; var menu = new Forms.ContextMenuStrip(); menu.Opening += (_, x) => { Fill(menu); x.Cancel = false; }; menu.Items.Add("…"); tray.ContextMenuStrip = menu; Badge();
        SystemEvents.UserPreferenceChanged += (_, x) => { if (x.Category == UserPreferenceCategory.General) Dispatcher.BeginInvoke(() => { Badge(); panel.Dress(); }); }; SystemEvents.SessionSwitch += (_, x) => { if (x.Reason == SessionSwitchReason.SessionLock) Dispatcher.BeginInvoke(() => { if (on) agent.End(); }); };   // nobody is there to talk to it
        new Thread(() => { while (bell.WaitOne()) Dispatcher.BeginInvoke(Reopen); }) { IsBackground = true }.Start(); Listen();
        Task.Run(() => { try { Recogniser.In(Path.Combine(AppContext.BaseDirectory, "model")); } catch (Exception x) { Log.Note("speech model: " + x.Message); } });   // so that the first session starts at once
        pc.Loudspeaker.Prepare(L("我在", "I’m here"), Zh); pc.Loudspeaker.Prepare(agent.Memory.Book.Ack ?? Notebook.UsualAck, Zh);
        if (!Finished) { OpenSetup(); return; }
        panel.Appear(); if (!quiet) Toggle();   // an update in the background must not switch the microphone on
    }
    protected override void OnExit(ExitEventArgs e) { if (agent.Mode != Agent.Phase.Off) agent.End(); tray.Visible = false; tray.Dispose(); base.OnExit(e); }   // the last minutes count as well

    void Refresh()
    {
        pending = false; var now = agent.Mode != Agent.Phase.Off; if (now != on) { on = now; if (on) { Native.timeBeginPeriod(1); Mouse(true); } else { Native.timeEndPeriod(1); Mouse(false); } Badge(); }
        if (agent.Mode == Agent.Phase.Acting) glow.Show(); else if (agent.Mode != Agent.Phase.Thinking) glow.Hide(); panel.Refresh();
    }
    void Badge() { var old = tray.Icon; using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"); tray.Icon = Look.Tray(on, Math.Max(16, Forms.SystemInformation.SmallIconSize.Width), k?.GetValue("SystemUsesLightTheme") is 0); old?.Dispose(); }
    /// <summary>Opening the app again brings back whatever window belongs on the screen.</summary>
    void Reopen() { if (welcome != null) welcome.Activate(); else if (Finished) panel.Appear(); else OpenSetup(); }

    void Toggle() { if (!Finished) { OpenSetup(); return; } if (agent.Mode == Agent.Phase.Off) panel.Appear(); agent.Toggle(); }
    void OpenSetup()
    {
        if (agent.Mode != Agent.Phase.Off) agent.End(); panel.Vanish();
        if (welcome != null) { welcome.Activate(); return; }
        var w = welcome = new(link, agent, Finished ? 1 : 0, Use, () => { Finished = true; welcome?.Close(); Toggle(); }, Choose, id => settings.Set("bailianWorkspace", id), settings.Text("bailianWorkspace")); w.Closed += (_, _) => { welcome = null; link.Cancel(); link.Changed = null; if (Finished) panel.Appear(); }; w.Show(); w.Activate();
    }
    /// <summary>Changes everything at once: what is shown, said and listened for.</summary>
    void Use(Tongue t) { if (t == Lang.Current) return; if (on) agent.End(); Lang.Current = t; settings.Set("lang", t == Tongue.Zh ? "zh" : "en"); panel.Refresh(); welcome?.Again(); }
    /// <summary>Keeps both services. The one chosen here is the one the next sentence uses.</summary>
    void Choose(ModelHome home)
    {
        settings.Set("provider", home == ModelHome.Bailian ? "bailian" : "openrouter");
        link.Show(home, settings.Text("bailianWorkspace")); welcome?.Again(); panel.Refresh();
    }

    // MARK: the menu beside the clock

    void Fill(Forms.ContextMenuStrip m)
    {
        m.Items.Clear(); Forms.ToolStripMenuItem Item(string s, Action? f = null, bool tick = false) { var i = new Forms.ToolStripMenuItem(s.Replace("&", "&&")) { Checked = tick }; if (f != null) i.Click += (_, _) => f(); return i; }
        void Add(params Forms.ToolStripItem[] l) => m.Items.AddRange(l); var line = () => new Forms.ToolStripSeparator();
        var talk = Item(on ? L("结束会话", "End Session") : L("开始说话", "Start Talking"), Toggle); talk.ShortcutKeyDisplayString = L("Q + 空格", "Q + Space"); talk.Font = new(talk.Font, System.Drawing.FontStyle.Bold);
        agent.Memory.Reload(); var now = agent.Memory.Book.Ack ?? Notebook.UsualAck; var ack = Item(L($"应声：{now}", $"Answers With “{now}”"));
        foreach (var a in Notebook.Acks.Prepend(now).Distinct()) ack.DropDownItems.Add(Item(a, () => { if (agent.Memory.Edit(b => b.AnswerWith(a))) agent.Mouth.Say(a, true); }, a == now)); ack.DropDownItems.Add(line()); ack.DropDownItems.Add(Item(L("自己写一句…", "Something Else…"), agent.OpenMemory));
        var language = Item(L("语言 Language", "Language 语言")); language.DropDownItems.Add(Item("中文", () => Use(Tongue.Zh), Zh)); language.DropDownItems.Add(Item("English", () => Use(Tongue.En), !Zh));
        var models = Item(L("模型服务", "Model Service")); models.DropDownItems.Add(Item(L("百炼", "Bailian"), () => Choose(ModelHome.Bailian), brain.Home == ModelHome.Bailian)); models.DropDownItems.Add(Item("OpenRouter", () => Choose(ModelHome.OpenRouter), brain.Home == ModelHome.OpenRouter));
        var stats = Item(L("用量统计", "Statistics")); void Sum(string t, string s) => stats.DropDownItems.Add(Item($"{t}    {s}"));
        if (agent.Used.Sessions > 0) Sum(on ? L("这次", "This Session") : L("上次", "Last Session"), agent.Used.Text); Sum(L("今天", "Today"), agent.Ledger.Total(1).Summary); Sum(L("最近 7 天", "Last 7 Days"), agent.Ledger.Total(7).Summary); Sum(L("全部", "All Time"), agent.Ledger.Total().Summary);
        Add(talk, line(), Item(L("显示小窗", "Show Window"), () => { if (panel.IsVisible) panel.Vanish(); else panel.Appear(); }, panel.IsVisible), Item(L("语音回复", "Spoken Replies"), () => agent.Speak(agent.Silent), !agent.Silent), ack, Item(L("发送、删除、付款前先问我", "Ask Before Sending, Deleting or Paying"), () => agent.AskFirst = !agent.AskFirst, agent.AskFirst), line(),
            Item(L("记忆文档…", "Memory Document…"), agent.OpenMemory), Item(L("模型连接…", "Model Connection…"), OpenSetup), models, language, line(), stats, Item(L("退出 VoiceDive", "Quit VoiceDive"), Shutdown));
    }

    // MARK: the user's own mouse

    Forms.NativeWindow? ear;
    sealed class Ears(Action pressed) : Forms.NativeWindow
    {
        protected override unsafe void WndProc(ref Forms.Message m)
        {
            if (m.Msg == 0xFF) { var r = default(Native.RAWMOUSE); var n = (uint)sizeof(Native.RAWMOUSE); if (Native.GetRawInputData(m.LParam, 0x10000003, &r, ref n, 24) is > 0 and < 1000 && r.Type == 0 && r.Device != 0 && (r.Buttons & 0x15) != 0) pressed(); }   // our own clicks come from no device
            base.WndProc(ref m);
        }
    }
    void Listen() { ear = new Ears(() => { if (on && !panel.IsMouseOver) agent.Touched(false); }); ear.CreateHandle(new() { Caption = "VoiceDive input" }); }
    /// <summary>Asks Windows to tell about clicks everywhere, but only while a session is open.</summary>
    unsafe void Mouse(bool yes) { var d = new Native.RAWDEVICE { Page = 1, Usage = 2, Flags = yes ? 0x100u : 1, Window = yes ? ear!.Handle : 0 }; Native.RegisterRawInputDevices(&d, 1, (uint)sizeof(Native.RAWDEVICE)); }
}
