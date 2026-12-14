using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using System.Diagnostics;

namespace Daybook;

/// <summary>A change to your pages, as it goes out to whoever is watching.</summary>
public sealed record AgentEvent(long Seq, string What, DateOnly Date);

/// <summary>
/// Every change Daybook makes, kept long enough for a watcher that dropped to catch up rather than
/// guess. That is what SSE's <c>Last-Event-ID</c> is for.
/// </summary>
public sealed class ChangeFeed
{
    private const int History = 300;
    private readonly object _gate = new();
    private readonly Queue<AgentEvent> _history = new();
    private readonly List<Channel<AgentEvent>> _watchers = [];
    private long _seq;

    public long Latest => Interlocked.Read(ref _seq);

    public void Publish(string what, DateOnly date)
    {
        var item = new AgentEvent(Interlocked.Increment(ref _seq), what, date);
        Channel<AgentEvent>[] watching;
        lock (_gate)
        {
            _history.Enqueue(item);
            while (_history.Count > History) _history.Dequeue();
            watching = [.. _watchers];
        }
        foreach (var watcher in watching) watcher.Writer.TryWrite(item);
    }

    /// <summary>Starts watching, along with whatever happened since <paramref name="since"/>.</summary>
    public (Channel<AgentEvent> Watcher, List<AgentEvent> Missed) Watch(long since)
    {
        var channel = Channel.CreateUnbounded<AgentEvent>();
        lock (_gate)
        {
            _watchers.Add(channel);
            return (channel, _history.Where(e => e.Seq > since).ToList());
        }
    }

    public void Unwatch(Channel<AgentEvent> channel)
    {
        lock (_gate) _watchers.Remove(channel);
        channel.Writer.TryComplete();
    }
}

/// <summary>
/// The door an agent comes in through. Daybook stays the only thing that writes your pages: a request
/// arrives here, runs on the UI thread next to the window's own commands, and the answer goes back the
/// same way. Every change gets sent down <c>/events</c> too, so an agent can wait for one instead of
/// asking over and over.
/// </summary>
/// <remarks>
/// Bound to 127.0.0.1 on a port of its own, and every call has to carry the token from
/// <c>%APPDATA%\Daybook\agent.json</c>. Anything on this machine can reach the port; only you can read
/// that file, so only you can use it.
/// </remarks>
public sealed class AgentApi : IAsyncDisposable
{
    private readonly ChangeFeed _feed;
    private readonly Func<string, JsonElement, Task<object?>> _request;
    private readonly CancellationTokenSource _cts = new();
    private readonly string _discoveryFile;
    private readonly int _pid = Environment.ProcessId;
    private HttpListener? _active;

    public int Port { get; private set; }
    public string Token { get; private set; } = "";
    public string BaseUrl => $"http://127.0.0.1:{Port}";

    private AgentApi(ChangeFeed feed, string dataFolder, Func<string, JsonElement, Task<object?>> request)
    {
        _feed = feed;
        _request = request;
        _discoveryFile = Path.Combine(dataFolder, "agent.json");
    }

