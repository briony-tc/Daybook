using Daybook;
using Xunit;

public sealed class PageStoreTests : IDisposable
{
    private static readonly DateOnly Mon = new(2026, 12, 7);
    private readonly string _dir = Directory.CreateTempSubdirectory("daybook-test").FullName;
    private DateOnly _today = Mon;
    private PageStore Store => new(_dir, () => _today);

    public void Dispose() => Directory.Delete(_dir, true);

    private static TodoItem Todo(string text, bool done = false, int depth = 0) =>
        new() { Text = text, Done = done, Depth = depth, AddedOn = Mon };

    private void SaveMonday(params Category[] categories)
    {
        var page = Store.Open().Page;
        page.Categories.AddRange(categories);
        Store.Save(page);
    }

    [Fact]
    public void Teams_assignment_stays_muted_across_polls_and_enters_the_page_once_when_accepted()
    {
        var assignment = new TeamsAssignment("key", "chat", "message", "Write release notes", "Alex",
            DateTimeOffset.UtcNow, IsOwn: false);
        Store.CaptureTeamsMessages([assignment], []);
        Assert.Single(Store.OpenTeamsInbox().Pending);
        Assert.Equal(1, Store.CountPendingTeamsAssignments());
        Assert.Empty(Store.Open().Page.Categories);

        Store.SetClientView(true);
        Assert.Equal(0, Store.CountPendingTeamsAssignments());
        Store.SetClientView(false);
        Assert.Equal(1, Store.CountPendingTeamsAssignments());

        Store.DecideTeamsAssignment(assignment.Key, "mute");
        Store.CaptureTeamsMessages([assignment], []);
        Assert.Empty(Store.OpenTeamsInbox().Pending);
        Assert.Single(Store.OpenTeamsInbox().Muted);
        Assert.Equal(0, Store.CountPendingTeamsAssignments());

        Store.DecideTeamsAssignment(assignment.Key, "unmute");
        Assert.Equal(1, Store.CountPendingTeamsAssignments());
        Store.DecideTeamsAssignment(assignment.Key, "accept");
        Store.CaptureTeamsMessages([assignment], []);
        Assert.Empty(Store.OpenTeamsInbox().Pending);
        Assert.Equal(0, Store.CountPendingTeamsAssignments());
        var category = Assert.Single(Store.Open().Page.Categories);
        Assert.False(category.InClientView);
        var item = Assert.Single(category.Items);
        Assert.Equal(assignment.Text, item.Text);
        Assert.Equal(assignment.Key, item.TeamsKey);
    }

    [Fact]
    public void Teams_reply_after_rollover_updates_the_carried_task_once()
    {
        var assignment = new TeamsAssignment("key", "chat", "message", "Review the draft", "Me",
            DateTimeOffset.UtcNow, IsOwn: true);
        Store.CaptureTeamsMessages([assignment], []);
        _today = Mon.AddDays(1);
        var reply = new TeamsCommand("reply", assignment.Key, "wip", DateTimeOffset.UtcNow);
        Store.CaptureTeamsMessages([assignment], [reply]);

        var page = Store.Open().Page;
        var item = Assert.Single(Assert.Single(page.Categories).Items);
        Assert.True(item.InProgress);
        item.InProgress = false;
        Store.Save(page);
        Store.CaptureTeamsMessages([assignment], [reply]);
        Assert.False(Assert.Single(Assert.Single(Store.Open().Page.Categories).Items).InProgress);
    }

    [Fact]
    public void First_ever_page_is_empty()
    {
        var view = Store.Open();
        Assert.Equal(Mon, view.Page.Date);
        Assert.Empty(view.Page.Categories);
        Assert.False(view.ReadOnly);
    }

    [Fact]
    public void New_day_brings_over_only_unfinished_categories_and_todos()
    {
        SaveMonday(
            new Category { Name = "Website", Colour = "pink", Items = [Todo("feedback", done: true), Todo("sign off"), Todo("Prices", true, 1), Todo("Photos", depth: 1)] },
            new Category { Name = "Misc", Items = [Todo("tests", done: true)] },
            new Category { Name = "Empty" });

        _today = Mon.AddDays(1);
        var page = Store.Open().Page;

        Assert.Equal(["Website", "Empty"], page.Categories.Select(c => c.Name));
        Assert.Equal("pink", page.Categories[0].Colour);
        Assert.Equal([("sign off", 0), ("Photos", 1)], page.Categories[0].Items.Select(i => (i.Text, i.Depth)));
        Assert.All(page.Categories[0].Items, i => Assert.Equal(Mon, i.AddedOn));
        Assert.Equal(2, page.CarriedCount);
    }

