using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Audorix.Ruentis.Application.Notifications;
using Audorix.Ruentis.Application.Widgets;
using Audorix.Ruentis.Contracts.V1.Realtime;
using Audorix.Ruentis.Infrastructure.Persistence;
using Audorix.Ruentis.IntegrationTests.Support;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Audorix.Ruentis.IntegrationTests.Support.ApiSession;
using static Audorix.Ruentis.IntegrationTests.Support.TestUsers;

namespace Audorix.Ruentis.IntegrationTests;

/// <summary>Phase 176: details about signed-in visitors, and assistants of modules that answer website chats until a person does.</summary>
public sealed class WebsiteAssistantTests
{
    private const string Shop = "https://shop.example.org";

    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task An_assistant_answers_until_the_visitor_asks_for_a_person(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        using var folder = new ModuleTests.ModuleFolder();
        folder.Install("FaultyModule", "answers");
        await using var api = await StartAsync(db, With(folder));
        using var shop = await ShopAsync(api);

        // Owners choose it for each chat, with a name of their own.
        var option = Assert.Single((await JsonAsync(await shop.Ana.GetAsync(shop.Widgets + "/assistants"))).EnumerateArray());
        Assert.Equal(("answers", "Answers wrongly."), (option.GetProperty("id").GetString(), option.GetProperty("description").GetString()));
        Assert.Equal(HttpStatusCode.Forbidden, (await shop.Ben.GetAsync(shop.Widgets + "/assistants")).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await shop.ConfigAsync()).GetProperty("assistantName").ValueKind);
        Assert.Equal("widget_assistant_not_available", await ErrorCodeAsync(await shop.ChooseAsync("missing", "Nora")));
        Assert.Equal("integration_name_invalid", await ErrorCodeAsync(await shop.ChooseAsync("answers", " ")));
        AssertStatus(HttpStatusCode.OK, await shop.ChooseAsync("answers", "Nora"));
        Assert.Equal("Nora", (await shop.ConfigAsync()).GetProperty("assistantName").GetString());
        Assert.Empty((await JsonAsync(await shop.Ana.GetAsync($"/api/v1/organizations/{shop.Organization}/bots"))).EnumerateArray());

        await using var bens = await HubDevice.ConnectAsync(api, "ben@example.org");
        var live = new ConcurrentDictionary<string, bool>();
        bens.Hub.On<MessageEvent>("MessageCreated", e => live[e.Entry.Body ?? string.Empty] = e.Silent);

        // It learns who the website says the customer is, but not their name or address.
        using var dora = await shop.VisitAsync("u-1", new() { ["Plan"] = "Business", ["Seats"] = 12 });
        await dora.SendAsync("who");
        var thread = await dora.WaitForAsync("u-1 Plan=Business, Seats=12 en False 1");
        var answer = Messages(thread)[^1].GetProperty("actor");
        Assert.Equal(("Nora", true), (answer.GetProperty("displayName").GetString(), answer.GetProperty("bot").GetBoolean()));
        var supportCase = thread.GetProperty("case");
        Assert.True(supportCase.GetProperty("assistantAnswers").GetBoolean());
        Assert.Equal(JsonValueKind.Null, supportCase.GetProperty("queuePosition").ValueKind);
        await dora.SendAsync("Do you ship?");
        await dora.WaitForAsync("Answer: Do you ship?");
        var id = thread.GetProperty("conversationId").GetGuid();

