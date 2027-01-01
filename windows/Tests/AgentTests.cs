using System.Net.Http;
using Xunit;
using static VoiceDive.Act;

namespace VoiceDive.Tests;

/// <summary>Whole sentences, from the words to what is done and said, on a made-up PC with made-up models.</summary>
public sealed class AgentTests : IDisposable
{
    readonly Mock mock = new(); readonly List<string> said = [], did = []; readonly List<Act> acts = []; Agent agent = null!; Stage stage = null!;
    public AgentTests() => Log.Aloud = false;
    public void Dispose() => mock.Dispose();

    void Run(Tongue t, Func<Task> f, string memory = "", bool key = true) => Lang.With(t, () => Loop.Run(async () =>
    {
        stage = new(); stage.Pretend(Stage.Chat()); agent = new(stage, new Brain(key ? "sk-made-up" : null, mock.At), new Settings(), null, null, () => throw new InvalidOperationException()); agent.Memory.Pretend(memory);
        agent.Mouth.OnSay = said.Add; stage.Did = a => { acts.Add(a); did.Add(a.Summary); stage.Follow(a); }; await f(); return 0;
    }));
    async Task Say(string s, double limit = 8) { said.Clear(); did.Clear(); acts.Clear(); agent.Spoken(s); var c = Clock.Now; while (agent.Busy && Clock.Now - c < limit) await Task.Delay(5); Assert.False(agent.Busy, "still at work after " + s); }

    [Fact] public void FixedPhrasesNeedNoModel() => Run(Tongue.Zh, async () =>
    {
        await Say("往下滑"); Assert.Equal(new Scroll(6), Assert.Single(acts)); Assert.Equal([Notebook.UsualAck], said);
        await Say("打开记事本"); Assert.Equal(new OpenApp("记事本"), Assert.Single(acts)); Assert.Equal([Notebook.UsualAck, "记事本打开了"], said); Assert.Empty(mock.Asked);
    }, key: false);

    [Fact] public void MessagesGoToOtherAgents() => Run(Tongue.En, async () =>
    {
        await Say("Ask Claude to write a haiku about the sea."); Assert.Equal([new OpenApp("Claude"), new Act.Type("write a haiku about the sea."), new Key(new("return"))], acts); Assert.Equal("Told Claude", said[^1]); Assert.Empty(mock.Asked);
    });
    [Fact] public void RedPackets() => Run(Tongue.Zh, async () => { await Say("抢红包"); Assert.Equal(["点文字 微信红包", "点文字 开"], did); Assert.Equal("抢到了，8.88 元", said[^1]); });

    [Fact] public void TheFastBrainPicksWhatIsOnTheScreen() => Run(Tongue.Zh, async () => { await Say("点一下李娜"); Assert.Equal("李娜", Assert.IsType<Click>(Assert.Single(acts)).Item.Name); Assert.Equal([Notebook.UsualAck, "办好了"], said); });
    [Fact] public void TheSlowBrainWritesAndReportsOnce() => Run(Tongue.Zh, async () => { await Say("在这里写上明天要买牛奶"); Assert.Equal(new Act.Type("明天要买牛奶"), Assert.Single(acts)); Assert.Equal([Notebook.UsualAck, "写好了"], said); });
    [Fact] public void QuestionsGetOnlyTheirAnswer() => Run(Tongue.En, async () => { await Say("Who are you?"); Assert.Empty(acts); Assert.Equal(["I am only a stand-in"], said); });

