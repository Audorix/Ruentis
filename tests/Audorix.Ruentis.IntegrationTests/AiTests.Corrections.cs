using System.Net;
using System.Text.Json;
using Audorix.Ruentis.Infrastructure.Persistence;
using Audorix.Ruentis.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Audorix.Ruentis.IntegrationTests.Support.ApiSession;

namespace Audorix.Ruentis.IntegrationTests;

/// <summary>Phase 94: people correct and approve transcripts, and search finds the approved ones.</summary>
public sealed partial class AiTests
{
    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_transcript_is_corrected_and_approved_and_then_found_by_search(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var ai = new FakeAi { Spoken = "The budjet is fine" };
        await using var api = await StartSpeechAsync(db, ai, new AdjustableTime());
        using var team = await Team.OpenAsync(api);
        var (carl, _) = await TestUsers.SignedInAsync(api, "carl@example.org", "Carl");
        using var outsider = carl;
        AssertStatus(HttpStatusCode.OK, await team.Ana.SendAsync(HttpMethod.Put, Speech(team), Listening()));
        await AllowVoiceNotesAsync(team, true);

        // Ben's own, and Ana manages the channel.
        var (message, file) = await SpeakAsync(team.Ben, team.Channel, 4);
        Assert.Equal("transcript_changed", await ErrorCodeAsync(await ApproveAsync(team.Ben, file, 1)));
        AssertStatus(HttpStatusCode.Accepted, await team.Ana.PostAsync(Transcript(file)));
        var review = (await TranscriptAsync(team.Ben, file, "done")).GetProperty("review");
        Assert.Equal((1, true, JsonValueKind.Null, JsonValueKind.Null), (review.GetProperty("revision").GetInt32(), review.GetProperty("canCorrect").GetBoolean(),
            review.GetProperty("corrected").ValueKind, review.GetProperty("approved").ValueKind));
        Assert.Equal((true, false), (await MayCorrectAsync(team.Ana, team.Channel), await MayCorrectAsync(team.Ben, team.Channel)));
        await IndexedAsync(api);
        Assert.Empty(await FoundAsync(team.Ana, "budjet")); // What only the AI wrote is not found.

        // A member can't touch what somebody else said, and a stranger sees nothing.
        var (_, others) = await SpeakAsync(team.Ana, team.Channel, 3);
        AssertStatus(HttpStatusCode.Accepted, await team.Ben.PostAsync(Transcript(others)));
        Assert.False((await TranscriptAsync(team.Ben, others, "done")).GetProperty("review").GetProperty("canCorrect").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await CorrectAsync(team.Ben, others, new { revision = 1, text = "No" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ApproveAsync(team.Ben, others, 1)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ApproveAsync(outsider, file, 1)).StatusCode);

        // Corrected by the manager: everybody gets it, also apps that were offline.
        var cursor = (await JsonAsync(await team.Ben.GetAsync("/api/v1/changes/cursor"))).GetProperty("cursor").GetString()!;
        await AssertFieldAsync("transcript_invalid", await CorrectAsync(team.Ana, file, new { revision = 1, lines = new[] { "x" } }));
        await AssertFieldAsync("transcript_too_long", await CorrectAsync(team.Ana, file, new { revision = 1, text = new string('a', 50_001) }));
        var corrected = await JsonAsync(await CorrectAsync(team.Ana, file, new { revision = 1, text = " The bud\u0000get is fine.\r\nThanks. " }));
        Assert.Equal("The bud get is fine.\nThanks.", corrected.GetProperty("text").GetString());
        Assert.Equal("Ana", corrected.GetProperty("review").GetProperty("corrected").GetProperty("by").GetProperty("displayName").GetString());
        Assert.Equal(JsonValueKind.Null, corrected.GetProperty("review").GetProperty("approved").ValueKind);
        Assert.Equal(("corrected", 2), await StatusAsync(team.Ben, team.Channel, message));
        Assert.Contains("The bud get is fine.", (await JsonAsync(await team.Ben.GetAsync($"/api/v1/changes?since={Uri.EscapeDataString(cursor)}"))).GetRawText(), StringComparison.Ordinal);

        // Ben still has the first one on the screen: nothing is overwritten or approved unseen.
        Assert.Equal("transcript_changed", await ErrorCodeAsync(await CorrectAsync(team.Ben, file, new { revision = 1, text = "Mine" })));
        Assert.Equal("transcript_changed", await ErrorCodeAsync(await ApproveAsync(team.Ben, file, 1)));
        await IndexedAsync(api);
        Assert.Empty(await FoundAsync(team.Ana, "thanks"));

        // Saved and approved at once; found by everybody who can read the conversation.
        var approved = (await JsonAsync(await CorrectAsync(team.Ben, file, new { revision = 2, text = "The Búdget is fine.", approve = true }))).GetProperty("review");
        Assert.Equal(("Ben", "Ben"), (By(approved, "corrected"), By(approved, "approved")));
        Assert.Equal("approved", (await StatusAsync(team.Ana, team.Channel, message)).Status);
        await IndexedAsync(api);
        Assert.Equal([(message, (double?)null, "The Búdget is fine.")], await FoundAsync(team.Ana, "budg fine"));
        Assert.Empty(await FoundAsync(outsider, "budget"));
        Assert.Empty(await FoundAsync(team.Ana, "thanks"));

        // Any further correction ends the approval, and so does taking it back.
        var revision = approved.GetProperty("revision").GetInt32();
        review = (await JsonAsync(await CorrectAsync(team.Ana, file, new { revision, text = "The budget is not fine." }))).GetProperty("review");
        Assert.Equal(JsonValueKind.Null, review.GetProperty("approved").ValueKind);
        await IndexedAsync(api);
        Assert.Empty(await FoundAsync(team.Ana, "budget"));
        review = (await JsonAsync(await ApproveAsync(team.Ana, file, review.GetProperty("revision").GetInt32()))).GetProperty("review");
        Assert.Equal(("Ana", "Ana"), (By(review, "corrected"), By(review, "approved")));
        await IndexedAsync(api);
        Assert.Single(await FoundAsync(team.Ben, "budget"));
        review = (await JsonAsync(await ApproveAsync(team.Ben, file, review.GetProperty("revision").GetInt32(), approved: false))).GetProperty("review");
        await IndexedAsync(api);
        Assert.Empty(await FoundAsync(team.Ben, "budget"));

        // Asking again does not replace what people wrote, and it goes with the message.
        AssertStatus(HttpStatusCode.OK, await ApproveAsync(team.Ben, file, review.GetProperty("revision").GetInt32()));
        AssertStatus(HttpStatusCode.Accepted, await team.Ana.PostAsync(Transcript(file)));
        Assert.Equal("The budget is not fine.", await ShownAsync(team.Ana, team.Channel, message));
        AssertStatus(HttpStatusCode.NoContent, await team.Ana.SendAsync(HttpMethod.Delete, team.Message(message)));
        Assert.Equal(HttpStatusCode.NotFound, (await CorrectAsync(team.Ben, file, new { revision = 7, text = "x" })).StatusCode);
        await IndexedAsync(api);
        Assert.Empty(await FoundAsync(team.Ben, "budget"));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task The_lines_of_a_long_recording_keep_their_times_and_search_leads_to_them(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var ai = new FakeAi();
        await using var api = await StartSpeechAsync(db, ai, new AdjustableTime());
        using var team = await Team.OpenAsync(api);
        AssertStatus(HttpStatusCode.OK, await team.Ana.SendAsync(HttpMethod.Put, Speech(team), Listening()));
        await AllowRecordingsAsync(team, true);
        ai.Listen = (_, _) => new
        {
            text = "x",
            segments = new[]
            {
                new { start = 0.5, end = 1.0, text = "Welcom.", speaker = "A" },
                new { start = 1.5, end = 2.0, text = "Ehm.", speaker = "B" },
                new { start = 3.0, end = 4.0, text = "We open in Lisbon.", speaker = "A" },
            },
        };
        var (message, file) = await SpeakAsync(team.Ana, team.Channel, 500);
        AssertStatus(HttpStatusCode.Accepted, await team.Ben.PostAsync(Transcript(file)));
        Assert.Equal(3, (await TranscriptAsync(team.Ana, file, "done")).GetProperty("lines").GetArrayLength());
        Assert.Equal((null, 1), await StatusAsync(team.Ben, team.Channel, message));

        await AssertFieldAsync("transcript_invalid", await CorrectAsync(team.Ana, file, new { revision = 1, lines = new[] { "Welcome." } }));
        await AssertFieldAsync("transcript_invalid", await CorrectAsync(team.Ana, file, new { revision = 1, text = "Welcome." }));
        var done = await JsonAsync(await CorrectAsync(team.Ana, file, new { revision = 1, lines = new[] { "Welcome.", " ", "We open\nin Lisbon in May." }, approve = true }));
        Assert.Equal(["A1 0.5 Welcome.", "A1 3 We open in Lisbon in May."], done.GetProperty("lines").EnumerateArray().Select(l => FormattableString.Invariant(
            $"{l.GetProperty("speaker").GetString()}{l.GetProperty("section").GetInt32()} {l.GetProperty("start").GetDouble()} {l.GetProperty("text").GetString()}")));
        Assert.Equal("Welcome.\nWe open in Lisbon in May.", done.GetProperty("text").GetString());
        await IndexedAsync(api);
        Assert.Equal([(message, 3d, "We open in Lisbon in May.")], await FoundAsync(team.Ben, "may lisbon"));
        Assert.Empty(await FoundAsync(team.Ben, "ehm"));

        // Two words that were said at different places: both are shown, in their order.
        Assert.Equal([(message, 0.5, "Welcome."), (message, 3d, "We open in Lisbon in May.")], await FoundAsync(team.Ben, "lisbon welcome"));

        // The longest text there can be, in letters that take the most room: it is indexed, and so is what comes after it.
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var data = scope.ServiceProvider.GetRequiredService<RuentisDbContext>();
            var endless = string.Join(' ', Enumerable.Range(0, 170_000).Select(i => $"{(char)(0x4E00 + (i % 20_000))}{(char)(0x4E00 + (i / 20_000))}"));
            await data.AttachmentTranscripts.ExecuteUpdateAsync(s => s.SetProperty(t => t.Text, "begin " + endless), Ct);
        }

        var revision = done.GetProperty("review").GetProperty("revision").GetInt32();
        AssertStatus(HttpStatusCode.OK, await team.Ana.SendAsync(HttpMethod.Put, team.Message(message), new { body = "Agenda" }));
        await SayAsync(team.Ben, team.Channel, "Afterwards");
        await IndexedAsync(api);
        Assert.Single((await JsonAsync(await team.Ben.GetAsync("/api/v1/search?q=begin"))).GetProperty("items").EnumerateArray());
        Assert.Single((await JsonAsync(await team.Ben.GetAsync("/api/v1/search?q=afterwards"))).GetProperty("items").EnumerateArray());
        Assert.Equal(2, revision - 1);
    }

    [Fact]
    public async Task In_support_conversations_whoever_answers_can_correct_what_visitors_said()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        await using var api = await StartSpeechAsync(db, new FakeAi(), new AdjustableTime());
        using var team = await Team.OpenAsync(api);
        using var visitor = await VisitorAsync(api, await SupportWidgetAsync(team));
        var conversation = await WriteAsync(visitor, "Hola");
        Assert.True(await MayCorrectAsync(team.Ana, conversation));
        Assert.Equal(HttpStatusCode.NotFound, (await team.Ben.GetAsync($"/api/v1/conversations/{conversation}/transcription")).StatusCode);
    }

