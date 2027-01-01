using System.Text.Json;
using System.Text.Json.Nodes;
using static VoiceDive.Lang;

namespace VoiceDive;

/// <summary>Where the cursor is: in a box of one line, of several, not in a text box, or the app does not tell.</summary>
public enum Cursor { Unknown, None, Line, Area }

/// <summary>Everything about the thing that has the cursor, read in one go.</summary>
/// <param name="Text">What is in the box; null when it is no box for messages.</param>
/// <param name="Chosen">How many characters are selected; null when the app does not tell.</param>
public sealed record Focus(Cursor Cursor = Cursor.Unknown, string? Text = null, int? Chosen = null, int Total = 0, Rect? Frame = null, bool Secure = false);

/// <summary>Keeps a live, local picture of the screen.</summary>
public interface IEyes
{
    ScreenState State { get; }
    bool Watching { get; }
    Task Start();
    void Stop();
    /// <summary>Replaces the live screen with a made-up one, for rehearsals.</summary>
    void Pretend(ScreenState s);
    void Refresh(double after);
    /// <summary>Starts watching for movement; Moved then tells how much of an area, from top to bottom, has changed since.</summary>
    void Mark();
    double Moved(Rect area);
    Task<Focus> Focus();
    /// <summary>The front window as a small JPEG, for questions that need the actual picture.</summary>
    Task<(byte[] Jpeg, Rect Area)?> Picture();
    /// <summary>Where to put the pointer so that a scroll moves the content the user is looking at, best place first, with the area that should move.</summary>
    Task<List<(Pt At, Rect Area)>> ScrollSpots(WindowInfo w, Pt? keep);
    /// <summary>The program in front at this moment, even if the picture is a little older.</summary>
    WindowInfo? Front();
}

/// <summary>The only place that sends mouse and keyboard events. Every event re-checks the stop counter.</summary>
public interface IHands
{
    /// <summary>In a rehearsal actions are only reported and nothing is sent to the system.</summary>
    bool Dry { get; }
    int Current { get; }
    /// <summary>Everything queued before this call is dropped.</summary>
    void Stop();
    Task<bool> Perform(Act a, int epoch);
    Task<bool> Scroll(int n, Pt at, double page, int epoch);
    /// <summary>Where the pointer is, and where this app last put it.</summary>
    Pt? Pointer { get; }
    Pt? Put { get; }
}

public interface IMicrophone
{
    /// <summary>Delivers 16 kHz mono in pieces of 20 ms until it is stopped. Throws a HearingException with the reason when there is no sound to be had.</summary>
    void Start(Action<float[]> frame);
    void Stop();
}
public sealed class HearingException(string why) : Exception(why);

public interface IVoice
{
    /// <summary>Speaks after whatever is being said already.</summary>
    void Speak(string text, bool chinese);
    void Stop();
    bool Speaking { get; }
    /// <summary>When the last sound ended, on the Clock.</summary>
    double QuietSince { get; }
}

public interface IKeys
{
    string? Read();
    bool Write(string key);
    /// <summary>The key kept for one model service. The older single key is OpenRouter.</summary>
    string? Read(string home) => Read();
    bool Write(string home, string key) => Write(key);
}

public interface IPlatform
{
    IEyes Eyes { get; }
    IHands Hands { get; }
    IMicrophone Microphone { get; }
    IVoice Voice { get; }
    IKeys Keys { get; }
    AppIndex Apps { get; }
    /// <summary>Whether some app opens addresses of this kind, for example "lark".</summary>
    bool Opens(string scheme);
    /// <summary>Shows a text file in an editor.</summary>
    void Show(string file);
}

/// <param name="Id">The program's file name in small letters, or "" when it is not known.</param>
/// <param name="Target">What opens it.</param>
public sealed record AppEntry(string Name, string Id, string Target);

