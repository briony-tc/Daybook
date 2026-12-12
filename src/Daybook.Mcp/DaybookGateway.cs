using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using Daybook;

namespace Daybook.Mcp;

/// <summary>A change Daybook told us about.</summary>
public sealed record Change(long Seq, string What, DateOnly? Date);

/// <summary>
/// How this process reaches your pages.
/// <para>
/// While Daybook is open it does the work itself: the request goes to its door on localhost, runs on
/// its UI thread, and the window redraws to match. That keeps Daybook the only writer, so an agent
/// can't land on top of something you were doing - and it's how a change you make reaches the agent.
/// </para>
/// <para>
/// While Daybook is shut there's nobody to stand in front of the files, so we read and write them
/// directly with Daybook's own storage code. If Daybook is up but its door is missing, writes are
/// refused: that combination only happens when something is wrong, and guessing is how work gets lost.
/// </para>
/// </summary>
public sealed class DaybookGateway : IAsyncDisposable
{
    // UseProxy off: the system's "automatically detect settings" makes the first call to a loopback
    // port take a second or two, which is long enough to look like Daybook isn't there when it is.
    private readonly HttpClient _call = new(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(30) };
    private readonly HttpClient _stream = new(new SocketsHttpHandler { UseProxy = false }) { Timeout = Timeout.InfiniteTimeSpan };
    private AgentEndpoint? _endpoint;
    private DateTime _endpointAt = DateTime.MinValue;
    private readonly bool _sharedWithApp;

    public string DataFolder { get; }
    public string PagesFolder => Path.Combine(DataFolder, "pages");

    /// <summary>Daybook's storage, for when Daybook isn't there to use it.</summary>
    public PageStore Store { get; }

    public DaybookGateway(string? dataFolder = null)
    {
        DataFolder = dataFolder
            ?? Environment.GetEnvironmentVariable("DAYBOOK_DATA")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Daybook");
        // Only the default folder is the one Daybook itself has open; a scratch folder is ours alone.
        _sharedWithApp = dataFolder is null && Environment.GetEnvironmentVariable("DAYBOOK_DATA") is null;
        Store = new PageStore(PagesFolder, () => DateOnly.FromDateTime(DateTime.Now));
    }

    // ---- Getting to Daybook ----

    /// <summary>
    /// Daybook's door, while it is open. Re-read every few seconds: the port and token are new each start.
    /// </summary>
    public async Task<AgentEndpoint?> Endpoint()
    {
        if (_endpoint is not null && DateTime.UtcNow - _endpointAt < TimeSpan.FromSeconds(5)) return _endpoint;
        _endpointAt = DateTime.UtcNow;
        _endpoint = await AgentEndpoint.Read(Path.Combine(DataFolder, "agent.json"), _call);
        return _endpoint;
    }

    public async Task<bool> DaybookIsOpen() => await Endpoint() is not null;

    private static InvalidOperationException Unreachable() => new(
        "Daybook is running but its agent door isn't answering (see %APPDATA%\\Daybook\\agent.json). " +
        "Restart Daybook. Nothing was changed.");