    [Fact]
    public void Yesterday_keeps_its_record_and_is_read_only()
    {
        SaveMonday(new Category { Name = "Misc", Items = [Todo("a", done: true), Todo("b")] });
        _today = Mon.AddDays(1);
        Store.Open();

        var monday = Store.Open(Mon);
        Assert.True(monday.ReadOnly);
        Assert.Equal(2, monday.Page.Categories[0].Items.Count);
        Assert.Throws<InvalidOperationException>(() => Store.Save(monday.Page));
    }

    [Fact]
    public void Weekend_gap_carries_from_the_last_page()
    {
        SaveMonday(new Category { Name = "Misc", Items = [Todo("a")] });
        _today = Mon.AddDays(5);
        Assert.Equal(Mon, Store.Open().Page.CarriedFrom);
    }

    [Fact]
    public void Reopening_the_same_day_does_not_carry_twice()
    {
        SaveMonday(new Category { Name = "Misc", Items = [Todo("a")] });
        _today = Mon.AddDays(1);
        Store.Open();
        Assert.Single(Store.Open().Page.Categories);
    }

    [Fact]
    public void Edit_landing_just_after_midnight_is_kept_and_carried()
    {
        var page = Store.Open().Page;
        _today = Mon.AddDays(1);
        page.Categories.Add(new Category { Name = "Late", Items = [Todo("a")] });
        Store.Save(page);
        Assert.Equal("Late", Store.Open().Page.Categories.Single().Name);
    }

    [Fact]
    public void Unreadable_page_is_set_aside_not_lost()
    {
        File.WriteAllText(Path.Combine(_dir, "2026-12-07.json"), "{ nope");
        Assert.Empty(Store.Open().Page.Categories);
        Assert.Contains(Directory.GetFiles(_dir), f => f.Contains("unreadable") && File.ReadAllText(f) == "{ nope");
    }

    [Fact]
    public void Collapsed_categories_stay_collapsed_the_next_day()
    {
        SaveMonday(new Category { Name = "Website", Collapsed = true, Items = [Todo("a")] }, new Category { Name = "Misc", Items = [Todo("b")] });
        _today = Mon.AddDays(1);
        Assert.Equal([true, false], Store.Open().Page.Categories.Select(c => c.Collapsed));
    }

    private DayPage Next(int days = 1)
    {
        _today = _today.AddDays(days);
        return Store.Open().Page;
    }

    private static IEnumerable<string> Texts(DayPage page) => page.Categories.SelectMany(c => c.Items).Select(i => i.Text);

    [Fact]
    public void Waiting_carries_over()
    {
        var todo = Todo("feedback");
        todo.Waiting = true;
        SaveMonday(new Category { Name = "Website", Items = [todo] });
        Assert.True(Next().Categories[0].Items[0].Waiting);
    }

    [Fact]
    public void Postponed_todo_leaves_with_its_subtasks_and_returns_on_the_day()
    {
        SaveMonday(new Category { Name = "Website", Colour = "pink", Items = [Todo("a"), Todo("a1", depth: 1), Todo("b", done: true)] });
        var page = Store.Open().Page;
        var view = Store.Postpone(page, page.Categories[0].Items[0].Id, Mon.AddDays(3), "e1");
        Assert.Equal(["b"], Texts(view.Page));
        Assert.Single(view.Later);

        Assert.Empty(Texts(Next()));
        var thursday = Next(2);
        Assert.Equal(["a", "a1"], Texts(thursday));
        Assert.Equal("pink", thursday.Categories.Single().Colour);
        Assert.Empty(Store.Open().Later);
        Assert.Equal(["a", "a1"], Texts(Store.Open().Page));
    }

    [Fact]
    public void Postponed_todo_can_be_brought_back_and_must_go_to_the_future()
    {
        SaveMonday(new Category { Name = "Website", Items = [Todo("a")] });
        var page = Store.Open().Page;
        Assert.Throws<InvalidOperationException>(() => Store.Postpone(page, page.Categories[0].Items[0].Id, Mon, "e1"));
        Store.Postpone(page, page.Categories[0].Items[0].Id, Mon.AddDays(1), "e1");
        var view = Store.BringBack("e1");
        Assert.Equal(["a"], Texts(view.Page));
        Assert.Empty(view.Later);
    }

