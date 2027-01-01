using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using static VoiceDive.Lang;

namespace VoiceDive;

/// <summary>Which model service the fast brain and the slow brain talk to.</summary>
public enum ModelHome { Bailian, OpenRouter }

/// <summary>Talks to the models. Keeps connections warm and uses whichever network route answers first.</summary>
public sealed class Brain
{
    /// <summary>Tried in order; one that refuses (for example because it is not offered in this region) is skipped for the rest of the run.</summary>
    public static string[] FastModels = ["perplexity/guardian-1-decider", "nvidia/nemotron-3.5-decision-8b", "cloudflare/clef-flash", "subquadratic/subq-snap-1.3"];
    public static string Slow = "qwen/qwen3.8-flash";
    public const string BailianFast = "decision-model", BailianSlow = "qwen3.8-flash";
    string at; readonly HttpClient system, direct; volatile HttpClient session;
    readonly Lock gate = new(); Usage used; readonly HashSet<string> refused = []; volatile string problem = ""; volatile string? key;
    /// <summary>Why the last request failed, in words for the user.</summary>
    public string Problem => problem;
    public string? Key { get => key; set => key = string.IsNullOrWhiteSpace(value) ? null : value.Trim(); }
    /// <summary>The service in use. Bailian is the default; OpenRouter stays available.</summary>
    public ModelHome Home { get; private set; }
    /// <summary>The Bailian workspace whose Beijing address is called. Empty until the user fills it in.</summary>
    public string? Workspace { get; private set; }
    /// <summary>Everything used since the app was opened.</summary>
    public Usage Used { get { lock (gate) return used; } }
    /// <summary>Called after every answer with what it took, on any thread.</summary>
    public Action<Usage>? OnUse;
    void Count(Usage u) { if (u == default) return; lock (gate) used += u; OnUse?.Invoke(u); }
    bool Bailian => Home == ModelHome.Bailian;
    string Ping => Bailian ? "models" : "key";

    readonly bool pinned;
    public Brain(string? key = null, string? at = null) : this(ModelHome.OpenRouter, key, null, at) { }
    public Brain(ModelHome home, string? key, string? workspace, string? at = null)
    {
        Home = home; Workspace = Clean(workspace); pinned = at != null; this.at = at ?? Address(home, Workspace); Key = key;
        static HttpClient Route(bool proxy) => new(new SocketsHttpHandler { UseProxy = proxy, PooledConnectionIdleTimeout = TimeSpan.FromSeconds(90), PooledConnectionLifetime = TimeSpan.FromMinutes(10), ConnectTimeout = TimeSpan.FromSeconds(6), AutomaticDecompression = DecompressionMethods.All, EnableMultipleHttp2Connections = true }) { Timeout = Timeout.InfiniteTimeSpan, DefaultRequestVersion = HttpVersion.Version20, DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower };
        system = Route(true); direct = Route(false); session = system;
    }
    /// <summary>Points this brain at the other service, or at another Bailian workspace, without dropping the warm connections.</summary>
    public void Use(ModelHome home, string? key, string? workspace, string? address = null)
    {
        Home = home; Workspace = Clean(workspace); if (address != null) at = address; else if (!pinned) at = Address(home, Workspace); Key = key; lock (gate) refused.Clear(); problem = "";
    }
    public static string? Clean(string? workspace)
    {
        var s = workspace?.Trim(); return s is { Length: >= 3 and <= 80 } && s.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') ? s : null;
    }
    public static string Address(ModelHome home, string? workspace) => home != ModelHome.Bailian ? "https://openrouter.ai/api/v1/" : Clean(workspace) is { } id ? $"https://{id}.cn-beijing.maas.aliyuncs.com/compatible-mode/v1/" : "";
    HttpClient Other(HttpClient c) => c == direct ? system : direct;
    string Name(HttpClient c) => c == direct ? "direct" : "system proxy";