/// <summary>Installed apps by every name a person might say.</summary>
public sealed class AppIndex
{
    readonly Dictionary<string, AppEntry> byName = [];
    public IReadOnlyList<string> Names { get; }
    public AppIndex(IEnumerable<AppEntry> apps, AppEntry? browser = null)
    {
        var all = apps.GroupBy(a => a.Name).Select(g => g.First()).ToList(); Names = [.. all.Select(a => a.Name)];
        foreach (var a in all) byName[Norm(a.Name)] = a;
        foreach (var (spoken, real) in alias) if (!byName.ContainsKey(spoken)) foreach (var r in real) if (byName.TryGetValue(r, out var a)) { byName[spoken] = a; break; }
        // By the program's own name last, and only the ones that look like names.
        foreach (var a in all) if (a.Id.Length > 2) byName.TryAdd(Norm(a.Id), a);
        if (browser != null) foreach (var n in new[] { "浏览器", "默认浏览器", "browser", "webbrowser" }) byName.TryAdd(n, browser);
    }
    /// <summary>What people say on the left; what Windows calls it, in either language, on the right.</summary>
    static readonly (string, string[])[] alias =
    [
        ("设置", ["settings"]), ("系统设置", ["设置", "settings"]), ("windows设置", ["设置", "settings"]), ("settings", ["设置"]), ("systemsettings", ["settings", "设置"]), ("windowssettings", ["settings", "设置"]), ("控制面板", ["controlpanel"]), ("controlpanel", ["控制面板"]),
        ("chrome", ["googlechrome"]), ("谷歌浏览器", ["googlechrome"]), ("谷歌", ["googlechrome"]), ("edge", ["microsoftedge"]), ("edge浏览器", ["microsoftedge"]), ("火狐", ["firefox"]), ("火狐浏览器", ["firefox"]), ("vscode", ["visualstudiocode"]),
        ("文件管理器", ["文件资源管理器", "fileexplorer"]), ("资源管理器", ["文件资源管理器", "fileexplorer"]), ("我的电脑", ["文件资源管理器", "fileexplorer"]), ("此电脑", ["文件资源管理器", "fileexplorer"]), ("explorer", ["fileexplorer", "文件资源管理器"]), ("fileexplorer", ["文件资源管理器"]), ("文件资源管理器", ["fileexplorer"]), ("files", ["fileexplorer", "文件资源管理器"]),
        ("记事本", ["notepad"]), ("notepad", ["记事本"]), ("备忘录", ["记事本", "notepad"]), ("便签", ["便笺", "stickynotes"]), ("便笺", ["stickynotes"]), ("计算器", ["calculator"]), ("calculator", ["计算器"]), ("画图", ["paint"]), ("paint", ["画图"]), ("照片", ["photos"]), ("相册", ["照片", "photos"]), ("photos", ["照片"]),
        ("截图工具", ["snippingtool"]), ("snippingtool", ["截图工具"]), ("时钟", ["clock"]), ("clock", ["时钟"]), ("日历", ["calendar", "outlook"]), ("相机", ["camera"]), ("camera", ["相机"]), ("应用商店", ["microsoftstore"]), ("store", ["microsoftstore"]), ("终端", ["terminal", "windowsterminal", "windowspowershell", "命令提示符"]), ("terminal", ["终端", "windowsterminal", "windowspowershell"]), ("命令行", ["终端", "terminal", "命令提示符"]), ("任务管理器", ["taskmanager"]), ("taskmanager", ["任务管理器"]),
        ("微信", ["wechat", "weixin"]), ("wechat", ["微信"]), ("企业微信", ["wecom", "wxwork"]), ("飞书", ["feishu", "lark"]), ("feishu", ["飞书", "lark"]), ("lark", ["飞书", "feishu"]), ("钉钉", ["dingtalk"]), ("dingtalk", ["钉钉"]), ("网易云音乐", ["neteasecloudmusic"]), ("网易云", ["网易云音乐", "neteasecloudmusic"]), ("哔哩哔哩", ["bilibili"]), ("豆包", ["doubao"]),
        ("word", ["microsoftword"]), ("excel", ["microsoftexcel"]), ("powerpoint", ["microsoftpowerpoint"]), ("ppt", ["powerpoint", "microsoftpowerpoint"]), ("outlook", ["outlook(new)", "microsoftoutlook", "outlook(classic)", "outlook(新)"]), ("邮件", ["mail", "outlook", "outlook(new)"]), ("mail", ["邮件", "outlook", "outlook(new)", "outlook(新)"]), ("邮箱", ["邮件", "mail", "outlook", "outlook(new)"]), ("notes", ["记事本", "notepad"]), ("teams", ["microsoftteams"]),
    ];
    public static string Norm(string s) => new([.. s.Low().Where(c => !char.IsWhiteSpace(c) && c is not ('\u200e' or '-'))]);
    public AppEntry? Find(string name) => byName.GetValueOrDefault(Norm(name));
    /// <summary>The app's own name for what was said.</summary>
    public string? Resolve(string name) => Find(name)?.Name;
    /// <summary>An app by its program, for agents that go by another name.</summary>
    public AppEntry? ByProgram(string id) => byName.Values.FirstOrDefault(a => a.Id == id);
    /// <summary>An app from the Store by the name Windows knows it by.</summary>
    public AppEntry? ByTarget(string aumid) => byName.Values.FirstOrDefault(a => a.Target.EndsWith(aumid, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Notes timings and lane names only; never what was on screen or what was said.</summary>
public static class Log
{
    static readonly Lock gate = new(); static string? file;
    /// <summary>Where the log goes, besides the console. It starts afresh when it has grown large.</summary>
    public static string? File { get => file; set { file = value; if (value != null) try { Directory.CreateDirectory(Path.GetDirectoryName(value)!); if (new FileInfo(value) is { Exists: true, Length: > 2_000_000 }) System.IO.File.Move(value, value + ".old", true); } catch (IOException) { } } }
    public static bool Aloud = true;
    public static void Note(string s)
    {
        var line = $"{DateTime.Now:HH:mm:ss.fff} {s}";
        lock (gate) { if (Aloud) Console.Error.WriteLine(line); if (file != null) try { System.IO.File.AppendAllText(file, line + "\n"); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    }
}

/// <summary>The few things that are remembered between runs, in one small file.</summary>
public sealed class Settings
{
    readonly string? file; readonly JsonObject all = [];
    public Settings(string? file = null)
    {
        this.file = file;
        if (file != null && File.Exists(file)) try { if (JsonNode.Parse(File.ReadAllText(file)) is JsonObject o) foreach (var (k, v) in o.ToList()) { o.Remove(k); all[k] = v; } } catch (JsonException) { Log.Note("settings could not be read"); }
    }
    public bool Bool(string k, bool or = false) => all[k] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : or;
    public int Int(string k, int or = 0) => all[k] is JsonValue v && v.TryGetValue<int>(out var n) ? n : or;
    public string? Text(string k) => all[k] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    public string[]? List(string k) => all[k] is JsonArray a ? [.. a.Select(x => x?.ToString() ?? "")] : null;
    public void Set(string k, JsonNode? v) { all[k] = v; if (file != null) try { Files.Replace(file, all.ToJsonString(new() { WriteIndented = true, Encoder = Json.Loose.Encoder })); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Note("settings not saved: " + e.GetType().Name); } }
}

/// <summary>Keeps the memory document on disk and notices when the user edits it by hand.</summary>
public sealed class Memory
{
    public Notebook Book { get; private set; } = new();
    public string? File { get; private set; }
    DateTime stamp;
    /// <summary>Successful changes, so a reply can be checked against what really happened.</summary>
    public int Edits { get; private set; }
    public Action? Changed;

    public Memory(string? file) { File = file; Reload(); }
    /// <summary>One document whatever the language; a new one is named in the language of the day.</summary>
    public static string In(string folder) { string[] names = ["记忆.md", "Memory.md"]; return Path.Combine(folder, names.FirstOrDefault(n => System.IO.File.Exists(Path.Combine(folder, n))) ?? L(names[0], names[1])); }
    /// <summary>Uses a made-up document that is never written down, for rehearsals.</summary>
    public void Pretend(string text) { File = null; Book = new(text); }

    /// <summary>Picks up edits made in another app; cheap enough to call for every sentence.</summary>
    public void Reload()
    {
        if (File == null || !System.IO.File.Exists(File)) return;
        try { var d = System.IO.File.GetLastWriteTimeUtc(File); if (d == stamp) return; var t = System.IO.File.ReadAllText(File); stamp = d; Book = new(t); Log.Note($"memory: {Book.Words.Count} words, {Book.Facts.Count} facts"); Changed?.Invoke(); }
        catch (IOException) { }   // the editor is just saving it; the next sentence tries again
    }
    /// <summary>Applies a change to the latest version of the file and writes it back.</summary>
    public bool Edit(Func<Notebook, bool> change)
    {
        Reload(); var b = new Notebook(Book.Text);
        if (!change(b)) return false;
        if (File != null)
            try { Files.Replace(File, b.Text); stamp = System.IO.File.GetLastWriteTimeUtc(File); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Note("memory not saved: " + e.GetType().Name); return false; }
        Book = b; Edits++; Changed?.Invoke(); return true;
    }
}

/// <summary>Spoken replies, and telling them from the user's voice when the microphone picks them up.</summary>
public sealed class Mouth(IVoice voice)
{
    sealed class Saying(string text, double at) { public readonly string Text = text; public readonly double At = at; public double End = double.NaN; public bool Cut; }
    readonly List<Saying> said = [];
    public bool Enabled = true;
    public Action<string>? OnSay;
    public bool Speaking => voice.Speaking;
    public double QuietSince => voice.QuietSince;
    public void Say(string s, bool interrupt = false)
    {
        if (s.Length == 0) return;
        OnSay?.Invoke(s);
        if (!Enabled) return;
        if (interrupt) Stop();
        Note(); said.Add(new(s, Clock.Now)); if (said.Count > 12) said.RemoveAt(0); voice.Speak(s, Chinese(s));
    }
    public void Stop() { if (voice.Speaking) foreach (var s in said) if (double.IsNaN(s.End)) s.Cut = true; voice.Stop(); Note(); }
    void Note() { if (!voice.Speaking) foreach (var s in said) if (double.IsNaN(s.End)) s.End = Math.Max(s.At, voice.QuietSince); }
    /// <summary>What was heard without our own voice. With headphones, or an echo canceller, the microphone is quiet while we speak, and nothing is taken away.</summary>
    /// <param name="since">When the text begins.</param>
    /// <param name="loud">Whether the microphone heard anything between two moments.</param>
    /// <param name="voiceAt">When the microphone last heard something.</param>
    public string Without(string heard, double since, double voiceAt, Func<double, double, bool> loud)
    {
        Note(); var now = Clock.Now; var l = Heard(since, loud).Select(s => new Echo.Said(s.Text, double.IsNaN(s.End) || voiceAt < s.End + 0.35, s.Cut, s.At < since - 0.3)).ToList();
        if (l.Count == 0) return heard; var left = Echo.Strip(heard, l); if (voiceAt >= voice.QuietSince + 0.35 || Reflex.Match(left) != null) return left;
        // Nobody made a sound after we had finished. Then a single odd word is our own voice, heard wrongly, and so is what sounds like it, or is no longer than what we said.
        if (Echo.Count(left) < 2 || Echo.Garbled(left, l, voice.Speaking)) return ""; if (left == heard) return left;
        double spoken = 0; var brief = true; foreach (var s in said.Where(s => l.Any(x => x.Text == s.Text))) { var all = Echo.Syllables(s.Text); if (double.IsNaN(s.End)) { spoken += Math.Min(all, (now - s.At) * 6); brief &= now - s.At < 2.5; } else spoken += all; }
        return brief && Echo.Syllables(heard) <= spoken + 1 ? "" : left;
    }
    IEnumerable<Saying> Heard(double since, Func<double, double, bool> loud) => said.Where(s => !(s.End < since - 0.3) && loud(s.At, double.IsNaN(s.End) ? Clock.Now : s.End + 0.3));
    /// <summary>Whether all of it was heard while we were speaking ourselves.</summary>
    public bool Covers(double since, double voiceAt, Func<double, double, bool> loud) { Note(); return voiceAt < voice.QuietSince + 0.35 && Heard(since, loud).Any(); }
    /// <summary>A Chinese voice reads English names as well; an English one skips Chinese, so it is only for sentences that are mostly English.</summary>
    static bool Chinese(string s) { var han = s.Count(c => c > 0x2E80); return Zh ? han > 0 : han * 2 > s.Length; }
}