    [Fact]
    public void Opening_a_day_that_hasnt_arrived_shows_what_was_postponed_to_it()
    {
        SaveMonday(new Category { Name = "Website", Colour = "pink", Items = [Todo("a"), Todo("b")] });
        var page = Store.Open().Page;
        Store.Postpone(page, page.Categories[0].Items[0].Id, Mon.AddDays(3), "e1");

        // The day picker offers Thursday because something is due then, so opening it must show that
        // thing - today's page would look like Thursday had nothing on it at all.
        var preview = Store.Open(Mon.AddDays(3));
        Assert.True(preview.ReadOnly);
        Assert.Equal(["a"], Texts(preview.Page));
        Assert.Equal("Website", preview.Page.Categories.Single().Name);
        Assert.Equal("pink", preview.Page.Categories.Single().Colour);

        // A day with neither a page nor anything postponed is still today's page, as it always was.
        Assert.Equal(Mon, Store.Open(Mon.AddDays(9)).Page.Date);
    }

    [Fact]
    public void Daily_repeat_comes_back_after_its_done_but_never_doubles_up()
    {
        SaveMonday(new Category { Name = "Misc", Items = [Todo("emails")] });
        var page = Store.Open().Page;
        page = Store.SetRepeat(page, page.Categories[0].Items[0].Id, RepeatKind.Daily, default).Page;
        page.Categories[0].Items[0].Done = true;
        Store.Save(page);

        Assert.Equal(["emails"], Texts(Next()));
        Assert.Equal(["emails"], Texts(Next()));
    }

    [Theory]
    [InlineData(RepeatKind.Weekly, DayOfWeek.Thursday, 2, false)] // Wednesday
    [InlineData(RepeatKind.Weekly, DayOfWeek.Thursday, 3, true)]
    [InlineData(RepeatKind.Weekly, DayOfWeek.Thursday, 4, true)] // Thursday was skipped
    [InlineData(RepeatKind.Weekly, DayOfWeek.Monday, 6, false)]
    [InlineData(RepeatKind.Weekly, DayOfWeek.Monday, 7, true)]
    [InlineData(RepeatKind.Weekdays, default(DayOfWeek), 5, false)] // Saturday
    [InlineData(RepeatKind.Weekdays, default(DayOfWeek), 7, true)]
    public void Repeats_fall_on_the_right_days(RepeatKind kind, DayOfWeek day, int daysLater, bool due) =>
        Assert.Equal(due, new RepeatRule { Kind = kind, Day = day }.IsDue(Mon.AddDays(daysLater), Mon));

    [Fact]
    public void Rewording_a_repeat_sticks_and_stopping_it_stops()
    {
        SaveMonday(new Category { Name = "Misc", Items = [Todo("emails")] });
        var page = Store.Open().Page;
        page = Store.SetRepeat(page, page.Categories[0].Items[0].Id, RepeatKind.Daily, default).Page;
        page.Categories[0].Items[0].Text = "inbox";
        page.Categories[0].Items[0].Done = true;
        Store.Save(page);
        var next = Next();
        Assert.Equal(["inbox"], Texts(next));

        Store.StopRepeat(Store.Open().Repeats.Single().Id);
        next.Categories[0].Items[0].Done = true;
        Store.Save(next);
        Assert.Empty(Texts(Next()));
    }

    [Fact]
    public void Search_lists_a_carried_todo_once_where_it_was_finished()
    {
        SaveMonday(new Category { Name = "Newsletter", Items = [Todo("Duplicate emails"), Todo("other")] });
        var page = Next();
        page.Categories[0].Items[0].Done = true;
        Store.Save(page);
        Next();

        var hit = Assert.Single(Store.Search("EMAIL newsletter"));
        Assert.Equal((Mon.AddDays(1), true), (hit.Date, hit.Done));
        Assert.Empty(Store.Search("  "));
    }

    [Fact]
    public void History_lists_what_was_finished_each_day_of_one_month()
    {
        SaveMonday(new Category { Name = "Website", Items = [Todo("report"), Todo("draft", true, 1), Todo("export", true)] });
        Next(1);
        Next(30); // January
        var days = Store.History(new DateOnly(2026, 12, 1));
        Assert.Equal([Mon.AddDays(1), Mon], days.Select(d => d.Date));
        Assert.Empty(days[0].Done);
        Assert.Equal([new("Website", "report - draft"), new("Website", "export")], days[1].Done);
    }

    [Fact]
    public void Standup_covers_last_time_done_today_still_to_do_and_waiting()
    {
        var waiting = Todo("sign off");
        waiting.Waiting = true;
        SaveMonday(new Category { Name = "Website", Items = [Todo("export", true), Todo("zip", true, 1), Todo("report"), Todo("draft", true, 1), waiting] });
        var page = Next();
        page.Categories[0].Items.Add(Todo("invoice", done: true));
        page.Categories.Add(new Category { Name = "Misc", Items = [Todo("train", done: true)] });
        Store.Save(page);
        Assert.Equal("Done Monday 7/12\n- Website: export\n    - zip\n- Website: report (in progress)\n    - draft\n\nDone today\n- Website: invoice\n- Misc: train\n\nTo do today\n- Website: report\n\nWaiting on\n- Website: sign off", Store.Standup());
    }

