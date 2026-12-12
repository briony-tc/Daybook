using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Daybook;

public sealed record TeamsAssignment(string Key, string ChatId, string MessageId, string Text,
    string Sender, DateTimeOffset Created, bool IsOwn, string? WebUrl = null)
{
    public string Link
    {
        get
        {
            if (Uri.TryCreate(WebUrl, UriKind.Absolute, out var link)
                && link.Scheme == Uri.UriSchemeHttps
                && link.Host == "teams.microsoft.com"
                && link.IsDefaultPort && link.UserInfo.Length == 0
                && link.AbsolutePath.StartsWith("/l/message/", StringComparison.Ordinal))
                return link.AbsoluteUri;

            // Graph can omit webUrl for chat messages, and older assignments only stored the IDs.
            var context = Uri.EscapeDataString("""{"contextType":"chat"}""");
            return $"https://teams.microsoft.com/l/message/{Uri.EscapeDataString(ChatId)}/{Uri.EscapeDataString(MessageId)}?context={context}";
        }
    }
}

public sealed record TeamsCommand(string Key, string Target, string Action, DateTimeOffset Created);

public sealed record TeamsInboxView(IReadOnlyList<TeamsAssignment> Pending, IReadOnlyList<TeamsAssignment> Muted);

public sealed partial class PageStore
{
    private sealed class TeamsState
    {
        public Dictionary<string, TeamsAssignment> Pending { get; set; } = [];
        public Dictionary<string, TeamsAssignment> Muted { get; set; } = [];
        public HashSet<string> Accepted { get; set; } = [];
        public HashSet<string> Commands { get; set; } = [];
    }

    private string TeamsPath => Path.Combine(folder, "teams.json");
    private TeamsState LoadTeams() => Read<TeamsState>(TeamsPath) ?? new();

    public int CountPendingTeamsAssignments() => IsClientView ? 0 : LoadTeams().Pending.Count;

    public TeamsInboxView OpenTeamsInbox()
    {
        RequirePrivateView();
        var state = LoadTeams();
        return new(state.Pending.Values.OrderByDescending(item => item.Created).ToList(),
            state.Muted.Values.OrderByDescending(item => item.Created).ToList());
    }

    public PageView DecideTeamsAssignment(string key, string decision)
    {
        RequirePrivateView();
        var state = LoadTeams();
        switch (decision)
        {
            case "accept" when state.Pending.Remove(key, out var accepted):
                AddTeamsTask(accepted);
                state.Accepted.Add(key);
                break;
            case "mute" when state.Pending.Remove(key, out var muted):
                state.Muted.Add(key, muted);
                break;
            case "unmute" when state.Muted.Remove(key, out var unmuted):
                state.Pending.Add(key, unmuted);
                break;
            default:
                throw new InvalidOperationException("That Teams assignment is no longer available for this action.");
        }
        WriteFile(TeamsPath, state);
        return Open();
    }

    public (bool InboxChanged, bool PageChanged) CaptureTeamsMessages(
        IEnumerable<TeamsAssignment> assignments, IEnumerable<TeamsCommand> commands)
    {
        var state = LoadTeams();
        var inboxChanged = false;
        var pageChanged = false;
        var stateChanged = false;
        foreach (var assignment in assignments.OrderBy(item => item.Created))
        {
            if (state.Accepted.Contains(assignment.Key) || state.Muted.ContainsKey(assignment.Key)) continue;
            if (assignment.IsOwn && !IsClientView)
            {
                pageChanged |= AddTeamsTask(assignment);
                inboxChanged |= state.Pending.Remove(assignment.Key);
                state.Accepted.Add(assignment.Key);
                stateChanged = true;
            }
            else if (state.Pending.TryAdd(assignment.Key, assignment))
            {
                inboxChanged = true;
            }
        }

        if (!IsClientView)
        {
            foreach (var command in commands.OrderBy(item => item.Created))
            {
                if (state.Commands.Contains(command.Key) || !state.Accepted.Contains(command.Target)) continue;
                pageChanged |= ApplyTeamsCommand(command);
                state.Commands.Add(command.Key);
                stateChanged = true;
            }
        }

        if (inboxChanged || stateChanged) WriteFile(TeamsPath, state);
        return (inboxChanged, pageChanged);
    }

    private void RequirePrivateView()
    {
        if (IsClientView) throw new InvalidOperationException("Teams is available outside client view.");
    }

    private bool AddTeamsTask(TeamsAssignment assignment)
    {
        var page = OpenToday();
        if (page.Categories.SelectMany(category => category.Items).Any(item => item.TeamsKey == assignment.Key)
            || LoadPlanner().Later.SelectMany(entry => entry.Items).Any(item => item.TeamsKey == assignment.Key))
            return false;

        var category = page.Categories.FirstOrDefault(category => !category.InClientView && SameName(category.Name, "Teams"));
        if (category is null)
        {
            category = new Category { Name = "Teams", Colour = "lilac" };
            page.Categories.Add(category);
        }
        category.Items.Add(new TodoItem
        {
            Id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(assignment.Key)))[..32].ToLowerInvariant(),
            Text = assignment.Text,
            TeamsKey = assignment.Key,
            AddedOn = today(),
        });
        category.Done = false;
        Write(page);
        return true;
    }

    private bool ApplyTeamsCommand(TeamsCommand command)
    {
        var page = OpenToday();
        var planner = LoadPlanner();
        foreach (var category in page.Categories)
        {
            if (!ApplyTeamsCommand(category.Items, command)) continue;
            Save(page);
            return true;
        }
        foreach (var entry in planner.Later.ToList())
        {
            if (!ApplyTeamsCommand(entry.Items, command)) continue;
            if (entry.Items.Count == 0) planner.Later.Remove(entry);
            WritePlanner(planner);
            return true;
        }
        return false;
    }

    private static bool ApplyTeamsCommand(List<TodoItem> items, TeamsCommand command)
    {
        var index = items.FindIndex(item => item.TeamsKey == command.Target);
        if (index < 0) return false;

        var task = items[index];
        var end = index + 1;
        while (end < items.Count && items[end].Depth > task.Depth) end++;
        if (command.Action == "delete")
        {
            items.RemoveRange(index, end - index);
            return true;
        }

        task.Done = command.Action == "done";
        task.Waiting = command.Action == "blocked";
        task.InProgress = command.Action is "wip" or "progress";
        if (task.Done)
        {
            for (var i = index + 1; i < end; i++)
            {
                items[i].Done = true;
                items[i].Waiting = false;
                items[i].InProgress = false;
            }
        }
        else
        {
            var depth = task.Depth;
            for (var i = index - 1; i >= 0 && depth > 0; i--)
            {
                if (items[i].Depth >= depth) continue;
                items[i].Done = false;
                depth = items[i].Depth;
            }
        }
        return true;
    }
}
