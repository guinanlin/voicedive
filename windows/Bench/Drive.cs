using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Interop.UIAutomationClient;
using VoiceDive;

/// <summary>Runs the finished app on a real Windows desktop, speaks to it with recordings, and checks what it does to other windows. The models are made up (see Mock).</summary>
static partial class Drive
{
    [LibraryImport("user32")] private static partial nint GetForegroundWindow();
    [LibraryImport("user32", EntryPoint = "GetWindowTextW")] private static unsafe partial int GetWindowText(nint w, char* s, int n);
    [LibraryImport("user32", EntryPoint = "GetClassNameW")] private static unsafe partial int GetClassName(nint w, char* s, int n);
    [LibraryImport("user32", EntryPoint = "SendMessageW")] private static unsafe partial nint SendMessage(nint w, uint m, nint a, char* s);
    [LibraryImport("user32", EntryPoint = "FindWindowExW", StringMarshalling = StringMarshalling.Utf16)] private static partial nint FindWindowEx(nint parent, nint after, string? cls, string? title);
    [LibraryImport("user32")] private static partial void keybd_event(byte key, byte scan, uint flags, nuint extra);
    [LibraryImport("user32")] private static partial int GetSystemMetrics(int i);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetForegroundWindow(nint w);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ShowWindow(nint w, int how);
    [LibraryImport("user32")] private static partial int IsWindowVisible(nint w);
    [LibraryImport("winmm", EntryPoint = "PlaySoundW", StringMarshalling = StringMarshalling.Utf16)] [return: MarshalAs(UnmanagedType.Bool)] internal static partial bool PlaySound(string file, nint module, uint flags);
    [LibraryImport("shcore")] private static partial int GetDpiForMonitor(nint monitor, int kind, out uint x, out uint y);
    [LibraryImport("user32")] private static partial nint MonitorFromWindow(nint w, uint or);
    static bool Menu() { nint w = 0; while ((w = FindWindowEx(0, w, "#32768", null)) != 0) if (IsWindowVisible(w) != 0) return true; return false; }
    [LibraryImport("user32", EntryPoint = "SystemParametersInfoW")] private static partial int SystemParametersInfo(uint what, int number, nint p, uint save);
    [LibraryImport("user32", EntryPoint = "ChangeDisplaySettingsW")] private static unsafe partial int ChangeDisplaySettings(byte* mode, uint flags);
    [LibraryImport("user32", EntryPoint = "EnumDisplaySettingsW")] private static unsafe partial int EnumDisplaySettings(nint device, int mode, byte* m);
    /// <summary>Another size of the screen, and how much everything on it is enlarged.</summary>
    public static unsafe int Display(int width, int height, int percent)
    {
        var m = stackalloc byte[220]; *(ushort*)(m + 68) = 220; EnumDisplaySettings(0, -1, m); *(uint*)(m + 72) = 0x180000; *(int*)(m + 172) = width; *(int*)(m + 176) = height; var r = ChangeDisplaySettings(m, 1);
        // Steps of 25 % away from what Windows recommends; not documented, but it is what the Settings app uses as well.
        for (int step = 0; step < 5; step++) { SystemParametersInfo(0x9F, step, 0, 1); Thread.Sleep(1200); using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["dpi"]) { RedirectStandardOutput = true, UseShellExecute = false })!; var now = p.StandardOutput.ReadToEnd().Trim(); Console.WriteLine($"size {r}, step {step}: {now}"); if (now.EndsWith($" {percent} %")) return 0; }
        return 1;
    }
    public static int Dpi() { SetProcessDpiAwarenessContext(-4); GetDpiForMonitor(MonitorFromWindow(0, 1), 0, out var dpi, out _); Console.WriteLine($"{GetSystemMetrics(0)} x {GetSystemMetrics(1)}, {dpi * 100 / 96} %"); return 0; }
    [LibraryImport("user32")] private static partial int SetProcessDpiAwarenessContext(nint c);
    static unsafe string Title(nint w) { var b = stackalloc char[300]; return new(b, 0, GetWindowText(w, b, 300)); }
    static unsafe string Class(nint w) { var b = stackalloc char[200]; return new(b, 0, GetClassName(w, b, 200)); }
    static unsafe string Inside(nint w) { var c = nint.Zero; while ((c = FindWindowEx(w, c, null, null)) != 0) { if (Class(c) is "Edit" or "RichEditD2DPT") { var b = new char[60_000]; fixed (char* p = b) { var n = (int)SendMessage(c, 0x0D, b.Length, p); return new(b, 0, n); } } if (Inside(c) is { Length: > 0 } s) return s; } return ""; }

    static string home = "", shots = ""; static int bad, number;
    static string LogText() { try { using var f = new FileStream(Path.Combine(home, "VoiceDive.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); using var r = new StreamReader(f); return r.ReadToEnd(); } catch (IOException) { return ""; } }
    static async Task<bool> Until(double seconds, Func<bool> f) { var end = Clock.Now + seconds; while (Clock.Now < end) { if (f()) return true; await Task.Delay(30); } return f(); }
    static bool Front(string title)
    {
        if (Title(GetForegroundWindow()).StartsWith(title, StringComparison.Ordinal)) return true;
        nint w = 0; while ((w = FindWindowEx(0, w, null, null)) != 0) if (Title(w).StartsWith(title, StringComparison.Ordinal)) { keybd_event(0x12, 0, 0, 0); SetForegroundWindow(w); keybd_event(0x12, 0, 2, 0); }   // only who has just had a key pressed may change the front window
        return false;
    }
    static void Shot(string name)
    {
        var file = Path.Combine(shots, $"{++number:00}-{name}.png"); var s = $"Add-Type -Namespace N -Name D -MemberDefinition '[DllImport(\"user32\")] public static extern int SetProcessDpiAwarenessContext(IntPtr c);'; [void][N.D]::SetProcessDpiAwarenessContext([IntPtr](-4)); Add-Type -AssemblyName System.Drawing; $b = New-Object Drawing.Bitmap {GetSystemMetrics(0)},{GetSystemMetrics(1)}; $g = [Drawing.Graphics]::FromImage($b); $g.CopyFromScreen(0,0,0,0,$b.Size); $b.Save('{file}')";
        using var p = Process.Start(new ProcessStartInfo("powershell", ["-NoProfile", "-Command", s]) { UseShellExecute = false })!; p.WaitForExit(20_000);
    }
    static void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}"); if (!ok) bad++; }
    /// <summary>Presses a named control in the VoiceDive window. The setup page is no longer one fixed click.</summary>
    static bool Press(string name)
    {
        try
        {
            var uia = new CUIAutomation(); var window = uia.GetRootElement().FindFirst(TreeScope.TreeScope_Children, uia.CreatePropertyCondition(30005, "VoiceDive"));
            var button = window?.FindFirst(TreeScope.TreeScope_Descendants, uia.CreatePropertyCondition(30005, name));
            if (button?.GetCurrentPattern(10000) is not IUIAutomationInvokePattern invoke) return false;
            invoke.Invoke(); return true;
        }
        catch (COMException) { return false; }
    }

    /// <summary>The first steps of somebody who has just installed the app, page by page, without signing in.</summary>
    public static async Task<int> Welcome(string app, string pictures)
    {
        SetProcessDpiAwarenessContext(-4); shots = Path.GetFullPath(pictures); var p = Process.Start(new ProcessStartInfo(Path.GetFullPath(app)) { UseShellExecute = false })!; home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VoiceDive");
        void Tap(byte k) { keybd_event(k, 0, 0, 0); keybd_event(k, 0, 2, 0); }
        var c = Clock.Now; Check(await Until(25, () => Title(GetForegroundWindow()) == "VoiceDive"), $"the welcome window opens, after {Clock.Now - c:0.0} s"); await Task.Delay(1500); Shot("welcome"); Tap(0x0D); await Task.Delay(1500); Shot("model");
        Check(!p.HasExited, "the app is still running"); Check(!LogText().Contains("fatal") && !LogText().Contains("error:"), "no errors in the log");
        Console.WriteLine(LogText()); if (!p.HasExited) p.Kill(); return bad == 0 ? 0 : 1;
    }

    [LibraryImport("user32")] private static partial int SetCursorPos(int x, int y);
    [LibraryImport("user32")] private static partial void mouse_event(uint flags, int x, int y, int data, nuint extra);
    /// <summary>The first steps with a key pasted in, up to the first session, and whether the key is still there the next time. Needs the build with hooks.</summary>
    public static async Task<int> SetUp(string app, string pictures)
    {
        SetProcessDpiAwarenessContext(-4); shots = Path.GetFullPath(pictures); home = Path.Combine(shots, "home"); var say = Path.Combine(home, "say"); Directory.CreateDirectory(say); using var mock = new Mock(); File.WriteAllText(Path.Combine(home, "settings.json"), "{\"lang\": \"en\"}");
        Process Open() { var s = new ProcessStartInfo(Path.GetFullPath(app)) { UseShellExecute = false }; foreach (var (k, v) in new[] { ("VOICEDIVE_HOME", home), ("VOICEDIVE_API", mock.At), ("VOICEDIVE_SAY", say) }) s.Environment[k] = v; return Process.Start(s)!; }
        void Tap(byte k) { keybd_event(k, 0, 0, 0); keybd_event(k, 0, 2, 0); }
        if (Process.GetProcessesByName("WindowsTerminal").FirstOrDefault(t => t.MainWindowHandle != 0) is { } console) ShowWindow(console.MainWindowHandle, 6);
        var p = Open(); Check(await Until(25, () => Title(GetForegroundWindow()) == "VoiceDive"), "the welcome window opens"); await Task.Delay(1200); Tap(0x0D); await Task.Delay(1200);
        // The model page now offers Bailian and OpenRouter. Tests still paste an OpenRouter key, which sits behind "I already have a key".
        Check(await Until(8, () => Press("I already have a key")), "the OpenRouter key field can be opened"); await Task.Delay(800); foreach (var c in "SKMADEUP") Tap((byte)c); await Task.Delay(300); Shot("key"); Tap(0x0D); await Task.Delay(1500); Shot("connected");
        string List() { using var q = Process.Start(new ProcessStartInfo("cmdkey", ["/list"]) { RedirectStandardOutput = true, UseShellExecute = false })!; return q.StandardOutput.ReadToEnd(); }
        Check(List().Contains("VoiceDive"), "the key is in the Credential Manager"); Tap(0x0D); await Task.Delay(1200); Shot("ready"); Tap(0x0D); Check(await Until(15, () => LogText().Contains("mic on")), "“Start Talking” starts the first session"); await Task.Delay(1200); Shot("first"); p.Kill(); p.WaitForExit();
        File.Delete(Path.Combine(home, "VoiceDive.log")); p = Open(); Check(await Until(20, () => LogText().Contains("mic on")), "the next time it starts by itself"); await Task.Delay(800); Shot("again"); File.WriteAllBytes(Path.Combine(say, "a.tmp"), File.ReadAllBytes(Path.Combine("voices", "en", "question.wav"))); File.Move(Path.Combine(say, "a.tmp"), Path.Combine(say, "a.wav"));
        Check(await Until(12, () => mock.Asked.Any(x => x.Path == "chat/completions")), "and the key from last time is used"); Check(!LogText().Contains("fatal") && !LogText().Contains("error:"), "no errors in the log"); Console.WriteLine(LogText()); p.Kill(); return bad == 0 ? 0 : 1;
    }

    /// <param name="a">the app, a folder with recordings, a folder for pictures and logs, the language, and "aloud" to play the recordings through the speaker, for a PC whose microphone hears its speaker</param>
    public static async Task<int> Run(string[] a)
    {
        var (app, voices, zh) = (Path.GetFullPath(a[0]), a[1], a.ElementAtOrDefault(3) == "zh"); var aloud = a.ElementAtOrDefault(4) == "aloud"; SetProcessDpiAwarenessContext(-4); shots = Path.GetFullPath(a[2]); Directory.CreateDirectory(shots); home = Path.Combine(shots, zh ? "资料夹 home" : "home"); var say = Path.Combine(home, "say"); Directory.CreateDirectory(say);
        File.WriteAllText(Path.Combine(home, "settings.json"), $"{{\"setupDone\": true, \"lang\": \"{(zh ? "zh" : "en")}\"}}"); using var mock = new Mock();
        var s = new ProcessStartInfo(app) { UseShellExecute = false }; foreach (var (k, v) in new[] { ("VOICEDIVE_HOME", home), ("VOICEDIVE_API", mock.At), ("VOICEDIVE_KEY", "sk-made-up"), ("VOICEDIVE_SAY", aloud ? "" : say), ("VOICEDIVE_VOICE", Path.GetFullPath(Path.Combine(voices, "..", "replies"))), ("VOICEDIVE_KEEP", aloud ? Path.Combine(shots, "heard.raw") : "") }) s.Environment[k] = v;
        using var p = Process.Start(s)!; int from = 0;
        async Task Speak(string name) { if (aloud) { var t = Clock.Now; for (var seen = ""; Clock.Now - t < 2.2;) { await Task.Delay(100); var r = LogText(); var now = r[Math.Max(0, r.LastIndexOf("reply starts"))..].Split('\n')[0]; if (now != seen) { seen = now; t = Clock.Now; } } } from = LogText().Length; if (aloud) { PlaySound(Path.Combine(voices, name + ".wav"), 0, 0x20001); return; } File.Copy(Path.Combine(voices, name + ".wav"), Path.Combine(say, name + ".tmp")); File.Move(Path.Combine(say, name + ".tmp"), Path.Combine(say, name + ".wav")); }
        bool Logged(string x) => LogText() is var t && t.Length > from && t.IndexOf(x, from, StringComparison.Ordinal) >= 0;
        try
        {
            if (Process.GetProcessesByName("WindowsTerminal").FirstOrDefault(t => t.MainWindowHandle != 0) is { } console) ShowWindow(console.MainWindowHandle, 6);   // the machine's own log is in the way
            Check(await Until(25, () => LogText().Contains("mic on")), "the app starts, loads the speech model and listens"); await Task.Delay(1500); Shot("listening");
            await Speak("open-notepad"); var opened = await Until(14, () => Class(GetForegroundWindow()) == "Notepad"); Check(opened, $"“open Notepad” brings Notepad to the front (now: {Title(GetForegroundWindow())})"); Shot("notepad"); await Task.Delay(2500);
            await Speak("write"); var pad = GetForegroundWindow(); var typed = await Until(14, () => Inside(pad).Contains(zh ? "牛奶" : "milk", StringComparison.OrdinalIgnoreCase)); Check(typed, $"“write …” types into it: “{Inside(pad)}”"); Shot("written"); await Until(5, () => Logged("reply starts")); await Task.Delay(2500);

            if (File.Exists(Path.Combine(voices, "click.wav")))
            {
                Front("Untitled"); Front("*Untitled"); await Task.Delay(500); await Speak("click"); Check(await Until(12, Menu), "“click Format” opens that menu"); Shot("clicked");
                keybd_event(0x1B, 0, 0, 0); keybd_event(0x1B, 0, 2, 0); await Task.Delay(1500); if (!LogText()[from..].Contains("utterance")) Console.WriteLine("     not heard");
            }
            var text = Path.Combine(home, "long.txt"); File.WriteAllLines(text, Enumerable.Range(1, 400).Select(i => $"Line {i} of a long text to scroll through")); using (Process.Start(new ProcessStartInfo("notepad.exe", [text]) { UseShellExecute = false })) { }
            await Until(8, () => Front("long")); await Task.Delay(1500); await Speak("scroll-down"); Check(await Until(12, () => Logged("scrolled at place")), "“scroll down” moves the text"); Shot("scrolled"); await Task.Delay(1500);
            await Speak("question"); Check(await Until(14, () => mock.Asked.Any(x => x.Path == "chat/completions" && x.Body.Contains("long")) && Logged("slow brain first token")), "a question reaches the slow brain, with the window that is in front"); await Task.Delay(700); Shot("answer"); await Task.Delay(2500);

            if (!aloud && File.Exists(Path.Combine(voices, "web.wav")) && new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles }.Select(f => Path.Combine(Environment.GetFolderPath(f), @"Microsoft\Edge\Application\msedge.exe")).FirstOrDefault(File.Exists) is { } edge)
            {
                var page = Path.Combine(home, "page.html"); File.WriteAllText(page, "<!doctype html><meta charset=utf-8><title>Test page</title><body style='font:20px Segoe UI;margin:40px' onscroll=\"document.title='Moved page'\"><h1>Hello</h1><p>Some text with the word weather in it.</p><button style='font-size:20px' onclick=\"document.title='Pressed page'\">Weather report</button><input placeholder='Search this page'>" + string.Concat(Enumerable.Range(1, 200).Select(i => $"<p>Paragraph {i}</p>")));
                using (Process.Start(new ProcessStartInfo(edge, ["--no-first-run", "--no-default-browser-check", "--user-data-dir=" + Path.Combine(Path.GetTempPath(), "edge" + Environment.TickCount64), "file:///" + page.Replace('\\', '/')]) { UseShellExecute = false })) { }
                Check(await Until(20, () => Front("Test page")), "a page is open in Edge"); await Task.Delay(2500); await Speak("web"); Check(await Until(12, () => Title(GetForegroundWindow()).StartsWith("Pressed page", StringComparison.Ordinal)), $"“click Weather report” presses the button on the page (now: {Title(GetForegroundWindow())})"); Shot("web");
                await Task.Delay(1500); await Speak("scroll-down"); Check(await Until(12, () => Title(GetForegroundWindow()).StartsWith("Moved page", StringComparison.Ordinal)), "“scroll down” moves the page"); Shot("web-scrolled"); await Task.Delay(1000); foreach (var e in Process.GetProcessesByName("msedge")) try { e.Kill(); } catch (Exception x) when (x is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                await Task.Delay(1000); Front("long"); await Task.Delay(700);
            }
            void Key(byte k, bool up) => keybd_event(k, 0, up ? 2u : 0, 0);
            async Task Chord() { Key((byte)'Q', false); await Task.Delay(60); Key(0x20, false); await Task.Delay(220); Key(0x20, true); await Task.Delay(40); Key((byte)'Q', true); }
            from = LogText().Length; await Chord(); Check(await Until(5, () => Logged("session lasted")), "Q + Space ends the session"); await Task.Delay(800); Shot("strip"); var before = Inside(GetForegroundWindow());
            from = LogText().Length; await Chord(); Check(await Until(6, () => Logged("mic on")), "Q + Space starts another"); await Task.Delay(300); Check(Inside(GetForegroundWindow()) == before, "and types nothing into the window in front");
            foreach (var c in "QUIZ") { Key((byte)c, false); await Task.Delay(25); Key((byte)c, true); await Task.Delay(60); } Key(0x20, false); Key(0x20, true); await Task.Delay(1300); Check(Inside(GetForegroundWindow()).StartsWith("quiz ", StringComparison.OrdinalIgnoreCase) || Inside(GetForegroundWindow()).Contains("quiz ", StringComparison.OrdinalIgnoreCase), "typing “quiz ” quickly arrives complete");
            if (aloud) { var n = Regex.Count(LogText(), "utterance committed"); var skipped = Regex.Count(LogText(), "own voice skipped"); Check(skipped > 0 && n <= Directory.GetFiles(voices, "*.wav").Length, $"it does not answer itself: {n} sentences taken, its own voice skipped {skipped} times"); }
            Check(!LogText().Contains("fatal") && !LogText().Contains("error:"), "no errors in the log"); Check(!p.HasExited, "the app is still running"); p.Refresh(); if (!p.HasExited) Console.WriteLine($"     memory {p.WorkingSet64 / 1e6:0} MB, processor {p.TotalProcessorTime.TotalSeconds:0.0} s in {(DateTime.Now - p.StartTime).TotalSeconds:0} s");
        }
        finally { if (!p.HasExited) p.Kill(); File.WriteAllLines(Path.Combine(shots, "asked.txt"), mock.Asked.Select(x => x.Path + "\n" + x.Body + "\n")); foreach (var n in Process.GetProcessesByName("notepad")) n.Kill(); }
        Console.WriteLine(LogText()); return bad == 0 ? 0 : 1;
    }
}