    [Fact]
    public void Standup_lists_each_todo_once_with_its_subtasks_beneath()
    {
        TodoItem Waiting(TodoItem item)
        {
            item.Waiting = true;
            return item;
        }
        SaveMonday(
            new Category { Name = "Newsletter", Items = [Waiting(Todo("Tag manager")), Waiting(Todo("Catch up with team", depth: 1))] },
            new Category { Name = "Website", Items = [Todo("Corrections"), Waiting(Todo("Low hours", depth: 1)), Todo("Export", true, 1), Todo("Dates", true, 2), Todo("Bug")] });
        Assert.Equal(
            """
            To do today
            - Website: Corrections
                - Low hours (waiting)
                - Export (done)
                    - Dates
            - Website: Bug

            Waiting on
            - Newsletter: Tag manager
                - Catch up with team
            """.ReplaceLineEndings("\n"), Store.Standup());
    }

    [Fact]
    public void Standup_shows_only_what_was_finished_last_time()
    {
        SaveMonday(new Category { Name = "Website", Items =
        [
            Todo("a"), Todo("a1", depth: 1), Todo("a1x", true, 2), Todo("a2", depth: 1),
            Todo("b"), Todo("b1", depth: 1), Todo("c", true),
        ] });
        Next();
        Assert.StartsWith("Done Monday 7/12\n- Website: a (in progress)\n    - a1 (in progress)\n        - a1x\n- Website: c\n\nTo do today\n", Store.Standup());
    }

    [Fact]
    public void Quick_add_joins_an_existing_category_or_starts_one()
    {
        SaveMonday(new Category { Name = "Website", Items = [Todo("a")] });
        Store.QuickAdd(" b ", "website");
        Store.QuickAdd("c", "Misc");
        var page = Store.Open().Page;
        Assert.Equal(["Website", "Misc"], page.Categories.Select(c => c.Name));
        Assert.Equal(["a", "b", "c"], Texts(page));
    }

    private void SaveClientPage()
    {
        SaveMonday(
            new Category { Name = "Misc", Items = [Todo("private")] },
            new Category { Name = "Acme", InClientView = true, Items = [Todo("shared")] });
        Store.SetClientView(true);
    }

    [Fact]
    public void Client_view_and_its_categories_last_until_turned_off()
    {
        SaveClientPage();
        var page = Next();
        Assert.Equal([false, true], page.Categories.Select(c => c.InClientView));
        Assert.Equal(Mon, Store.Open().ClientViewSince);
        Assert.Null(Store.SetClientView(false).ClientViewSince);
    }

    [Fact]
    public void Client_view_wont_open_past_pages()
    {
        SaveClientPage();
        Next();
        Assert.Equal(Mon.AddDays(1), Store.Open(Mon).Page.Date);
        Store.SetClientView(false);
        Assert.Equal(Mon, Store.Open(Mon).Page.Date);
    }

    [Fact]
    public void Quick_add_in_client_view_only_offers_and_uses_visible_categories()
    {
        SaveClientPage();
        Assert.Equal(["Acme"], Store.TodaysCategories().Select(c => c.Name));
        Store.QuickAdd("new", "Misc");
        var misc = Store.Open().Page.Categories.Where(c => c.Name == "Misc").ToList();
        Assert.Equal([("private", false), ("new", true)], misc.Select(c => (c.Items.Single().Text, c.InClientView)));
    }

    [Fact]
    public void Returning_todos_never_land_in_a_clients_copy_of_a_private_category()
    {
        SaveMonday(new Category { Name = "Misc", Items = [Todo("secret"), Todo("other")] });
        var page = Store.Open().Page;
        page = Store.Postpone(page, page.Categories[0].Items[0].Id, Mon.AddDays(1), "e1").Page;
        page.Categories.Insert(0, new Category { Name = "Misc", InClientView = true, Items = [Todo("shared")] });
        Store.SetClientView(true, page);
        Assert.Equal(["shared"], Next().Categories.Single(c => c.InClientView).Items.Select(i => i.Text));
    }

    [Fact]
    public void Finished_categories_are_offered_again()
    {
        SaveMonday(new Category { Name = "Misc", Items = [Todo("a", done: true)] });
        _today = Mon.AddDays(1);
        Assert.Equal("Misc", Store.Open().RecentCategories.Single().Name);
    }
}