    private async Task<JsonElement> Call(string method, object? args)
    {
        var endpoint = await Endpoint() ?? throw new InvalidOperationException(
            "Daybook is closed, so this works on the files directly.");
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{endpoint.BaseUrl}/agent/rpc");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", endpoint.Token);
        request.Content = new StringContent(JsonSerializer.Serialize(new { id = 1, method, args }, PageStore.Json));
        using var response = await _call.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"Daybook refused the request ({(int)response.StatusCode}).");
        var json = JsonDocument.Parse(text).RootElement;
        if (json.TryGetProperty("error", out var error))
            throw new InvalidOperationException(error.GetString() ?? "Daybook refused the request.");
        return json.TryGetProperty("result", out var result) ? result : default;
    }

    private static T Typed<T>(JsonElement result) => result.Deserialize<T>(PageStore.Json)!;

    /// <summary>
    /// Whether a change can go through the running Daybook. If it's shut, ask it to open first: a
    /// change an agent made is worth watching, and the app writing it onto the page is the point.
    /// If it won't come up, the caller writes the files the way it always has.
    /// </summary>
    private async Task<bool> OpenedForAChange()
    {
        if (await Endpoint() is not null) return true;
        if (!_sharedWithApp || DaybookIsRunning() || !File.Exists(AppExe)) return false;
        Console.Error.WriteLine("[daybook] Daybook was closed - opening it so you can watch the change.");
        try { Process.Start(new ProcessStartInfo(AppExe) { UseShellExecute = true }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or UnauthorizedAccessException) { return false; }
        for (var until = DateTime.UtcNow.AddSeconds(10); DateTime.UtcNow < until;)
        {
            await Task.Delay(300);
            _endpointAt = DateTime.MinValue; // the note beside the pages is new now, so don't believe the old one
            if (await Endpoint() is not null) return true;
        }
        return false;
    }

    /// <summary>The app, beside the server's own folder, which is where install.ps1 puts both.</summary>
    private static string AppExe => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Daybook.exe"));

    // ---- The page, read and changed ----

    public async Task<PageView> Open(DateOnly? date = null) => await Endpoint() is null
        ? Store.Open(date)
        : Typed<PageView>(await Call("open", new { date }));

    public async Task Save(DayPage page, string? ifMatch = null)
    {
        if (!await OpenedForAChange())
        {
            if (_sharedWithApp && DaybookIsRunning()) throw Unreachable();
            Store.Save(page, ifMatch);
            return;
        }
        await Call("save", new { page, ifMatch });
    }

    public async Task<PageView> Postpone(DayPage page, string itemId, DateOnly date)
    {
        var entry = Guid.NewGuid().ToString("N");
        if (!await OpenedForAChange())
        {
            if (_sharedWithApp && DaybookIsRunning()) throw Unreachable();
            return Store.Postpone(page, itemId, date, entry);
        }
        return Typed<PageView>(await Call("postpone", new { page, itemId, date, entryId = entry }));
    }

    public async Task<PageView> BringBack(string entryId)
    {
        if (!await OpenedForAChange())
        {
            if (_sharedWithApp && DaybookIsRunning()) throw Unreachable();
            return Store.BringBack(entryId);
        }
        return Typed<PageView>(await Call("bringBack", new { id = entryId }));
    }

    public async Task<PageView> SetRepeat(DayPage page, string itemId, string? kind, DayOfWeek day)
    {
        if (!await OpenedForAChange())
        {
            if (_sharedWithApp && DaybookIsRunning()) throw Unreachable();
            var repeat = kind is null ? (RepeatKind?)null : Enum.Parse<RepeatKind>(kind, ignoreCase: true);
            return Store.SetRepeat(page, itemId, repeat, day);
        }
        return Typed<PageView>(await Call("setRepeat", new { page, itemId, kind, day }));
    }

    public async Task<PageView> StopRepeat(string ruleId)
    {
        if (!await OpenedForAChange())
        {
            if (_sharedWithApp && DaybookIsRunning()) throw Unreachable();
            return Store.StopRepeat(ruleId);
        }
        return Typed<PageView>(await Call("stopRepeat", new { id = ruleId }));
    }

    public async Task<IReadOnlyList<SearchHit>> Search(string query) => await Endpoint() is null
        ? Store.Search(query)
        : Typed<List<SearchHit>>(await Call("search", new { query }));

    public async Task<IReadOnlyList<HistoryDay>> History(DateOnly month) => await Endpoint() is null
        ? Store.History(month)
        : Typed<List<HistoryDay>>(await Call("history", new { month }));

    public async Task<string> Standup() => await Endpoint() is null
        ? Store.Standup()
        : (await Call("standup", new { })).GetString() ?? "";

    /// <summary>
    /// How many changes Daybook has sent so far, so a watcher only waits for what comes next rather than
    /// being told about everything it already saw.
    /// </summary>
    public async Task<long> LatestEvent()
    {
        var endpoint = await Endpoint();
        if (endpoint is null) return 0;
        try
        {
            using var response = await _call.GetAsync($"{endpoint.BaseUrl}/agent/health");
            if (!response.IsSuccessStatusCode) return 0;
            var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
            return json.TryGetProperty("events", out var events) ? events.GetInt64() : 0;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException) { return 0; }
    }

    /// <summary>True while a Daybook is up. It holds this for its whole life, so a second copy can tell.</summary>
    public static bool DaybookIsRunning()
    {
        try
        {
            using var probe = new Mutex(false, "Daybook", out var first);
            return !first;
        }
        catch (AbandonedMutexException) { return true; }
    }

    // ---- Watching ----

    /// <summary>
    /// Daybook's change stream, picking up where it left off if the connection drops. Yields nothing
    /// while Daybook is shut - nothing moves while nobody's driving.
    /// </summary>
    public IAsyncEnumerable<Change> Watch(long since, CancellationToken cancel)
    {
        var queue = Channel.CreateUnbounded<Change>();
        _ = Pump(queue, since, cancel);
        return Read(queue, cancel);
    }

    /// <summary>Reads one connection after another, each time asking for whatever came since the last change seen.</summary>
    private async Task Pump(Channel<Change> queue, long since, CancellationToken cancel)
    {
        try
        {
            while (!cancel.IsCancellationRequested)
            {
                var endpoint = await Endpoint();
                if (endpoint is null) break;
                try
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, $"{endpoint.BaseUrl}/agent/events");
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", endpoint.Token);
                    request.Headers.TryAddWithoutValidation("Last-Event-ID",
                        since.ToString(CultureInfo.InvariantCulture));
                    using var response = await _stream.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
                    response.EnsureSuccessStatusCode();
                    using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cancel));

                    long id = 0;
                    string what = "", data = "";
                    while (await reader.ReadLineAsync(cancel) is { } line)
                    {
                        if (line.Length == 0)
                        {
                            if (what.Length > 0)
                            {
                                if (id > 0) since = id;
                                queue.Writer.TryWrite(Parsed(since, what, data));
                            }
                            (id, what, data) = (0, "", "");
                            continue;
                        }
                        if (line.StartsWith(':')) continue; // heartbeat
                        var split = line.IndexOf(':');
                        if (split < 0) continue;
                        var value = line[(split + 1)..].Trim();
                        switch (line[..split])
                        {
                            case "id": long.TryParse(value, out id); break;
                            case "event": what = value; break;
                            case "data": data = value; break;
                        }
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException) { }
                if (cancel.IsCancellationRequested) break;
                await Task.Delay(TimeSpan.FromSeconds(1), cancel); // then reconnect and catch up
            }
        }
        catch (OperationCanceledException) { }
        finally { queue.Writer.TryComplete(); }
    }

    private static async IAsyncEnumerable<Change> Read(Channel<Change> queue,
        [EnumeratorCancellation] CancellationToken cancel)
    {
        while (await queue.Reader.WaitToReadAsync(cancel))
            while (queue.Reader.TryRead(out var change)) yield return change;
    }

    private static Change Parsed(long seq, string what, string data)
    {
        DateOnly? date = null;
        try
        {
            if (JsonDocument.Parse(data).RootElement.TryGetProperty("date", out var d) &&
                DateOnly.TryParse(d.GetString(), CultureInfo.InvariantCulture, out var parsed)) date = parsed;
        }
        catch (JsonException) { }
        return new Change(seq, what, date);
    }

    public ValueTask DisposeAsync()
    {
        _call.Dispose();
        _stream.Dispose();
        return ValueTask.CompletedTask;
    }
}

/// <summary>Where Daybook's door is, read from the file it leaves behind while it's open.</summary>
public sealed record AgentEndpoint(string BaseUrl, string Token, int Pid)
{
    public static async Task<AgentEndpoint?> Read(string file, HttpClient http)
    {
        try
        {
            if (!File.Exists(file)) return null;
            var json = JsonDocument.Parse(File.ReadAllText(file)).RootElement;
            var endpoint = new AgentEndpoint(
                $"http://127.0.0.1:{json.GetProperty("port").GetInt32()}",
                json.GetProperty("token").GetString() ?? "",
                json.GetProperty("pid").GetInt32());
            // A file left behind by a crash points at nothing, so ask before believing it. The health
            // call needs the token like everything else, or the answer is always "nobody's home".
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{endpoint.BaseUrl}/agent/health");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", endpoint.Token);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            return response.IsSuccessStatusCode ? endpoint : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException
            or HttpRequestException or FormatException or OperationCanceledException or TaskCanceledException)
        {
            return null;
        }
    }
}