        // Meanwhile nobody is told, nobody has to answer and nothing waits.
        var inbox = await shop.InboxAsync();
        Assert.Equal(0, inbox.GetProperty("counts").GetProperty("unassignedOpen").GetInt32());
        var item = Assert.Single(inbox.GetProperty("items").EnumerateArray()).GetProperty("conversation");
        Assert.True(item.GetProperty("assistantAnswers").GetBoolean());
        Assert.Equal(JsonValueKind.Null, item.GetProperty("firstResponseAtUtc").ValueKind);
        Assert.Empty((await shop.InboxAsync("&assignment=unassigned")).GetProperty("items").EnumerateArray());
        Assert.Single((await shop.InboxAsync("&assignment=assistant")).GetProperty("items").EnumerateArray());
        Assert.Equal(1, inbox.GetProperty("counts").GetProperty("assistantOpen").GetInt32());
        Assert.False(await shop.IsToldAsync(id));
        Assert.True(await SilentAsync("Do you ship?"));
        Assert.True(await SilentAsync("Answer: Do you ship?"));
        var listed = (await JsonAsync(await shop.Ben.GetAsync("/api/v1/conversations"))).EnumerateArray();
        Assert.True(Assert.Single(listed, c => c.GetProperty("id").GetGuid() == id).GetProperty("assistantAnswers").GetBoolean());

        // The team sees the details; others do not.
        var customer = await JsonAsync(await shop.Ben.GetAsync($"/api/v1/support/conversations/{id}/customer"));
        Assert.Equal((true, "u-1", "dora@shop.example"),
            (customer.GetProperty("verified").GetBoolean(), customer.GetProperty("customerId").GetString(), customer.GetProperty("email").GetString()));
        Assert.Equal(["Plan=Business", "Seats=12"], customer.GetProperty("details").EnumerateArray().Select(d => $"{d.GetProperty("name").GetString()}={d.GetProperty("value").GetString()}"));
        var (carl, _) = await SignedInAsync(api, "carl@example.org", "Carl");
        using var _1 = carl;
        Assert.Equal(HttpStatusCode.NotFound, (await carl.GetAsync($"/api/v1/support/conversations/{id}/customer")).StatusCode);

        // A newer token of the same person takes the place of the earlier one; another person's does not.
        AssertStatus(HttpStatusCode.NoContent, await dora.Http.PutAsJsonAsync("/api/v1/widget/visitor/identity", new { identityToken = shop.Token("u-1", new() { ["Plan"] = "Free" }) }, Ct));
        AssertStatus(HttpStatusCode.Unauthorized, await dora.Http.PutAsJsonAsync("/api/v1/widget/visitor/identity", new { identityToken = shop.Token("u-2", null) }, Ct));
        customer = await JsonAsync(await shop.Ben.GetAsync($"/api/v1/support/conversations/{id}/customer"));
        Assert.Equal("Free", Assert.Single(customer.GetProperty("details").EnumerateArray()).GetProperty("value").GetString());

        // From now on it is a case like any other, and the assistant is out.
        for (var i = 0; i < 2; i++)
        {
            supportCase = await JsonAsync(await dora.Http.PostAsync("/api/v1/widget/visitor/person", null, Ct));
            Assert.Equal((false, 1), (supportCase.GetProperty("assistantAnswers").GetBoolean(), supportCase.GetProperty("queuePosition").GetInt32()));
        }

        Assert.True(await shop.IsToldAsync(id));
        Assert.Equal(1, (await shop.InboxAsync()).GetProperty("counts").GetProperty("unassignedOpen").GetInt32());
        Assert.Empty((await shop.InboxAsync("&assignment=assistant")).GetProperty("items").EnumerateArray());
        await dora.SendAsync("Are you there?");
        Assert.False(await SilentAsync("Are you there?"));
        await shop.WaitUntilAnsweredAsync();
        thread = await dora.ThreadAsync();
        Assert.Equal("Are you there?", Messages(thread)[^1].GetProperty("body").GetString());
        Assert.Equal("Ben", Assert.Single(thread.GetProperty("responders").EnumerateArray()).GetProperty("displayName").GetString());

