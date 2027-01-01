using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace VoiceDive;

/// <summary>Stands in for OpenRouter in tests: same addresses, same shapes, answers made up by a few rules. Costs nothing and needs no key.</summary>
public sealed class Mock : IDisposable
{
    readonly HttpListener door = new(); public string At { get; }
    /// <summary>Everything that was asked: the address and the body.</summary>
    public readonly ConcurrentQueue<(string Path, string Body)> Asked = new();
    /// <summary>What the slow brain says to a sentence, before the usual rules are tried.</summary>
    public Func<string, string, string?> Script = (_, _) => null;
    public Mock()
    {
        for (int port = 18080; ; port++) try { door.Prefixes.Clear(); door.Prefixes.Add(At = $"http://localhost:{port}/"); door.Start(); break; } catch (HttpListenerException) when (port < 18180) { door = new(); }
        _ = Serve();
    }
    public void Dispose() => door.Close();
    async Task Serve() { while (true) { HttpListenerContext c; try { c = await door.GetContextAsync().ConfigureAwait(false); } catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException) { return; } _ = Task.Run(() => Answer(c)); } }
    async Task Answer(HttpListenerContext c)
    {
        try
        {
            var path = c.Request.Url!.AbsolutePath.Trim('/'); string body; using (var r = new StreamReader(c.Request.InputStream, Encoding.UTF8)) body = await r.ReadToEndAsync(); if (path != "key") Asked.Enqueue((path, body));
            if (path == "chat/completions") { await Stream(c, body); return; }
            var (code, o) = path switch { "key" or "models" => (c.Request.Headers["Authorization"] is "Bearer none" or null ? 401 : 200, "{\"data\":{}}"), "decisions" or "systemone" => (200, Decide(body)), "auth/keys" => (200, "{\"key\":\"sk-made-up\"}"), _ => (404, "{}") };
            c.Response.StatusCode = code; c.Response.ContentType = "application/json"; await c.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(o)); c.Response.Close();
        }
        catch (Exception e) when (e is HttpListenerException or IOException or ObjectDisposedException or InvalidOperationException) { }
    }
    static string Said(string s) => Regex.Match(s, "(?:用户说：|The user said: )(.*)").Groups[1].Value.Trim();

    static string Decide(string body)
    {
        var q = JsonNode.Parse(body)!; var state = (string)q["state"]!; var said = Said(state).ToLowerInvariant(); var choices = Regex.Matches(state, @"^(c\d+) (.*)$", RegexOptions.Multiline).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.ToLowerInvariant()); string pick = "plan";
        if (Regex.Match(said, @"^(?:click|press|点一下|点) ?(?:the |on )?(.+?)(?: button)?[.。]?$") is { Success: true } m && choices.Where(x => x.Value.Contains(m.Groups[1].Value)).OrderBy(x => x.Value.Length).FirstOrDefault().Key is { } id) pick = id;
        else if (Regex.IsMatch(said, @"\?|？|吗|什么|what|who|when")) pick = "answer";
        return new JsonObject { ["answers"] = new JsonObject { ["next"] = new JsonObject { ["choice"] = pick, ["probabilities"] = new JsonObject { [pick] = 0.94 } }, ["risky"] = new JsonObject { ["noul"] = 0.02 }, ["finished"] = new JsonObject { ["noul"] = 0.96 }, ["single"] = new JsonObject { ["noul"] = 0.95 } }, ["usage"] = new JsonObject { ["input_tokens"] = 700, ["output_tokens"] = 4, ["cost"] = 0.00002 } }.ToJsonString();
    }
    async Task Stream(HttpListenerContext c, string body)
    {
        var user = JsonNode.Parse(body)!["messages"]![1]!["content"]!; var text = user is JsonArray a ? (string)a[0]!["text"]! : (string)user!; var said = Said(text); var script = Script(said, text) ?? Usual(said, text);
        c.Response.ContentType = "text/event-stream"; c.Response.SendChunked = true;
        async Task Send(JsonObject o) { await c.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes("data: " + o.ToJsonString() + "\n\n")); await c.Response.OutputStream.FlushAsync(); }
        foreach (var piece in script.Chunk(7)) { await Send(new() { ["choices"] = new JsonArray(new JsonObject { ["delta"] = new JsonObject { ["content"] = new string(piece) } }) }); await Task.Delay(4); }
        await Send(new() { ["choices"] = new JsonArray(), ["usage"] = new JsonObject { ["prompt_tokens"] = 1200, ["completion_tokens"] = 30, ["cost"] = 0.00008 } }); await c.Response.OutputStream.WriteAsync("data: [DONE]\n\n"u8.ToArray()); c.Response.Close();
    }
    static string Usual(string said, string all)
    {
        if (Regex.Match(said, @"(?:write|type)[:,]? (.+?)[.]?$", RegexOptions.IgnoreCase) is { Success: true } w) return $"TYPE {w.Groups[1].Value}\nSAY It is written\nDONE\n";
        if (Regex.Match(said, @"(?:写上|写下|输入)[:：，,]?(.+?)[。]?$") is { Success: true } x) return $"TYPE {x.Groups[1].Value}\nSAY 写好了\nDONE\n";
        if (Regex.IsMatch(said, "email|mail|邮件", RegexOptions.IgnoreCase)) return "MAIL someone@example.com | Happy New Year | Hello,\\n\\nall the best for the new year.\nSAY The mail is ready\nDONE\n";
        return said.Any(ch => ch > 0x2E80) ? "SAY 我是演练用的假模型\n" : "SAY I am only a stand-in\n";
    }
}
