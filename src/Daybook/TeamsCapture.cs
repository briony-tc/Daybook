using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Extensions.Msal;

namespace Daybook;

internal sealed class TeamsCapture
{
    // Same Microsoft Entra app registration as TaskBoard.
    private const string AppId = "9c47ade3-322a-4f6b-a628-534fa0b81299";
    private const string TenantId = "5730f15b-0e39-4651-bdb1-145f3a059d1f";
    private static readonly string[] Scopes = ["Chat.Read", "User.Read"];
    private static readonly Uri Graph = new("https://graph.microsoft.com/v1.0/");
    private static readonly Regex TaskTag = new(@"(?<!\S)#task\b", RegexOptions.IgnoreCase);
    private static readonly Regex ReplyTag = new(@"^#(done|wip|progress|blocked|todo|delete)\s*[.!]?$", RegexOptions.IgnoreCase);
    private static readonly Regex Mention = new(@"<at\b[^>]*>.*?</at>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
    private static readonly Regex Html = new(@"<[^>]+>");
    private static readonly Regex Spaces = new(@"\s+");

    private readonly IPublicClientApplication _auth = PublicClientApplicationBuilder.Create(AppId)
        .WithTenantId(TenantId).WithDefaultRedirectUri().Build();
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly SemaphoreSlim _gate = new(1);
    private readonly string _dataDir;
    private bool _initialized;
    private string? _graphUser;
    private string? _authUser;

    public string? Account { get; private set; }
    public string? Status { get; private set; }

    public TeamsCapture(string dataDir) => _dataDir = dataDir;

    private async Task<IAccount?> GetAccountAsync()
    {
        if (!_initialized)
        {
            Directory.CreateDirectory(_dataDir);
            var properties = new StorageCreationPropertiesBuilder("teams-token-cache.bin", _dataDir).Build();
            var cache = await MsalCacheHelper.CreateAsync(properties);
            cache.RegisterCache(_auth.UserTokenCache);
            _initialized = true;
        }
        return (await _auth.GetAccountsAsync()).FirstOrDefault();
    }

    public async Task SetConnectionAsync(bool connect)
    {
        await _gate.WaitAsync();
        try
        {
            var account = await GetAccountAsync();
            if (connect)
            {
                var result = await _auth.AcquireTokenInteractive(Scopes).WithAccount(account).ExecuteAsync();
                Account = result.Account.Username;
            }
            else
            {
                foreach (var entry in await _auth.GetAccountsAsync()) await _auth.RemoveAsync(entry);
                Account = null;
            }
            Status = null;
        }
        finally { _gate.Release(); }
    }

    public async Task<(List<TeamsAssignment> Assignments, List<TeamsCommand> Commands)?> PollAsync()
    {
        if (!await _gate.WaitAsync(0)) return default;
        try
        {
            var account = await GetAccountAsync();
            Account = account?.Username;
            if (account is null)
            {
                Status = null;
                return default;
            }

            var token = (await _auth.AcquireTokenSilent(Scopes, account).ExecuteAsync()).AccessToken;
            if (_authUser != account.HomeAccountId.Identifier || _graphUser is null)
            {
                _graphUser = (await GetAsync(new Uri(Graph, "me?$select=id"), token))?["id"]?.GetValue<string>()
                    ?? throw new InvalidOperationException("Microsoft Graph didn't return your Teams user ID.");
                _authUser = account.HomeAccountId.Identifier;
            }

            var chats = await GetAsync(new Uri(Graph, "me/chats?$top=20&$orderby=lastMessagePreview/createdDateTime%20desc"), token);
            var assignments = new List<TeamsAssignment>();
            var commands = new List<TeamsCommand>();
            var skippedChat = false;
            foreach (var chat in Objects(chats, "value"))
            {
                if (chat["id"]?.GetValue<string>() is not { Length: > 0 } chatId) continue;
                try
                {
                    var messages = await GetAsync(new Uri(Graph, $"me/chats/{Uri.EscapeDataString(chatId)}/messages?$top=25"), token);
                    foreach (var message in Objects(messages, "value"))
                        ReadMessage(_graphUser, chatId, message, assignments, commands);
                }
                catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
                {
                    skippedChat = true;
                }
            }

            Status = skippedChat ? "Teams sync skipped a chat that Microsoft Graph couldn't read." : null;
            return (assignments, commands);
        }
        catch (MsalUiRequiredException)
        {
            Status = "Sign in again to resume Teams sync.";
            return default;
        }
        catch (Exception ex)
        {
            Status = $"Teams sync failed. {ex.Message}";
            return default;
        }
        finally { _gate.Release(); }
    }

    private async Task<JsonObject?> GetAsync(Uri url, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await _http.SendAsync(request);
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
            throw new InvalidOperationException("Microsoft Graph is throttling requests. Sync will retry.");
        response.EnsureSuccessStatusCode();
        return JsonNode.Parse(await response.Content.ReadAsStringAsync())?.AsObject();
    }

    internal static void ReadMessage(string me, string chatId, JsonObject message,
        List<TeamsAssignment> assignments, List<TeamsCommand> commands)
    {
        if (message["deletedDateTime"] is not null
            || message["id"]?.GetValue<string>() is not { Length: > 0 } id
            || message["from"]?["user"] is not JsonObject sender
            || sender["id"]?.GetValue<string>() is not { Length: > 0 } senderId) return;

        var body = message["body"]?["content"]?.GetValue<string>() ?? "";
        if (message["body"]?["contentType"]?.GetValue<string>() == "html")
            body = WebUtility.HtmlDecode(Html.Replace(Mention.Replace(body, " "), " "));
        var text = Spaces.Replace(body, " ").Trim();
        var own = string.Equals(senderId, me, StringComparison.OrdinalIgnoreCase);
        DateTimeOffset.TryParse(message["createdDateTime"]?.GetValue<string>(), out var created);
        var key = Key(me, chatId, id);

        if (own && ReplyTag.Match(text) is { Success: true } reply)
        {
            // Teams chat replies carry messageReference attachments instead of a replyToId.
            var targets = Objects(message, "attachments")
                .Where(attachment => attachment["contentType"]?.GetValue<string>() == "messageReference")
                .Select(attachment => attachment["id"]?.GetValue<string>())
                .Where(target => !string.IsNullOrEmpty(target))
                .Distinct()
                .ToList();
            if (targets.Count == 1)
                commands.Add(new(key, Key(me, chatId, targets[0]!), reply.Groups[1].Value.ToLowerInvariant(), created));
            return;
        }

        if (!TaskTag.IsMatch(text)) return;
        var recipients = Objects(message, "mentions")
            .Select(mention => mention["mentioned"]?["user"]?["id"]?.GetValue<string>())
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Sending an assignment to someone else must not also create a private to-do for the sender.
        if (own ? recipients.Any(recipient => !recipients.Comparer.Equals(recipient, me)) : !recipients.Contains(me))
            return;

        text = Spaces.Replace(TaskTag.Replace(text, " "), " ").Trim(' ', ':');
        if (text.Length > 0)
            assignments.Add(new(key, chatId, id, text, sender["displayName"]?.GetValue<string>() ?? "Teams user",
                created, own, message["webUrl"]?.GetValue<string>()));
    }

    private static string Key(string account, string chat, string message) =>
        System.Text.Json.JsonSerializer.Serialize(new[] { account, chat, message });

    private static IEnumerable<JsonObject> Objects(JsonObject? parent, string name) =>
        parent?[name] is JsonArray array ? array.OfType<JsonObject>() : [];
}