    /// <summary>Opens the door, or returns null if no port could be had. Daybook works either way.</summary>
    public static AgentApi? Start(ChangeFeed feed, string dataFolder, Func<string, JsonElement, Task<object?>> request)
    {
        var api = new AgentApi(feed, dataFolder, request);
        try
        {
            api.Listen();
            return api;
        }
        catch (Exception ex) when (ex is HttpListenerException or SocketException or IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"Daybook: agent API is off ({ex.Message})");
            api.DisposeAsync().AsTask().GetAwaiter().GetResult();
            return null;
        }
    }

    private void Listen()
    {
        Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        HttpListenerException? last = null;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var port = FreePort();
            var listener = new HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            try
            {
                listener.Start();
            }
            catch (HttpListenerException ex)
            {
                last = ex;
                continue; // something took that port in the moment we were asking
            }

            _active = listener;
            Port = port;
            Directory.CreateDirectory(Path.GetDirectoryName(_discoveryFile)!);
            File.WriteAllText(_discoveryFile, JsonSerializer.Serialize(
                new { port, token = Token, pid = _pid, started = DateTimeOffset.UtcNow }, PageStore.Json));
            _ = AcceptAsync(listener);
            return;
        }
        throw last ?? new HttpListenerException();
    }

    private static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    private async Task AcceptAsync(HttpListener listener)
    {
        while (!_cts.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await listener.GetContextAsync();
            }
            catch (Exception) when (_cts.IsCancellationRequested) { return; }
            catch (HttpListenerException) { return; }

            _ = HandleAsync(context); // an event stream holds its request open, so these run alongside each other
        }
    }

    private async Task HandleAsync(HttpListenerContext context)
    {
        var response = context.Response;
        try
        {
            if (!Authorised(context.Request))
            {
                await Fail(response, HttpStatusCode.Unauthorized, "Missing or wrong agent token.");
                return;
            }

            switch (context.Request.HttpMethod, context.Request.Url!.AbsolutePath)
            {
                case ("GET", "/agent/health"):
                    await Write(response, HttpStatusCode.OK,
                        new { app = "Daybook", pid = _pid, port = Port, events = _feed.Latest });
                    break;
                case ("POST", "/agent/rpc"):
                    await Rpc(context);
                    break;
                case ("GET", "/agent/events"):
                    await Events(context);
                    break;
                default:
                    await Fail(response, HttpStatusCode.NotFound, "No such endpoint.");
                    break;
            }
        }
        catch (Exception ex) when (ex is IOException or HttpListenerException or ObjectDisposedException or OperationCanceledException)
        {
            response.Abort(); // the other end hung up mid-call
        }
    }

    private bool Authorised(HttpListenerRequest request)
    {
        var header = request.Headers["Authorization"];
        var token = header is not null && header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? header[7..]
            : request.QueryString["token"];
        return Token.Length > 0 && string.Equals(token, Token, StringComparison.Ordinal);
    }

    private async Task Rpc(HttpListenerContext context)
    {
        string body;
        using (var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8))
            body = await reader.ReadToEndAsync(_cts.Token);

        object reply;
        try
        {
            var call = JsonSerializer.Deserialize<AgentCall>(body, PageStore.Json)
                ?? throw new InvalidOperationException("Empty request.");
            reply = new { call.Id, Result = await _request(call.Method, call.Args) };
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException or FormatException)
        {
            reply = new { Error = ex.Message };
        }
        await Write(context.Response, HttpStatusCode.OK, reply);
    }

    /// <summary>The change stream. A client that reconnects with its last id gets whatever it missed first.</summary>
    private async Task Events(HttpListenerContext context)
    {
        var response = context.Response;
        response.SendChunked = true;
        response.ContentType = "text/event-stream";
        response.Headers.Add("Cache-Control", "no-cache");

        var since = long.TryParse(context.Request.Headers["Last-Event-ID"], out var last) ? last : 0;
        var (watcher, missed) = _feed.Watch(since);
        try
        {
            await SendRaw(response, ": connected\n\n"); // nothing else gets these headers out
            foreach (var item in missed) await Send(response, item);
            while (!_cts.IsCancellationRequested)
            {
                // WaitToReadAsync would sit here indefinitely; the timeout is a heartbeat that also proves
                // the other end is still there, and SSE wants *something* out of us now and then anyway.
                var events = watcher.Reader.WaitToReadAsync(_cts.Token).AsTask();
                var beat = Task.Delay(TimeSpan.FromSeconds(15), _cts.Token);
                if (await Task.WhenAny(events, beat) == beat)
                {
                    await SendRaw(response, ": ping\n\n");
                    continue;
                }
                while (watcher.Reader.TryRead(out var item)) await Send(response, item);
            }
        }
        catch (Exception ex) when (ex is IOException or HttpListenerException or ObjectDisposedException or OperationCanceledException) { }
        catch (Exception ex)
        {
            // A watcher should hear that the stream broke, not sit there wondering what it missed.
            Trace.WriteLine($"Daybook: the change stream stopped ({ex.GetType().Name}: {ex.Message})");
            try { await SendRaw(response, $"event: error\ndata: {JsonSerializer.Serialize(new { why = ex.Message }, Compact)}\n\n"); }
            catch (Exception) { }
        }
        finally { _feed.Unwatch(watcher); }
    }

    /// <summary>
    /// One event is one block of lines, so its data has to stay on a single line - the app's usual
    /// indented JSON would spill over the line SSE frames on.
    /// </summary>
    private static readonly JsonSerializerOptions Compact = new(PageStore.Json) { WriteIndented = false };

    private async Task Send(HttpListenerResponse response, AgentEvent item) => await SendRaw(response,
        $"id: {item.Seq}\nevent: {item.What}\ndata: {JsonSerializer.Serialize(item, Compact)}\n\n");

    private async Task SendRaw(HttpListenerResponse response, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        await response.OutputStream.WriteAsync(bytes, _cts.Token);
        await response.OutputStream.FlushAsync(_cts.Token);
    }

    private static async Task Write(HttpListenerResponse response, HttpStatusCode code, object body)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(body, PageStore.Json);
        response.StatusCode = (int)code;
        response.ContentType = "application/json";
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes);
        response.Close();
    }

    private static async Task Fail(HttpListenerResponse response, HttpStatusCode code, string why) =>
        await Write(response, code, new { error = why });

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        try { _active?.Stop(); _active?.Close(); } catch (HttpListenerException) { }
        try
        {
            // Only clear it if it is still ours, so an upgrade that started a new one isn't undone.
            if (File.Exists(_discoveryFile) &&
                JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(_discoveryFile)).GetProperty("pid").GetInt32() == _pid)
                File.Delete(_discoveryFile);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        await Task.CompletedTask;
    }
}

internal sealed record AgentCall(int Id, string Method, JsonElement Args);
