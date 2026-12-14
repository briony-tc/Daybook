using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Daybook;
using Daybook.Mcp;
using Xunit;

/// <summary>
/// The door an agent comes in through, tested with a stand-in for the window: the API only knows how to
/// hand a request to something else and pass the answer back, which is exactly what we want to prove.
/// </summary>
public sealed class AgentApiTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("daybook-agent").FullName;
    private readonly ChangeFeed _feed = new();
    private readonly HttpClient _http = new();
    private readonly Dictionary<string, Func<JsonElement, object?>> _handlers = [];
    private readonly AgentApi _api;

    public AgentApiTests()
    {
        _api = AgentApi.Start(_feed, _dir, (method, args) => Task.FromResult(
                _handlers.TryGetValue(method, out var handler)
                    ? handler(args)
                    : throw new InvalidOperationException($"no handler for {method}")))
            ?? throw new InvalidOperationException("the agent API wouldn't start");
    }

    public void Dispose()
    {
        _api.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _http.Dispose();
        Directory.Delete(_dir, true);
    }

    private HttpRequestMessage Call(string path, string? body = null)
    {
        var request = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post, $"{_api.BaseUrl}{path}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _api.Token);
        if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        return request;
    }

    [Fact]
    public async Task Nothing_gets_in_without_the_token()
    {
        using var anonymous = await _http.GetAsync($"{_api.BaseUrl}/agent/health");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        using var authorised = await _http.SendAsync(Call("/agent/health"));
        Assert.Equal(HttpStatusCode.OK, authorised.StatusCode);
        var json = JsonDocument.Parse(await authorised.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("Daybook", json.GetProperty("app").GetString());
        Assert.Equal(Environment.ProcessId, json.GetProperty("pid").GetInt32());
    }

    [Fact]
    public async Task The_note_left_beside_the_pages_tells_a_second_process_where_to_go()
    {
        // This is how the MCP server finds Daybook. The health call needs the token, so a probe that
        // forgets it reports the door as shut - which is how this got missed once already.
        var note = Path.Combine(_dir, "agent.json");
        Assert.True(File.Exists(note), "Daybook leaves agent.json while it's open");
        var found = await AgentEndpoint.Read(note, new HttpClient());
        Assert.NotNull(found);
        Assert.Equal($"http://127.0.0.1:{_api.Port}", found!.BaseUrl);
        Assert.Equal(Environment.ProcessId, found.Pid);
    }

    [Fact]
    public async Task A_note_from_a_crash_is_ignored_rather_than_believed()
    {
        var note = Path.Combine(_dir, "agent.json");
        File.WriteAllText(note, """{ "port": 1, "token": "dead", "pid": 1, "started": "now" }""");
        Assert.Null(await AgentEndpoint.Read(note, new HttpClient()));
    }

    [Fact]
    public async Task A_request_goes_to_the_window_and_its_answer_comes_back()
    {
        _handlers["open"] = args => new { page = new { date = "2026-12-07" }, readOnly = false };
        using var response = await _http.SendAsync(Call("/agent/rpc", """{"id":1,"method":"open","args":{"date":null}}"""));
        var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("2026-12-07", json.GetProperty("result").GetProperty("page").GetProperty("date").GetString());
    }

    [Fact]
    public async Task When_the_window_refuses_the_agent_hears_why_in_its_words()
    {
        _handlers["save"] = _ => throw new InvalidOperationException("Past pages can't be changed.");
        using var response = await _http.SendAsync(Call("/agent/rpc", """{"id":2,"method":"save","args":{}}"""));
        var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("Past pages can't be changed.", json.GetProperty("error").GetString());
    }

    [Fact]
    public async Task A_change_reaches_whoever_is_watching()
    {
        var events = await Events(1, async () => _feed.Publish("page", new DateOnly(2026, 12, 7)));
        Assert.Contains("event: page", events[0]);
        Assert.Contains("\"date\":\"2026-12-07\"", events[0]);
    }

    [Fact]
    public async Task A_watcher_that_was_out_gets_what_it_missed()
    {
        _feed.Publish("page", new DateOnly(2026, 12, 6));
        _feed.Publish("planner", new DateOnly(2026, 12, 6));
        _feed.Publish("page", new DateOnly(2026, 12, 7));

        // It saw the first one, so it should be given the other two and not the first again.
        var events = await Events(2, () => { }, "1");
        Assert.Equal(2, events.Count);
        Assert.DoesNotContain("\"seq\":1,", events[0] + events[1]);
        Assert.Contains("\"seq\":2,", events[0]);
        Assert.Contains("\"seq\":3,", events[1]);
    }

    /// <summary>Watches the stream, doing <paramref name="during"/> once it is open, until that many events arrive.</summary>
    private async Task<List<string>> Events(int count, Action during, string? lastEventId = null)
    {
        using var request = Call("/agent/events");
        if (lastEventId is not null) request.Headers.TryAddWithoutValidation("Last-Event-ID", lastEventId);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var reader = new StreamReader(await response.Content.ReadAsStreamAsync(timeout.Token));
        var events = new List<string>();
        var current = new StringBuilder();
        var acted = false;
        while (events.Count < count && !timeout.IsCancellationRequested)
        {
            // The stream sits quiet until something happens, so this is where the test makes it happen.
            if (!acted) { during(); acted = true; }
            var line = await reader.ReadLineAsync(timeout.Token);
            if (line is null) break;
            if (line.Length == 0)
            {
                if (current.Length > 0) events.Add(current.ToString());
                current.Clear();
                continue;
            }
            if (line.StartsWith(':')) continue; // heartbeat
            current.AppendLine(line);
        }
        return events;
    }
}
