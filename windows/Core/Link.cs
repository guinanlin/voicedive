using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using static VoiceDive.Lang;

namespace VoiceDive;

/// <summary>
/// Signs in to OpenRouter in the browser and gets a key for this PC, so nobody has to copy one.
/// The browser comes back to a one-time address on this PC; only this app knows the verifier that turns the code into a key.
/// </summary>
public sealed class Link(Brain brain, IKeys keys, Action<string> open)
{
    public enum Steps { Idle, Waiting, Checking, Done, Failed }
    public Steps Step { get; private set; } = brain.Key == null ? Steps.Idle : Steps.Done;
    /// <summary>Why it did not work, in words for the user.</summary>
    public string Problem { get; private set; } = "";
    public Action? Changed;
    /// <summary>The browser has come back.</summary>
    public Action? Returned;
    CancellationTokenSource? waiting;
    void Set(Steps s, string problem = "") { Step = s; Problem = problem; Changed?.Invoke(); }

    public static string Random() => UrlSafe(RandomNumberGenerator.GetBytes(32));
    public static string Challenge(string verifier) => UrlSafe(SHA256.HashData(Encoding.UTF8.GetBytes(verifier)));
    static string UrlSafe(byte[] b) => Convert.ToBase64String(b).Replace('+', '-').Replace('/', '_').TrimEnd('=');
    public static string Page(int port, string challenge, string state) => $"https://openrouter.ai/auth?callback_url={Uri.EscapeDataString($"http://localhost:{port}/callback")}&code_challenge={challenge}&code_challenge_method=S256&state={state}";
    /// <summary>The code in the browser's request, if it answers our own question.</summary>
    public static string? Code(string request, string state)
    {
        var w = request.Split("\r\n")[0].Split(' '); if (w.Length < 2 || w[0] != "GET" || !w[1].StartsWith("/callback?", StringComparison.Ordinal)) return null;
        string? V(string n) => w[1][10..].Split('#')[0].Split('&').Select(p => p.Split('=', 2)).Where(p => p.Length == 2 && p[0] == n).Select(p => Uri.UnescapeDataString(p[1].Replace('+', ' '))).FirstOrDefault();
        return V("state") == state && V("code") is { Length: > 0 } c ? c : null;
    }

    public async Task Start()
    {
        Cancel(); brain.Use(ModelHome.OpenRouter, keys.Read("openrouter"), brain.Workspace); var verifier = Random(); var state = Random(); Set(Steps.Waiting); var cts = waiting = new CancellationTokenSource(TimeSpan.FromMinutes(10));   // the code is good for ten minutes
        List<TcpListener> doors = []; string? code = null;
        try
        {
            var four = new TcpListener(IPAddress.Loopback, 0); four.Start(); doors.Add(four); var port = ((IPEndPoint)four.LocalEndpoint).Port;
            try { var six = new TcpListener(IPAddress.IPv6Loopback, port); six.Start(); doors.Add(six); } catch (SocketException) { }   // "localhost" means this one first in most browsers; they try the other one next
            open(Page(port, Challenge(verifier), state));
            var visits = doors.ToDictionary(d => d, d => d.AcceptTcpClientAsync(cts.Token).AsTask());
            while (code == null) { var t = await Task.WhenAny(visits.Values); var d = visits.First(v => v.Value == t).Key; using var c = await t; visits[d] = d.AcceptTcpClientAsync(cts.Token).AsTask(); code = await Serve(c, state, cts.Token); }
        }
        catch (OperationCanceledException) { if (waiting == cts) Set(Steps.Failed, L("等太久了，再点一次", "That took too long. Click once more")); return; }
        catch (Exception e) when (e is SocketException or IOException) { Log.Note("sign-in: " + e.GetType().Name); if (waiting == cts) Set(Steps.Failed, L("没能打开本机的回传地址，可以改用粘贴密钥", "Could not open the return address on this PC. You can paste a key instead")); return; }
        finally { foreach (var d in doors) d.Stop(); }
        if (waiting != cts) return;
        waiting = null; Set(Steps.Checking); Returned?.Invoke();
        if (await Task.Run(() => brain.Redeem(code, verifier)) is { } k && keys.Write("openrouter", k)) Accept(); else Set(Steps.Failed, L("OpenRouter 没有给出密钥，再试一次，或者粘贴密钥", "OpenRouter gave no key. Try again, or paste one"));
    }
    public void Cancel() { var c = waiting; waiting = null; c?.Cancel(); if (Step == Steps.Waiting) Set(brain.Key == null ? Steps.Idle : Steps.Done); }

