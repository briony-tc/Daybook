using Daybook;
using Daybook.Mcp;
using Xunit;

/// <summary>
/// The other half of the door: the server sitting on Daybook's change stream. The stream itself is
/// <see cref="AgentApiTests"/>; this is the part that reads it, which is what daybook_wait sits on.
/// </summary>
public sealed class GatewayTests : IDisposable
{
    private readonly string _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"daybook-gw-{Guid.NewGuid():N}")).FullName;
    private readonly ChangeFeed _feed = new();
    private readonly AgentApi _api;
    private readonly DaybookGateway _gw;

    public GatewayTests()
    {
        _api = AgentApi.Start(_feed, _dir, (method, _) => Task.FromResult<object?>(
                method == "open" ? new { page = new { date = "2026-12-07" } } : throw new InvalidOperationException($"no handler for {method}")))
            ?? throw new InvalidOperationException("the agent API wouldn't start");
        _gw = new DaybookGateway(_dir);
    }

    public void Dispose()
    {
        _api.DisposeAsync().AsTask().GetAwaiter().GetResult();
        Directory.Delete(_dir, true);
    }

    [Fact]
    public async Task The_server_finds_the_open_window_from_the_note_beside_the_pages()
    {
        Assert.True(await _gw.DaybookIsOpen());
        Assert.Equal($"http://127.0.0.1:{_api.Port}", (await _gw.Endpoint())!.BaseUrl);
    }

    [Fact]
    public async Task A_change_comes_back_down_the_stream_as_it_happens()
    {
        var seen = new List<Change>();
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var watching = Task.Run(async () =>
        {
            await foreach (var change in _gw.Watch(0, cancel.Token))
            {
                seen.Add(change);
                if (seen.Count == 2) break;
            }
        });

        await Task.Delay(300); // sit on the stream first, then move the page
        _feed.Publish("page", new DateOnly(2026, 12, 7));
        _feed.Publish("planner", new DateOnly(2026, 12, 7));

        await watching;
        Assert.Equal(["page", "planner"], seen.Select(c => c.What));
        Assert.Equal(new DateOnly(2026, 12, 7), seen[0].Date);
        Assert.Equal([1, 2], seen.Select(c => c.Seq));
    }

    [Fact]
    public async Task A_watcher_that_starts_later_is_told_what_it_missed()
    {
        _feed.Publish("page", new DateOnly(2026, 12, 6));
        _feed.Publish("page", new DateOnly(2026, 12, 7));

        var seen = new List<Change>();
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var watching = Task.Run(async () =>
        {
            await foreach (var change in _gw.Watch(0, cancel.Token))
            {
                seen.Add(change);
                if (seen.Count == 2) break;
            }
        });
        await watching;

        Assert.Equal([new DateOnly(2026, 12, 6), new DateOnly(2026, 12, 7)], seen.Select(c => c.Date));
    }
}
