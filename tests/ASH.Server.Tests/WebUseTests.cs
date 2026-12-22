using System.Net;
using System.Text.Json;
using ASH.Server;
using Microsoft.Extensions.DependencyInjection;

namespace ASH.Server.Tests;

/// <summary>What a person does on the web pages, one test per problem met while going through them in a browser.</summary>
public class WebUseTests
{
    static HttpRequestMessage Browser(string url) { var r = new HttpRequestMessage(HttpMethod.Get, url); r.Headers.Accept.ParseAdd("text/html,application/xhtml+xml,*/*;q=0.8"); return r; }

    static async Task<string> SendLocal(JobEnv env)
    {
        var res = await env.Send(JobLocalAndRetentionTests.LocalResultPackage(env.Dir));
        return JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetString()!;
    }

    [Theory]
    [InlineData("/jobs/nope", "작업이 없습니다.")]
    [InlineData("/analyses/nope", "분석이 없습니다.")]
    [InlineData("/films/nope", "영상이 없습니다.")]
    [InlineData("/no-such-page", "없는 주소입니다.")]
    public async Task An_Old_Link_Opens_A_Page_With_The_Menu(string url, string text)
    {
        using var env = new JobEnv(worker: false);
        var res = await env.Http.SendAsync(Browser(url));
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        Assert.Equal("text/html", res.Content.Headers.ContentType!.MediaType);
        var html = await res.Content.ReadAsStringAsync();
        Assert.Contains(text, html); Assert.Contains("href=\"/analyses\"", html); Assert.Contains("홈으로", html);
    }

    [Fact]
    public async Task Programs_Still_Get_Plain_Text()
    {
        using var env = new JobEnv(worker: false);
        var res = await env.Http.GetAsync("/jobs/nope");
        Assert.Equal("text/plain", res.Content.Headers.ContentType!.MediaType);
        Assert.Equal("작업이 없습니다.", await res.Content.ReadAsStringAsync());
        Assert.DoesNotContain("<html", await (await env.Http.SendAsync(Browser("/api/no-such"))).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Moving_To_The_Plan_It_Is_In_Keeps_The_Version()
    {
        using var env = new JobEnv(worker: false);
        var st = env.Factory.Services.GetRequiredService<AnalysisStore>();
        var a = st.CreateAnalysis("분석", ""); var p = st.CreatePlan(a.Id, "기본안", "");
        var first = await SendLocal(env); var second = await SendLocal(env);
        st.Move(env.Store, first, a.Id, p.Id); st.Move(env.Store, second, a.Id, p.Id);
        st.Move(env.Store, first, a.Id, p.Id);
        Assert.Equal(1, env.Store.Get(first)!.Version);
        Assert.Equal(2, env.Store.Get(second)!.Version);
    }

    [Fact]
    public async Task The_List_Shows_The_Count_Of_The_Version_The_Page_Opens()
    {
        using var env = new JobEnv(worker: false);
        var st = env.Factory.Services.GetRequiredService<AnalysisStore>();
        var a = st.CreateAnalysis("분석", ""); var pa = st.CreatePlan(a.Id, "기본안", ""); var pb = st.CreatePlan(a.Id, "B안", "");
        var older = await SendLocal(env); var newer = await SendLocal(env);
        st.Move(env.Store, older, a.Id, pa.Id); st.Move(env.Store, newer, a.Id, pb.Id);
        env.Store.Update(older, j => { j.Decided = new Dictionary<string, int> { ["G1"] = 7 }; j.FinishedUtc = DateTime.UtcNow.AddHours(-1); });
        env.Store.Update(newer, j => { j.Decided = new Dictionary<string, int> { ["G1"] = 5 }; j.FinishedUtc = DateTime.UtcNow; });
        Assert.Contains("<em>5대</em>", await env.Http.GetStringAsync("/analyses/" + a.Id));
        st.SetSelected(env.Store, older, true);
        Assert.Contains("<em>7대</em>", await env.Http.GetStringAsync("/analyses/" + a.Id));
    }
}