    private static Task<HttpResponseMessage> CorrectAsync(ApiSession session, Guid file, object body) => session.SendAsync(HttpMethod.Put, Transcript(file), body);

    private static Task<HttpResponseMessage> ApproveAsync(ApiSession session, Guid file, int revision, bool approved = true) =>
        session.SendAsync(HttpMethod.Put, Transcript(file) + "/approval", new { revision, approved });

    private static async Task<bool> MayCorrectAsync(ApiSession session, Guid conversation) =>
        (await JsonAsync(await session.GetAsync($"/api/v1/conversations/{conversation}/transcription"))).GetProperty("canCorrect").GetBoolean();

    private static string? By(JsonElement review, string what) => review.GetProperty(what).GetProperty("by").GetProperty("displayName").GetString();

    private static async Task<(string? Status, int Revision)> StatusAsync(ApiSession reader, Guid conversation, Guid message)
    {
        var file = (await JsonAsync(await reader.GetAsync($"/api/v1/conversations/{conversation}/history"))).GetProperty("items").EnumerateArray()
            .Single(e => e.GetProperty("id").GetGuid() == message).GetProperty("attachments")[0];
        return (file.GetProperty("transcriptStatus").GetString(), file.GetProperty("transcriptRevision").GetInt32());
    }

    /// <summary>Every change so far is in the index.</summary>
    private static Task IndexedAsync(RuentisApiFactory api) => WaitAsync(async () =>
    {
        await using var scope = api.Services.CreateAsyncScope();
        return !await scope.ServiceProvider.GetRequiredService<RuentisDbContext>().SearchQueue.AnyAsync(Ct);
    });

    private static async Task<List<(Guid Message, double? Start, string Text)>> FoundAsync(ApiSession session, string query)
    {
        var items = (await JsonAsync(await session.GetAsync($"/api/v1/search?q={Uri.EscapeDataString(query)}"))).GetProperty("items").EnumerateArray();
        return items.SelectMany(i => i.GetProperty("spoken").EnumerateArray().Select(s => (i.GetProperty("message").GetProperty("id").GetGuid(),
            s.GetProperty("start").ValueKind == JsonValueKind.Null ? (double?)null : s.GetProperty("start").GetDouble(), s.GetProperty("text").GetString()!))
            .DefaultIfEmpty((i.GetProperty("message").GetProperty("id").GetGuid(), null, "found without a place"))).ToList();
    }
}
