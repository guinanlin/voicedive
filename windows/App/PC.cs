using System.Diagnostics;
using Microsoft.Win32;

namespace VoiceDive;

/// <summary>This PC: everything the session needs from Windows, in one place.</summary>
sealed class PC : IPlatform
{
    public Sight Sight { get; } public Hands Fingers { get; } public Loudspeaker Loudspeaker { get; } = new();
    public IEyes Eyes => Sight; public IHands Hands => Fingers; public IMicrophone Microphone { get; } public IVoice Voice => Loudspeaker; public IKeys Keys { get; } = new Vault();
    volatile AppIndex apps = new([]); public AppIndex Apps => apps;
    /// <summary>The list of apps was read anew.</summary>
    public Action? Reindexed;
    public PC(IMicrophone microphone) { Microphone = microphone; Sight = new(this); Fingers = new(this); }

    /// <summary>Reads the Start menu, which lists every app whichever way it was installed.</summary>
    public void Index()
    {
        var t = new Thread(() =>
        {
            var c = Clock.Now; List<AppEntry> l = [];
            try
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
                foreach (dynamic i in shell.NameSpace("shell:AppsFolder").Items())
                {
                    string name = i.Name, path = i.Path, exe = ""; try { exe = (string?)i.ExtendedProperty("System.Link.TargetParsingPath") ?? ""; } catch (Exception) { }
                    if (name.Length == 0 || name.Low().HasAny("uninstall", "卸载", "readme", "release notes", "license") || exe.Low().EndsWithAny(".url", ".txt", ".chm", ".html", ".htm", ".pdf", ".rtf") || path.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;
                    l.Add(new(name.Trim(), exe.Low().EndsWith(".exe", StringComparison.Ordinal) ? Path.GetFileNameWithoutExtension(exe).Low() : "", @"shell:AppsFolder\" + path));
                }
            }
            catch (Exception e) { Log.Note("apps could not be listed: " + e.GetType().Name); }
            var id = Path.GetFileNameWithoutExtension(Native.Opener("https") ?? "").Low(); apps = new(l, l.FirstOrDefault(a => a.Id.Length > 0 && a.Id == id)); Sight.Forget();
            Log.Note($"{l.Count} apps in {(Clock.Now - c) * 1000:0} ms"); Reindexed?.Invoke();
        }) { IsBackground = true, Name = "apps" };
        t.SetApartmentState(ApartmentState.STA); t.Start();
    }
    public bool Opens(string scheme) { using var k = Registry.ClassesRoot.OpenSubKey(scheme); return k?.GetValue("URL Protocol") != null; }
    public void Show(string file) { try { using var p = Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { file } }); } catch (Exception e) when (e is System.ComponentModel.Win32Exception or FileNotFoundException) { Log.Note("no editor"); } }
    public static bool Dark { get { using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"); return k?.GetValue("AppsUseLightTheme") is 0; } }
}

/// <summary>Keeps the key in the Windows Credential Manager, readable for this user of this PC only.</summary>
sealed unsafe class Vault : IKeys
{
    const string OpenRouter = "VoiceDive OpenRouter", Bailian = "VoiceDive Bailian";
    static string Name(string home) => home == "bailian" ? Bailian : OpenRouter;
    public string? Read() => Read("openrouter");
    public bool Write(string key) => Write("openrouter", key);
    public string? Read(string home)
    {
        if (!Native.CredRead(Name(home), 1, 0, out var c)) return null;
        try { return c->Size > 0 ? new string((char*)c->Blob, 0, c->Size / 2) : null; } finally { Native.CredFree(c); }
    }
    public bool Write(string home, string key)
    {
        var name = Name(home); var user = home == "bailian" ? "bailian" : "openrouter";
        fixed (char* n = name, u = user, k = key)
        {
            var c = new Native.CREDENTIAL { Type = 1, Target = n, User = u, Blob = (byte*)k, Size = key.Length * 2, Persist = 2 };
            return Native.CredWrite(&c, 0) && Read(home) == key;
        }
    }
}
