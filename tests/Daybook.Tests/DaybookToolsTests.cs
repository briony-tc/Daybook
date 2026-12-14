using Daybook;
using Daybook.Mcp;
using Xunit;

/// <summary>
/// What an agent can do, run against a throwaway folder with Daybook shut - which is the one case
/// where the server touches the files itself. The other case, where Daybook does the work, is
/// <see cref="AgentApiTests"/>.
/// </summary>
public sealed class DaybookToolsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("daybook-mcp").FullName;
    private readonly DaybookGateway _gw;
    private readonly DaybookTools _tools;

    public DaybookToolsTests()
    {
        _gw = new DaybookGateway(_dir);
        _tools = new DaybookTools(_gw, Scope.Everything());
    }

    public void Dispose() => Directory.Delete(_dir, true);

    private static string InTwoDays() => DateOnly.FromDateTime(DateTime.Now).AddDays(2).ToString("yyyy-MM-dd");

    // ---- Adding ----

    [Fact]
    public async Task A_new_to_do_lands_on_todays_page_in_a_category_of_its_own()
    {
        var readBack = await _tools.AddTodos([new("Write the release notes") { Category = "Release" }]);

        var day = await _tools.Page(null);
        var category = Assert.Single(day.Categories, c => c.Name == "Release");
        var item = Assert.Single(category.Items);
        Assert.Equal("Write the release notes", item.Text);
        Assert.Equal("todo", item.Status);
        Assert.Equal(0, item.Depth);
        Assert.Contains("Write the release notes", readBack); // it says what it did, in a form you can read
    }

    [Fact]
    public async Task A_deeper_item_is_a_sub_task_of_the_one_above_it()
    {
        await _tools.AddTodos(
        [
            new("Ship the agent API") { Category = "Work" },
            new("Add the tests") { Category = "Work", Depth = 1 },
            new("And the docs") { Category = "Work", Depth = 1 },
        ]);

        var work = (await _tools.Page(null)).Categories.Single(c => c.Name == "Work");
        Assert.Equal([0, 1, 1], work.Items.Select(i => i.Depth));
        Assert.Equal(3, work.Open); // every open to-do counts, sub-tasks included
    }

    [Fact]
    public async Task A_to_do_can_be_added_already_being_worked_on_or_blocked()
    {
        await _tools.AddTodos(
        [
            new("In flight") { Category = "Work", Status = "progress" },
            new("With the client") { Category = "Work", Status = "blocked" },
        ]);

        var work = (await _tools.Page(null)).Categories.Single(c => c.Name == "Work");
        Assert.Equal(["progress", "blocked"], work.Items.Select(i => i.Status));
    }

    // ---- Changing ----

    [Fact]
    public async Task Words_from_a_to_do_are_enough_to_tick_it_off()
    {
        await _tools.AddTodos([new("Write the release notes") { Category = "Release" }]);
        await _tools.ChangeTodos([new("release notes") { Status = "done" }]);

        var day = await _tools.Page(null);
        Assert.Equal("done", Assert.Single(day.Categories.Single(c => c.Name == "Release").Items).Status);
    }

    [Fact]
    public async Task It_refuses_to_choose_between_two_that_would_do_and_changes_neither()
    {
        await _tools.AddTodos([new("Review PR 12") { Category = "Work" }, new("Review PR 15") { Category = "Work" }]);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _tools.ChangeTodos([new("Review PR") { Status = "done" }]));
        Assert.Contains("Review PR 12", error.Message);
        Assert.Contains("Review PR 15", error.Message);

        var work = (await _tools.Page(null)).Categories.Single(c => c.Name == "Work");
        Assert.All(work.Items, i => Assert.Equal("todo", i.Status));
    }

    [Fact]
    public async Task Moving_a_to_do_takes_what_hangs_under_it_with_it()
    {
        await _tools.AddTodos(
        [
            new("Chase the deploy") { Category = "Work" },
            new("Ping the ops desk") { Category = "Work", Depth = 1 },
        ]);
        await _tools.ChangeTodos([new("Chase") { Category = "Tomorrow" }]);

        var day = await _tools.Page(null);
        Assert.DoesNotContain(day.Categories, c => c.Name == "Work"); // it emptied, so it went
        var tomorrow = day.Categories.Single(c => c.Name == "Tomorrow");
        Assert.Equal(["Chase the deploy", "Ping the ops desk"], tomorrow.Items.Select(i => i.Text));
        Assert.Equal([0, 1], tomorrow.Items.Select(i => i.Depth));
    }

    [Fact]
    public async Task A_repeating_to_do_comes_back_on_its_own_and_stops_when_told_to()
    {
        await _tools.AddTodos([new("Stand-up") { Category = "Work", Repeat = "daily" }]);
        var day = await _tools.Page(null);
        Assert.NotNull(Assert.Single(day.Categories.Single(c => c.Name == "Work").Items).Repeat);
        Assert.NotEmpty(day.Repeats);

        await _tools.ChangeTodos([new("Stand-up") { Repeat = "none" }]);
        Assert.Empty((await _tools.Page(null)).Repeats);
    }

    // ---- Taking off the page ----

    [Fact]
    public async Task Postponing_takes_it_off_today_and_puts_it_in_later_then_it_comes_back()
    {
        await _tools.AddTodos([new("Book the dentist") { Category = "Health" }]);
        var when = InTwoDays();

        await _tools.TakeOff(["Book the dentist"], "postpone", when);
        var day = await _tools.Page(null);
        Assert.DoesNotContain(day.Categories, c => c.Name == "Health");
        var later = Assert.Single(day.Later, l => l.Date == when);
        Assert.Contains("Book the dentist", later.Items);

        await _tools.TakeOff([later.Id], "bring_back");
        Assert.Contains((await _tools.Page(null)).Categories, c => c.Name == "Health");
    }

    [Fact]
    public async Task Deleting_a_to_do_takes_its_sub_tasks_and_stops_its_repeat()
    {
        await _tools.AddTodos([new("Weekly review") { Category = "Work", Repeat = "weekly" }]);
        await _tools.AddTodos([new("Detail") { Category = "Work", Depth = 1 }]);

        await _tools.TakeOff(["Weekly review"], "delete");
        var day = await _tools.Page(null);
        Assert.DoesNotContain(day.Categories, c => c.Name == "Work");
        Assert.Empty(day.Repeats); // a deleted repeat doesn't come back next week
    }

    [Fact]
    public async Task Postpone_without_a_day_is_refused_rather_than_guessed()
    {
        await _tools.AddTodos([new("Sometime") { Category = "Work" }]);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _tools.TakeOff(["Sometime"], "postpone"));
        Assert.Contains("yyyy-MM-dd", error.Message);
    }

    // ---- Being told what it may touch ----

    [Fact]
    public async Task A_category_it_wasnt_given_is_refused_and_nothing_is_half_changed()
    {
        var scoped = new DaybookTools(_gw, new Scope(["Work"], false));
        await scoped.Add([new("Mine to manage") { Category = "Work" }]);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => scoped.AddTodos([new("None of yours") { Category = "Private" }]));
        Assert.Contains("Work", error.Message);

        var day = await _tools.Page(null);
        Assert.DoesNotContain(day.Categories, c => c.Name == "Private");
        Assert.Contains(day.Categories.Single(c => c.Name == "Work").Items, i => i.Text == "Mine to manage");
    }

    [Fact]
    public async Task A_read_only_connection_changes_nothing_at_all()
    {
        var watching = new DaybookTools(_gw, new Scope(null, true));
        await Assert.ThrowsAsync<InvalidOperationException>(() => watching.AddTodos([new("Not allowed") { Category = "Work" }]));
        Assert.Empty((await _tools.Page(null)).Categories);
    }

    // ---- Not losing each other's work ----

    [Fact]
    public void A_save_based_on_a_stale_read_is_refused()
    {
        var view = _gw.Store.Open();
        var read = view.Etag;

        // The window adds something, so the page is no longer what the agent read.
        var window = _gw.Store.Open().Page;
        window.Categories.Add(new Category { Name = "In the window", Items = { new TodoItem { Text = "Typed by hand" } } });
        _gw.Store.Save(window);

        var agent = _gw.Store.Open().Page;
        agent.Categories.Add(new Category { Name = "By the agent", Items = { new TodoItem { Text = "Added by an agent" } } });

        var error = Assert.Throws<InvalidOperationException>(() => _gw.Store.Save(agent, read));
        Assert.Contains("changed since you read it", error.Message);
        Assert.Contains("Typed by hand", string.Join(' ', _gw.Store.Open().Page.Categories.SelectMany(c => c.Items).Select(i => i.Text)));
    }

    [Fact]
    public void Saving_with_the_etag_still_itself_is_allowed()
    {
        var view = _gw.Store.Open();
        var page = view.Page;
        page.Categories.Add(new Category { Name = "Work", Items = { new TodoItem { Text = "One" } } });
        _gw.Store.Save(page, view.Etag);
        Assert.NotEqual(view.Etag, _gw.Store.Open().Etag); // and the etag moved with the content
    }

    // ---- Looking ----

    [Fact]
    public async Task Search_finds_it_again_on_the_page_it_lives_on()
    {
        await _tools.AddTodos([new("Renew the domain") { Category = "Home" }]);
        var hits = await _tools.Hits("domain");
        var hit = Assert.Single(hits, h => h.Text == "Renew the domain");
        Assert.Equal("Home", hit.Category);
        Assert.Equal("todo", hit.Status);
    }

    [Fact]
    public async Task The_standup_note_says_what_is_done_and_what_is_still_open()
    {
        await _tools.AddTodos(
        [
            new("Finished thing") { Category = "Work", Status = "done" },
            new("Open thing") { Category = "Work" },
            new("With someone else") { Category = "Work", Status = "blocked" },
        ]);

        var text = await _tools.StandupText();
        Assert.Contains("Done today", text);
        Assert.Contains("Finished thing", text);
        Assert.Contains("To do today", text);
        Assert.Contains("Open thing", text);
        Assert.Contains("Waiting on", text);
        Assert.Contains("With someone else", text);
    }

    [Fact]
    public async Task A_refusal_reaches_the_agent_with_its_reason_intact()
    {
        // The protocol hides exception text, so a refusal has to come back as the answer itself.
        var scoped = new DaybookTools(_gw, new Scope(["Work"], false));
        var result = await scoped.Add([new("None of yours") { Category = "Private" }]);

        Assert.True(result.IsError);
        var text = Assert.Single(result.Content);
        Assert.Contains("Private", ((ModelContextProtocol.Protocol.TextContentBlock)text).Text);
        Assert.Contains("Work", ((ModelContextProtocol.Protocol.TextContentBlock)text).Text);
    }

    // ---- Waiting instead of asking ----

    [Fact]
    public async Task Waiting_for_what_is_already_so_returns_straight_away()
    {
        await _tools.AddTodos([new("Already done") { Category = "Work", Status = "done" }]);
        var result = await _tools.HoldOn("Already done", "done", 30);

        Assert.True(result.Matched);
        Assert.Equal("It was already so.", result.Why);
        Assert.Equal("Already done", result.Item?.Text);
    }

    [Fact]
    public async Task Waiting_comes_back_when_the_page_moves()
    {
        await _tools.AddTodos([new("Ticked by hand") { Category = "Work" }]);

        // Nobody is watching a stream here, so this is the polling path: someone ticks the box a moment later.
        _ = Task.Run(async () =>
        {
            await Task.Delay(400);
            var page = _gw.Store.Open().Page;
            page.Categories[0].Items[0].Done = true;
            _gw.Store.Save(page);
        });

        var result = await _tools.HoldOn("Ticked by hand", "done", 20);
        Assert.True(result.Matched);
        Assert.Equal("done", result.Item?.Status);
    }

    [Fact]
    public async Task Waiting_gives_up_and_says_so()
    {
        await _tools.AddTodos([new("Nobody touches me") { Category = "Work" }]);
        var result = await _tools.HoldOn("Nobody touches me", "done", 1);
        Assert.False(result.Matched);
        Assert.Contains("Nothing after 1s", result.Why);
    }
}