    /// <summary>Answers one request of the browser. One that says nothing is not waited for.</summary>
    static async Task<string?> Serve(TcpClient c, string state, CancellationToken ct)
    {
        try
        {
            using var quick = CancellationTokenSource.CreateLinkedTokenSource(ct); quick.CancelAfter(1500);
            var s = c.GetStream(); var b = new byte[16_384]; var n = 0;
            while (n < b.Length && !Encoding.ASCII.GetString(b, 0, n).Contains("\r\n\r\n", StringComparison.Ordinal)) { var k = await s.ReadAsync(b.AsMemory(n), quick.Token); if (k == 0) break; n += k; }
            var code = Code(Encoding.UTF8.GetString(b, 0, n), state); var body = Encoding.UTF8.GetBytes(Html(code != null));
            var head = $"HTTP/1.1 {(code == null ? "404 Not Found" : "200 OK")}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n";
            try { await s.WriteAsync(Encoding.ASCII.GetBytes(head), quick.Token); await s.WriteAsync(body, quick.Token); c.Client.Shutdown(SocketShutdown.Send); } catch (Exception e) when (e is IOException or SocketException or OperationCanceledException) { }
            return code;
        }
        catch (Exception e) when (e is IOException or SocketException || e is OperationCanceledException && !ct.IsCancellationRequested) { return null; }
    }
    /// <summary>Checks a pasted key with OpenRouter before keeping it.</summary>
    public async Task Paste(string s)
    {
        var k = s.Trim(); if (k.Length == 0) return;
        var c = waiting; waiting = null; c?.Cancel(); Set(Steps.Checking); brain.Use(ModelHome.OpenRouter, brain.Key, brain.Workspace);
        switch (await Task.Run(() => brain.Accepts(k)))
        {
            case false: Set(Steps.Failed, L("这个密钥 OpenRouter 不认，检查一下是否复制完整", "OpenRouter does not know this key. Was all of it copied?")); break;
            case null: Set(Steps.Failed, L("连不上 OpenRouter，检查一下网络", "OpenRouter cannot be reached. Check the network")); break;
            default: if (keys.Write("openrouter", k)) Accept(); else Set(Steps.Failed, L("没能存进 Windows 的凭据管理器", "The key could not be saved in the Windows Credential Manager")); break;
        }
    }
    void Accept() { brain.Key = keys.Read(brain.Home == ModelHome.Bailian ? "bailian" : "openrouter"); Set(Steps.Done); _ = brain.Warm(); }
    /// <summary>Checks a Bailian key and workspace, then keeps the key. The workspace itself is not a secret.</summary>
    public async Task PasteBailian(string key, string workspace)
    {
        var k = key.Trim(); if (k.Length == 0) return;
        var c = waiting; waiting = null; c?.Cancel(); Set(Steps.Checking);
        if (Brain.Clean(workspace) is not { } id) { Set(Steps.Failed, L("业务空间 ID 不对，到百炼的业务空间管理里复制", "That workspace ID does not look right. Copy it from Bailian workspace management")); return; }
        brain.Use(ModelHome.Bailian, brain.Key, id);
        switch (await Task.Run(() => brain.Accepts(k)))
        {
            case false: Set(Steps.Failed, brain.Problem.Length > 0 ? brain.Problem : L("这个密钥百炼不认，检查一下是否复制完整，以及业务空间是否在北京", "Bailian does not know this key. Was all of it copied, and is the workspace in Beijing?")); break;
            case null: Set(Steps.Failed, L("连不上百炼，检查一下网络", "Bailian cannot be reached. Check the network")); break;
            default: if (keys.Write("bailian", k)) Accept(); else Set(Steps.Failed, L("没能存进 Windows 的凭据管理器", "The key could not be saved in the Windows Credential Manager")); break;
        }
    }
    /// <summary>Shows the key already kept for this service, if there is one.</summary>
    public void Show(ModelHome home, string? workspace)
    {
        Cancel(); brain.Use(home, keys.Read(home == ModelHome.Bailian ? "bailian" : "openrouter"), workspace); Set(brain.Key == null ? Steps.Idle : Steps.Done);
    }

    static string Html(bool ok) => $$"""
        <!doctype html><html lang="{{L("zh", "en")}}"><meta charset="utf-8"><meta name="viewport" content="width=device-width"><title>VoiceDive</title>
        <style>body{margin:0;height:100vh;display:grid;place-items:center;color:#fff;font:17px "Segoe UI","Microsoft YaHei UI",sans-serif;text-align:center;background:radial-gradient(120% 90% at 50% 0,#2aa7de,#0b4f8c 45%,#041c38)}h1{font-size:34px;font-weight:600;margin:0 0 10px}p{opacity:.75;margin:0}</style>
        <main><h1>{{(ok ? L("连接好了", "Connected") : L("这个链接已经失效", "This link no longer works"))}}</h1><p>{{(ok ? L("可以关掉这一页，回到 VoiceDive。", "You can close this page and go back to VoiceDive.") : L("请回到 VoiceDive 再点一次连接。", "Please go back to VoiceDive and click Connect again."))}}</p></main></html>
        """;
}