        // Another name is another account, so the earlier answers keep theirs. Switched off, people answer from the start.
        AssertStatus(HttpStatusCode.OK, await shop.ChooseAsync("answers", "Otto"));
        using var emil = await shop.VisitAsync("u-3");
        await emil.SendAsync("Hello");
        await emil.WaitForAsync("Answer: Hello");
        Assert.Contains(Messages(await dora.ThreadAsync()), m => m.GetProperty("actor").GetProperty("displayName").GetString() == "Nora");
        AssertStatus(HttpStatusCode.OK, await shop.ChooseAsync("", null));
        await emil.SendAsync("Still there?");
        await emil.WaitForPeopleAsync();
        using var fay = await shop.VisitAsync("u-4");
        await fay.SendAsync("Hello");
        Assert.False((await fay.ThreadAsync()).GetProperty("case").GetProperty("assistantAnswers").GetBoolean());

        async Task<bool> SilentAsync(string body)
        {
            for (var i = 0; i < 100; i++)
            {
                if (live.TryGetValue(body, out var silent))
                {
                    return silent;
                }

                await Task.Delay(100, Ct);
            }

            throw new InvalidOperationException($"'{body}' did not arrive.");
        }
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_person_who_writes_or_takes_the_case_ends_the_assistant(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        using var folder = new ModuleTests.ModuleFolder();
        folder.Install("FaultyModule", "answers");
        await using var api = await StartAsync(db, With(folder));
        using var shop = await ShopAsync(api, "answers");
        using var dora = await shop.VisitAsync("u-1");
        using var emil = await shop.VisitAsync("u-2");

        // Both while the assistant thinks: its answer comes too late and is not shown.
        await dora.SendAsync("wait");
        await emil.SendAsync("wait");
        var (first, second) = ((await dora.ThreadAsync()).GetProperty("conversationId").GetGuid(), (await emil.ThreadAsync()).GetProperty("conversationId").GetGuid());
        AssertStatus(HttpStatusCode.Created, await shop.Ben.PostAsync($"/api/v1/conversations/{first}/messages", new { clientMessageId = "b1", body = "I will help you." }));
        AssertStatus(HttpStatusCode.OK, await shop.Ben.PostAsync($"/api/v1/support/conversations/{second}/claim"));
        await File.WriteAllTextAsync(folder.File("answers", "answer-now"), "", Ct);
        await shop.WaitUntilAnsweredAsync();
        foreach (var visitor in new[] { dora, emil })
        {
            var thread = await visitor.ThreadAsync();
            Assert.False(thread.GetProperty("case").GetProperty("assistantAnswers").GetBoolean());
            Assert.DoesNotContain(Messages(thread), m => m.GetProperty("actor").GetProperty("bot").GetBoolean());
        }

        var items = (await shop.InboxAsync()).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("conversation")).ToList();
        Assert.NotEqual(JsonValueKind.Null, items.Single(c => c.GetProperty("conversationId").GetGuid() == first).GetProperty("firstResponseAtUtc").ValueKind);
    }

    [Fact]
    public async Task Whatever_goes_wrong_people_answer()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        using var folder = new ModuleTests.ModuleFolder();
        folder.Install("FaultyModule", "answers");
        var settings = With(folder);
        (settings["Widgets:AssistantTimeLimit"], settings["Widgets:AssistantAnswersPerConversation"]) = ("00:00:02", "2");
        string token;
        await using (var api = await StartAsync(db, settings))
        {
            using var shop = await ShopAsync(api, "answers");
            string[] failures = ["slow", "wait", "long", "empty", "null", "fail"];
            var visitors = new List<Visit>();
            foreach (var failure in failures)
            {
                visitors.Add(await shop.VisitAsync("u-" + failure));
                await visitors[^1].SendAsync(failure);
            }

            foreach (var visitor in visitors)
            {
                var thread = await visitor.WaitForPeopleAsync();
                Assert.Single(Messages(thread)); // No answer, only the visitor's message.
                visitor.Dispose();
            }

            // It does not go on for ever either.
            using var dora = await shop.VisitAsync("u-1");
            await dora.SendAsync("one");
            await dora.WaitForAsync("Answer: one");
            await dora.SendAsync("two");
            await dora.WaitForAsync("Answer: two");
            await dora.SendAsync("three");
            Assert.Equal("three", Messages(await dora.WaitForPeopleAsync())[^1].GetProperty("body").GetString());

            using var emil = await shop.VisitAsync("u-2");
            await emil.SendAsync("Hello");
            await emil.WaitForAsync("Answer: Hello");
            await shop.WaitUntilAnsweredAsync(); // Otherwise the turn is repeated after the restart, without the module.
            token = emil.Http.DefaultRequestHeaders.Authorization!.Parameter!;
        }

        // The module was removed while a conversation was with it.
        await using (var api = await StartAsync(db))
        {
            using var emil = new Visit(VisitorClient(api, token));
            Assert.True((await emil.ThreadAsync()).GetProperty("case").GetProperty("assistantAnswers").GetBoolean());
            await emil.SendAsync("Still there?");
            await emil.WaitForPeopleAsync();
        }
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task The_sample_module_answers_from_its_notes_and_hands_over_what_it_does_not_know(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        using var folder = new ModuleTests.ModuleFolder();
        folder.Install("SampleModule", "notes");
        await using var api = await StartAsync(db, With(folder));
        using var shop = await ShopAsync(api, "notes");
        AssertStatus(HttpStatusCode.Created, await shop.Ana.PostAsync($"/api/v1/modules/notes/organizations/{shop.Organization}", new { text = "Shipping takes two days." }));

        // The owner tries it in the settings.
        var session = await JsonAsync(await shop.Ana.PostAsync($"{shop.Widgets}/{shop.Widget}/test-session", new { language = "es" }));
        using var test = new Visit(VisitorClient(api, session.GetProperty("token").GetString()!));
        await test.SendAsync("How long is shipping?");
        await test.WaitForAsync("Shipping takes two days.");
        await test.SendAsync("Where are you?");
        var thread = await test.WaitForPeopleAsync();
        Assert.Equal("Eso no lo sé. Te responderá una persona.", Messages(thread)[^1].GetProperty("body").GetString());

        // The assistant hears about Romanian too (Phase 178).
        session = await JsonAsync(await shop.Ana.PostAsync($"{shop.Widgets}/{shop.Widget}/test-session", new { language = "ro" }));
        using var romanian = new Visit(VisitorClient(api, session.GetProperty("token").GetString()!));
        await romanian.SendAsync("Unde sunteți?");
        Assert.Equal("Nu știu acest lucru. Vă va răspunde o persoană.", Messages(await romanian.WaitForPeopleAsync())[^1].GetProperty("body").GetString());
    }

    private static Dictionary<string, string?> With(ModuleTests.ModuleFolder folder) => new()
    {
        ["Modules:Folder"] = folder.Path, ["Database:MigrateOnStartup"] = "true",
    };

    private static List<JsonElement> Messages(JsonElement thread) =>
        [.. thread.GetProperty("items").EnumerateArray().Where(i => i.GetProperty("kind").GetString() == "message")];

    private static HttpClient VisitorClient(RuentisApiFactory api, string token)
    {
        var client = api.CreateHttpsClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>Ana owns the organization, Ben answers its website chat.</summary>
    private static async Task<ShopTeam> ShopAsync(RuentisApiFactory api, string? assistant = null)
    {
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        var organization = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));
        var created = await JsonAsync(await ana.PostAsync($"/api/v1/organizations/{organization}/widgets", new { name = "Shop" }));
        var shop = new ShopTeam(api, ana, ben, benId, organization, created.GetProperty("widget").GetProperty("id").GetGuid(), created.GetProperty("signingSecret").GetString()!);
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"{shop.Widgets}/{shop.Widget}",
            new { title = "Chat with us", allowedOrigins = new[] { Shop }, responderIds = new[] { benId }, enabled = true }));
        if (assistant is not null)
        {
            AssertStatus(HttpStatusCode.OK, await shop.ChooseAsync(assistant, "Nora"));
        }

        return shop;
    }

    private sealed record ShopTeam(RuentisApiFactory Api, ApiSession Ana, ApiSession Ben, Guid BenId, Guid Organization, Guid Widget, string Secret) : IDisposable
    {
        public string Widgets => $"/api/v1/organizations/{Organization}/widgets";

        public Task<HttpResponseMessage> ChooseAsync(string id, string? name) => Ana.SendAsync(HttpMethod.Put, $"{Widgets}/{Widget}", new { assistant = new { id, name } });

        public string Token(string subject, Dictionary<string, object?>? details) =>
            IdentityTokens.Sign(Secret, Widget, subject, "Dora", "dora@shop.example", DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5), details);

        public async Task<JsonElement> ConfigAsync()
        {
            using var client = Api.CreateHttpsClient();
            return await JsonAsync(await client.GetAsync($"/api/v1/widget/{Widget}/config", Ct));
        }

        public async Task<Visit> VisitAsync(string subject, Dictionary<string, object?>? details = null)
        {
            using var client = Api.CreateHttpsClient();
            var response = await client.PostAsJsonAsync($"/api/v1/widget/{Widget}/sessions", new { identityToken = Token(subject, details), parentOrigin = Shop, language = "en" }, Ct);
            AssertStatus(HttpStatusCode.OK, response, await response.Content.ReadAsStringAsync(Ct));
            return new Visit(VisitorClient(Api, (await JsonAsync(response)).GetProperty("token").GetString()!));
        }

        public async Task<JsonElement> InboxAsync(string filter = "") =>
            await JsonAsync(await Ben.GetAsync($"/api/v1/organizations/{Organization}/support/inbox?status=all&take=20{filter}"));

        /// <summary>Whether Ben would get an email about unread messages of the case.</summary>
        public async Task<bool> IsToldAsync(Guid conversationId)
        {
            await using var scope = Api.Services.CreateAsyncScope();
            var now = DateTimeOffset.UtcNow;
            return (await scope.ServiceProvider.GetRequiredService<INotificationStore>().ListPendingEmailAsync(now.AddHours(-1), now.AddMinutes(1), 100, Ct))
                .Any(n => n.UserId == BenId && n.ConversationId == conversationId);
        }

        public Task WaitUntilAnsweredAsync() => UntilAsync(async () =>
        {
            await using var scope = Api.Services.CreateAsyncScope();
            return !await scope.ServiceProvider.GetRequiredService<RuentisDbContext>().AssistantTurns.AnyAsync(Ct);
        });

        public void Dispose()
        {
            Ana.Dispose();
            Ben.Dispose();
        }
    }

    private sealed record Visit(HttpClient Http) : IDisposable
    {
        private int _sent;

        public async Task SendAsync(string body)
        {
            var response = await Http.PostAsJsonAsync("/api/v1/widget/visitor/messages", new { clientMessageId = $"m{Guid.NewGuid():N}{_sent++}", body }, Ct);
            AssertStatus(HttpStatusCode.Created, response, await response.Content.ReadAsStringAsync(Ct));
        }

        public async Task<JsonElement> ThreadAsync() => await JsonAsync(await Http.GetAsync("/api/v1/widget/visitor/conversation", Ct));

        public async Task<JsonElement> WaitForAsync(string answer)
        {
            JsonElement thread = default;
            await UntilAsync(async () => Messages(thread = await ThreadAsync()).Any(m => m.GetProperty("body").GetString() == answer));
            return thread;
        }

        public async Task<JsonElement> WaitForPeopleAsync()
        {
            JsonElement thread = default;
            await UntilAsync(async () => !(thread = await ThreadAsync()).GetProperty("case").GetProperty("assistantAnswers").GetBoolean());
            return thread;
        }

        public void Dispose() => Http.Dispose();
    }

    private static async Task UntilAsync(Func<Task<bool>> done)
    {
        var limit = DateTimeOffset.UtcNow.AddSeconds(30);
        while (!await done())
        {
            Assert.True(DateTimeOffset.UtcNow < limit, "It did not happen within 30 seconds.");
            await Task.Delay(100, Ct);
        }
    }
}
