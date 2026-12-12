using System.IO;
using System.Text.Json;

namespace Daybook.Mcp;

/// <summary>
/// What this agent is allowed to touch. Say so in <c>mcp.json</c> beside your pages:
/// <code>{ "categories": ["Work", "Acme"], "readOnly": false }</code>
/// With no file and no <c>DAYBOOK_CATEGORIES</c>, everything is fair game.
/// </summary>
public sealed class Scope(string[]? categories, bool readOnly)
{
    /// <summary>No limits: every category may be changed.</summary>
    public static Scope Everything() => new(null, false);

    private readonly string[]? _categories = categories;

    public bool ReadOnly { get; } = readOnly;
    public bool Unrestricted => _categories is null;
    public IReadOnlyList<string> Categories => _categories ?? [];

    public static Scope Read(string dataFolder)
    {
        string? listed = null;
        var readOnly = Environment.GetEnvironmentVariable("DAYBOOK_READ_ONLY") is "1" or "true" or "yes";
        var fromEnv = Environment.GetEnvironmentVariable("DAYBOOK_CATEGORIES");
        if (fromEnv is not null) listed = fromEnv;
        else
        {
            try
            {
                var file = Path.Combine(dataFolder, "mcp.json");
                if (File.Exists(file))
                {
                    var json = JsonDocument.Parse(File.ReadAllText(file)).RootElement;
                    if (json.TryGetProperty("categories", out var categories) && categories.ValueKind == JsonValueKind.Array)
                        listed = string.Join(',', categories.EnumerateArray().Select(e => e.GetString() ?? ""));
                    readOnly |= json.TryGetProperty("readOnly", out var flag) && flag.GetBoolean();
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        }

        var parsed = listed?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return new Scope(parsed is { Length: > 0 } ? parsed : null, readOnly);
    }

    public bool Allows(string? category) =>
        _categories is null || _categories.Any(c => Same(c, category ?? ""));

    /// <summary>Refuses the change, and says what it may do instead, so the agent can correct itself.</summary>
    public void Guard(string? category, string what)
    {
        if (ReadOnly)
            throw new InvalidOperationException($"This connection to Daybook is read-only, so it can't {what}.");
        if (Allows(category)) return;
        throw new InvalidOperationException(
            $"You may only {what} these categories: {string.Join(", ", _categories!)}. " +
            $"'{category}' isn't one of them, so nothing was changed.");
    }

    public string Describe => _categories is null
        ? ReadOnly ? "Read-only: you may look, not change."
                   : "No category limits set: any category may be changed."
        : $"You may only change these categories: {string.Join(", ", _categories)}" +
          (ReadOnly ? ". Read-only, so change nothing." : ".");

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
