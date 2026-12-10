using System.Text.Json;
using Daybook;
using Xunit;

public sealed class TeamsCaptureTests
{
    [Theory]
    [InlineData("me", null, true, true)]
    [InlineData("me", "coworker", false, false)]
    [InlineData("coworker", "me", true, false)]
    [InlineData("coworker", "someone-else", false, false)]
    [InlineData("coworker", null, false, false)]
    public void Task_messages_are_routed_by_their_real_mention(string sender, string? recipient, bool captured, bool own)
    {
        var mentions = recipient is null ? Array.Empty<object>() :
            [new { mentioned = new { user = new { id = recipient } } }];
        const string graphLink = "https://teams.microsoft.com/l/message/chat/message?tenantId=example";
        var message = JsonSerializer.SerializeToNode(new
        {
            id = "message",
            webUrl = graphLink,
            from = new { user = new { id = sender, displayName = sender } },
            body = new
            {
                contentType = "html",
                content = recipient is null ? "#task Review the proposal" :
                    "<at id=\"0\">A Person</at> #task Review the proposal",
            },
            mentions,
        })!.AsObject();
        var assignments = new List<TeamsAssignment>();

        TeamsCapture.ReadMessage("me", "chat", message, assignments, []);

        if (!captured) { Assert.Empty(assignments); return; }
        var assignment = Assert.Single(assignments);
        Assert.Equal(own, assignment.IsOwn);
        Assert.Equal("Review the proposal", assignment.Text);
        Assert.Equal(graphLink, assignment.Link);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("https://example.com/l/message/chat/message")]
    [InlineData("http://teams.microsoft.com/l/message/chat/message")]
    [InlineData("https://teams.microsoft.com/l/meetup-join/chat")]
    public void Missing_or_invalid_graph_links_fall_back_to_a_chat_message_link(string? url)
    {
        var assignment = new TeamsAssignment("key", "19:one&two@unq.gbl.spaces", "1563480968434",
            "Review the proposal", "Coworker", DateTimeOffset.UtcNow, IsOwn: false, WebUrl: url);

        Assert.Equal("https://teams.microsoft.com/l/message/19%3Aone%26two%40unq.gbl.spaces/1563480968434" +
            "?context=%7B%22contextType%22%3A%22chat%22%7D", assignment.Link);
    }

    [Fact]
    public void Previously_saved_assignments_rebuild_the_link_from_their_message_ids()
    {
        var assignment = JsonSerializer.Deserialize<TeamsAssignment>("""
            {"key":"key","chatId":"chat","messageId":"123","text":"Review the proposal","sender":"Coworker",
             "created":"2026-12-10T12:00:00Z","isOwn":false,"link":"https://teams.microsoft.com/l/message/chat/123"}
            """, PageStore.Json);

        Assert.NotNull(assignment);
        Assert.Equal("https://teams.microsoft.com/l/message/chat/123?context=%7B%22contextType%22%3A%22chat%22%7D",
            assignment.Link);
    }
}