    [Fact] public void WorksInRoundsUntilItIsDone() => Run(Tongue.Zh, async () =>
    {
        var round = 0; mock.Script = (_, _) => ++round switch { 1 => "OPEN 记事本\n", 2 => "TYPE 你好\nSAY 写好招呼了\nDONE\n", _ => "DONE\n" };
        await Say("帮我弄一个招呼的便笺"); Assert.Equal([new OpenApp("记事本"), new Act.Type("你好")], acts); Assert.Equal([Notebook.UsualAck, "写好招呼了"], said); Assert.Equal(2, round);
    });
    [Fact] public void AnAppThatIsNotThereIsNotTheEnd() => Run(Tongue.En, async () =>
    {
        mock.Script = (_, all) => all.Contains("no app called") ? "MAIL | Hello | Happy new year\nSAY The mail is ready\nDONE\n" : "OPEN Thunderbolt\n";
        await Say("Get a note ready for the client"); Assert.Equal("The mail is ready", said[^1]); Assert.IsType<OpenUrl>(Assert.Single(acts));
    });
    [Fact] public void TheClosingWordNeverEndsUpInTheText() => Run(Tongue.Zh, async () => { mock.Script = (_, _) => "TYPE 海\\n\\n潮声低语\\n\\nDONE"; await Say("来一首关于海的诗"); Assert.Equal(new Act.Type("海\n\n潮声低语"), Assert.Single(acts)); Assert.Equal("写好了", said[^1]); });
    [Fact] public void EnterIsPressedOnlyWhenTheUserWantsToSend() => Run(Tongue.Zh, async () =>
    {
        mock.Script = (_, _) => "TYPE 明天见\nKEY return\nDONE\n"; await Say("帮我拟一段明天见的话"); Assert.Equal(new Act.Type("明天见"), Assert.Single(acts)); Assert.Contains("你没说要做", said[^1]);
        await Say("给张伟回一句，明天见"); Assert.Contains(new Key(new("return")), acts);
    });
    [Fact] public void ASentenceThatGoesOnIsJoined() => Run(Tongue.Zh, async () =>
    {
        mock.Script = (_, _) => { Thread.Sleep(300); return "SAY 好\n"; }; agent.Spoken("那个客户的事"); await Task.Delay(30); Assert.Equal("那个客户的事，怎么说比较好", agent.GoesOn("怎么说比较好")); while (agent.Busy) await Task.Delay(5);
    });
    [Fact] public void TheMemoryChangesOnlyWhenAsked() => Run(Tongue.Zh, async () =>
    {
        mock.Script = (_, _) => "REMEMBER 用户喜欢简短的回答\nDONE\n"; await Say("记住，我喜欢简短的回答"); Assert.Equal(["用户喜欢简短的回答"], agent.Memory.Book.Facts);
        await Say("今天的天真蓝"); Assert.Single(agent.Memory.Book.Facts); Assert.Equal(1, agent.Memory.Edits);
    });
    [Fact] public void TheUserComesFirst() => Run(Tongue.Zh, async () =>
    {
        mock.Script = (_, _) => throw new InvalidOperationException(); agent.Spoken("写一份很长的报告"); await Task.Delay(40); Assert.True(agent.Busy); agent.Halt(); Assert.False(agent.Busy); Assert.Empty(acts);
    });

    [Fact] public void WhatIsAskedForByNameIsPressed()
    {
        static bool V(string name, string goal) => Gate.Direct(new Click(new("菜单项", name, new(0, 0, 10, 10))), goal, "notepad").Way == Gate.Way.Allow;
        Assert.True(V("Format", "Click Format.")); Assert.True(V("Merge", "press the merge button")); Assert.False(V("Format", "What does this menu do?")); Assert.False(V("Buy now", "click the picture"));
    }
    [Fact] public void TheSignInAnswersOnlyItsOwnQuestion()
    {
        Assert.Equal("abc", Link.Code("GET /callback?state=s1&code=abc HTTP/1.1\r\nHost: localhost", "s1")); Assert.Equal("a b/c", Link.Code("GET /callback?code=a%20b%2Fc&state=s1 HTTP/1.1", "s1"));
        foreach (var r in new[] { "GET /callback?state=s2&code=abc HTTP/1.1", "POST /callback?state=s1&code=abc HTTP/1.1", "GET /?state=s1&code=abc HTTP/1.1", "GET /callback?state=s1&code= HTTP/1.1", "GET /favicon.ico HTTP/1.1", "" }) Assert.Null(Link.Code(r, "s1"));
        Assert.Equal("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM", Link.Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"));   // the example of the standard
    }
    [Fact] public void TheSignInBringsAKey() => Loop.Run(async () =>
    {
        var s = new Stage(); var page = ""; var brain = new Brain(null, mock.At); var link = new Link(brain, s, u => page = u); var t = link.Start(); Assert.Equal(Link.Steps.Waiting, link.Step);
        var q = new Uri(page).Query.TrimStart('?').Split('&').Select(x => x.Split('=')).ToDictionary(x => x[0], x => Uri.UnescapeDataString(x[1])); using var web = new HttpClient();
        Assert.Equal(404, (int)(await web.GetAsync(q["callback_url"].Replace("/callback", "/favicon.ico"))).StatusCode); Assert.Equal(200, (int)(await web.GetAsync($"{q["callback_url"]}?state={q["state"]}&code=once")).StatusCode);
        await t; Assert.Equal(Link.Steps.Done, link.Step); Assert.Equal("sk-made-up", brain.Key); Assert.Contains(mock.Asked, x => x.Path == "auth/keys" && x.Body.Contains("once")); return 0;
    });
    [Fact] public void BailianAsksItsOwnDecisionAddress() => Run(Tongue.Zh, async () =>
    {
        agent = new(stage, new Brain(ModelHome.Bailian, "sk-made-up", "llm-test", mock.At), new Settings(), null, null, () => throw new InvalidOperationException());
        agent.Mouth.OnSay = said.Add; stage.Did = a => { acts.Add(a); did.Add(a.Summary); stage.Follow(a); };
        await Say("点一下李娜"); Assert.Equal("李娜", Assert.IsType<Click>(Assert.Single(acts)).Item.Name); Assert.Contains(mock.Asked, x => x.Path == "systemone" && x.Body.Contains("decision-model"));
    });
}