    HttpRequestMessage Request(string path, string? body, string? bearer)
    {
        var r = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, at + path) { Version = HttpVersion.Version20, VersionPolicy = HttpVersionPolicy.RequestVersionOrLower };
        if (body != null) r.Content = new StringContent(body, Encoding.UTF8, "application/json");
        if (bearer != null) r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        return r;
    }
    async Task<(int Code, string Text)> Ask(HttpClient c, string path, string? body, double seconds, CancellationToken ct, string? bearer = null)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(TimeSpan.FromSeconds(seconds));
        using var q = Request(path, body, bearer ?? key); using var r = await c.SendAsync(q, cts.Token).ConfigureAwait(false);
        return ((int)r.StatusCode, await r.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false));
    }

    /// <summary>Opens connections and picks the faster of the system proxy and a direct route.</summary>
    public async Task Warm(CancellationToken ct = default)
    {
        if (key == null || at.Length == 0) return;
        async Task<(HttpClient, double)?> Try(HttpClient c)
        {
            try
            {
                double t = 0;
                for (int i = 0; i < 3; i++) { var s = Clock.Now; if ((await Ask(c, Ping, null, 4, ct).ConfigureAwait(false)).Code != 200) return null; if (i > 0) t += Clock.Now - s; }
                return (c, t / 2);
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { return null; }
        }
        (HttpClient C, double T)? best = null; var open = new List<Task<(HttpClient, double)?>> { Try(system), Try(direct) };
        while (open.Count > 0)
        {
            var t = await Task.WhenAny(open).ConfigureAwait(false); open.Remove(t);
            if (await t.ConfigureAwait(false) is { } r && r.Item2 < (best?.T ?? double.MaxValue)) { best = r; session = r.Item1; }   // the first route that works is used at once; a dead one can take seconds to give up
        }
        Log.Note(best is { } b ? $"network {Name(b.C)}, round trip {b.T * 1000:0} ms" : "network unreachable");
    }
    /// <summary>Keeps both connections open between commands, so none of them pays for a new handshake.</summary>
    public async Task KeepWarm(CancellationToken ct)
    {
        try
        {
            while (true)
            {
                await Task.Delay(8000, ct).ConfigureAwait(false); if (key == null || at.Length == 0) continue;
                async Task Keep(HttpClient c) { try { await Ask(c, Ping, null, 4, ct).ConfigureAwait(false); } catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { } }
                await Task.WhenAll(Keep(system), Keep(direct)).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>What OpenRouter says to a key, over whichever route answers first; null when neither does.</summary>
    async Task<(int Code, HttpClient By)?> Answer(string k)
    {
        using var cts = new CancellationTokenSource();
        async Task<(int, HttpClient)?> Try(HttpClient c) { try { var r = await Ask(c, "key", null, 10, cts.Token, k).ConfigureAwait(false); return (r.Code, c); } catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { return null; } }
        var open = new List<Task<(int, HttpClient)?>> { Try(system), Try(direct) };
        while (open.Count > 0) { var t = await Task.WhenAny(open).ConfigureAwait(false); open.Remove(t); if (await t.ConfigureAwait(false) is { Item1: < 500 } r) { cts.Cancel(); return r; } }
        return null;
    }
    /// <summary>Whether the service in use knows this key; null when it cannot be reached.</summary>
    public async Task<bool?> Accepts(string k)
    {
        if (!Bailian) return await Answer(k).ConfigureAwait(false) is { } a ? a.Code == 200 : null;
        if (at.Length == 0) { problem = L("先填写百炼的业务空间 ID", "Fill in the Bailian workspace ID first"); return false; }
        using var cts = new CancellationTokenSource();
        async Task<int?> Try(HttpClient c) { try { return (await Ask(c, "models", null, 10, cts.Token, k).ConfigureAwait(false)).Code; } catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { return null; } }
        var open = new List<Task<int?>> { Try(system), Try(direct) };
        while (open.Count > 0)
        {
            var t = await Task.WhenAny(open).ConfigureAwait(false); open.Remove(t);
            if (await t.ConfigureAwait(false) is int code and < 500) { cts.Cancel(); return code == 200; }
        }
        return null;
    }
    /// <summary>Turns the code from the browser sign-in into a key. The code works once, so it is sent once, over a route that is known to work.</summary>
    public async Task<string?> Redeem(string code, string verifier)
    {
        if (await Answer("none").ConfigureAwait(false) is not { } route) { Log.Note("sign-in: network unreachable"); return null; }
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var q = Request("auth/keys", new JsonObject { ["code"] = code, ["code_verifier"] = verifier, ["code_challenge_method"] = "S256" }.ToJsonString(), null); using var r = await route.By.SendAsync(q, cts.Token).ConfigureAwait(false);
            Log.Note($"sign-in answered: http {(int)r.StatusCode}"); if (r.StatusCode != HttpStatusCode.OK) return null;
            using var d = JsonDocument.Parse(await r.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false)); return d.RootElement.TryGetProperty("key", out var k) ? k.GetString() : null;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException) { Log.Note("sign-in: no answer"); return null; }
    }

    /// <summary>Asks the decision model. If it is slow or refuses, the next model is asked too, and the earliest answer wins.</summary>
    public async Task<Decision?> Decide(DecisionRequest q, CancellationToken ct = default)
    {
        if (Bailian && at.Length == 0) { problem = L("先填写百炼的业务空间 ID", "Fill in the Bailian workspace ID first"); return null; }
        var c = Clock.Now; string[] models; lock (gate) models = Bailian ? [BailianFast] : [.. FastModels.Where(m => !refused.Contains(m))]; if (models.Length == 0) models = FastModels;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); var next = 0; var open = new List<Task<Decision?>>();
        // The first model is asked over both routes at once; the next model joins if both are slow or fail.
        void Send(bool other) => open.Add(One(models[next], q, other, cts.Token));
        Send(false); Send(true); next = 1;
        async Task<Decision?> Late() { try { await Task.Delay(900, cts.Token).ConfigureAwait(false); } catch (OperationCanceledException) { } return null; }
        open.Add(Late()); Decision? d = null;
        while (open.Count > 0 && d == null)
        {
            var t = await Task.WhenAny(open).ConfigureAwait(false); open.Remove(t); d = await t.ConfigureAwait(false);
            if (ct.IsCancellationRequested) break;
            if (d == null && next < models.Length) { Send(false); next++; }
        }
        cts.Cancel(); if (d != null) Count(d.Usage);
        Log.Note($"fast brain {(Clock.Now - c) * 1000:0} ms, confidence {(d == null ? "-" : d.Confidence.ToString("0.00"))}");
        return ct.IsCancellationRequested ? null : d;
    }
    async Task<Decision?> One(string model, DecisionRequest q, bool otherRoute, CancellationToken ct)
    {
        var now = session; var c = otherRoute ? Other(now) : now;
        try
        {
            var (code, text) = await Ask(c, Bailian ? "systemone" : "decisions", q.Body(model), Bailian ? 4 : 3, ct).ConfigureAwait(false);
            if (code == 200) { if (otherRoute && !ct.IsCancellationRequested) session = c; return Decision.Read(text, q.Actions); }
            Log.Note($"{model} refused: http {code}"); if (code is 400 or 403 or 404 or 422) lock (gate) refused.Add(model);
            problem = code == 403 ? L("判断模型在当前地区不可用", "The decision model is not offered in this region") : Say(code);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            if (!ct.IsCancellationRequested) { Log.Note($"{model} {Name(c)} failed: {e.GetType().Name}"); problem = e is OperationCanceledException ? L("模型超时没回话", "The model took too long") : L("网络不通", "No network"); }
        }
        return null;
    }
    string Say(int code) => code switch { 401 => L("密钥无效", "the key is not valid"), 402 => Bailian ? L("百炼余额或免费额度不足", "the Bailian balance or free quota is used up") : L("余额不足", "the OpenRouter balance is used up"), _ => L($"模型服务出错 {code}", $"model service error {code}") };
    public sealed class ModelException(string why) : Exception(why);

    /// <summary>A reply that starts arriving at once and is kept until somebody reads it or cancels it.</summary>
    public sealed class Talk
    {
        internal readonly Channel<string> Pipe = Channel.CreateUnbounded<string>(new() { SingleReader = true, SingleWriter = true }); internal readonly CancellationTokenSource Cts = new();
        public IAsyncEnumerable<string> Pieces(CancellationToken ct) => Pipe.Reader.ReadAllAsync(ct);
        public void Cancel() => Cts.Cancel();
    }

    /// <summary>Streams text from the language model.</summary>
    public Talk Stream(string system, string user, byte[]? picture = null, int maxTokens = 700)
    {
        JsonNode content = user;
        if (picture != null) content = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = user }, new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = "data:image/jpeg;base64," + Convert.ToBase64String(picture) } });
        var body = (Bailian ? new JsonObject
        {
            ["model"] = BailianSlow, ["stream"] = true, ["max_tokens"] = maxTokens, ["temperature"] = 0.2, ["enable_thinking"] = false, ["stream_options"] = new JsonObject { ["include_usage"] = true },
            ["messages"] = new JsonArray(new JsonObject { ["role"] = "system", ["content"] = system }, new JsonObject { ["role"] = "user", ["content"] = content }),
        } : new JsonObject
        {
            ["model"] = Slow, ["stream"] = true, ["max_tokens"] = maxTokens, ["temperature"] = 0.2, ["reasoning"] = new JsonObject { ["enabled"] = false }, ["usage"] = new JsonObject { ["include"] = true },
            ["messages"] = new JsonArray(new JsonObject { ["role"] = "system", ["content"] = system }, new JsonObject { ["role"] = "user", ["content"] = content }),
        }).ToJsonString(Json.Loose);
        var t = new Talk(); if (Bailian && at.Length == 0) { t.Pipe.Writer.TryComplete(new ModelException(L("先填写百炼的业务空间 ID", "Fill in the Bailian workspace ID first"))); return t; } _ = Task.Run(() => Run(t, body)); return t;
    }
    async Task Run(Talk t, string body)
    {
        var c = Clock.Now; var first = true; var now = session; var w = t.Pipe.Writer; var ct = t.Cts.Token;
        foreach (var s in new[] { now, Other(now) })   // the other route takes over if this one says nothing
        {
            try
            {
                using var patience = CancellationTokenSource.CreateLinkedTokenSource(ct); patience.CancelAfter(7000);
                using var q = Request("chat/completions", body, key); using var r = await s.SendAsync(q, HttpCompletionOption.ResponseHeadersRead, patience.Token).ConfigureAwait(false);
                if (r.StatusCode != HttpStatusCode.OK) throw new ModelException(Say((int)r.StatusCode));
                using var lines = new StreamReader(await r.Content.ReadAsStreamAsync(patience.Token).ConfigureAwait(false), Encoding.UTF8);
                while (await lines.ReadLineAsync(patience.Token).ConfigureAwait(false) is { } line)
                {
                    patience.CancelAfter(7000);   // as long as something keeps coming
                    if (!line.StartsWith("data: {", StringComparison.Ordinal)) continue;
                    string? d = null;
                    try
                    {
                        using var j = JsonDocument.Parse(line.AsMemory(6)); Count(Usage.Of(j.RootElement));
                        if (j.RootElement.TryGetProperty("choices", out var l) && l.ValueKind == JsonValueKind.Array && l.GetArrayLength() > 0 && l[0].TryGetProperty("delta", out var x) && x.TryGetProperty("content", out var y) && y.ValueKind == JsonValueKind.String) d = y.GetString();
                    }
                    catch (JsonException) { continue; }
                    if (string.IsNullOrEmpty(d)) continue;
                    if (first) { first = false; Log.Note($"slow brain first token {(Clock.Now - c) * 1000:0} ms"); }
                    w.TryWrite(d);
                }
                w.TryComplete(); return;
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or ModelException)
            {
                if (ct.IsCancellationRequested) { w.TryComplete(new OperationCanceledException()); return; }
                if (!first || e is ModelException || s != now) { w.TryComplete(e is ModelException ? e : new ModelException(e is OperationCanceledException ? L("模型超时没回话", "the model took too long") : L("网络不通", "no network"))); return; }
            }
        }
    }
}
