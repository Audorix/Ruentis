using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Audorix.Ruentis.Infrastructure.Persistence;
using Audorix.Ruentis.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Audorix.Ruentis.IntegrationTests.Support.ApiSession;
using static Audorix.Ruentis.IntegrationTests.Support.TestUsers;

namespace Audorix.Ruentis.IntegrationTests;

/// <summary>Secret addresses other systems post to (Phase 169, ADR-072).</summary>
public sealed class IncomingMessageTests
{
    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Another_system_posts_with_the_secret_address_until_it_is_replaced_or_removed(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (carl, _) = await SignedInAsync(api, "carl@example.org", "Carl");
        using var _1 = ana;
        using var _2 = ben;
        using var _3 = carl;
        var org = await CreateOrganizationAsync(ana, (ben, "ben@example.org"), (carl, "carl@example.org"));
        var channel = await ChannelAsync(ana, org, benId);
        var addresses = $"/api/v1/channels/{channel}/incoming-addresses";

        // Managers only; outsiders do not even learn that the channel exists.
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.GetAsync(addresses)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.PostAsync(addresses, new { name = "Monitoring" })).StatusCode);
        Assert.Equal("channel_not_found", await ErrorCodeAsync(await carl.GetAsync(addresses)));
        Assert.Equal("integration_name_invalid", await ErrorCodeAsync(await ana.PostAsync(addresses, new { name = " " })));

        var (id, url) = await CreateAsync(ana, addresses, " Monitoring ");
        Assert.StartsWith("https://chat.test/api/v1/incoming/rtin_", url, StringComparison.Ordinal);
        var listed = await JsonAsync(await ana.GetAsync(addresses));
        Assert.DoesNotContain(url[^43..], listed.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(("Monitoring", url[^4..], JsonValueKind.Null), (listed[0].GetProperty("name").GetString(), listed[0].GetProperty("ending").GetString(), listed[0].GetProperty("lastUsedAtUtc").ValueKind));

        // No sign-in and no antiforgery token. JSON (also when called a form), a form, and plain text.
        using var other = api.CreateHttpsClient();
        var unreadBefore = await UnreadAsync(ben);
        await PostAsync(other, url, """{"text":"Disk is **full** @everyone"}""", "application/json");
        await PostAsync(other, url, """{"text":"Second","username":"Ana"}""", "application/x-www-form-urlencoded");
        await PostAsync(other, url, "text=Third+one", "application/x-www-form-urlencoded");
        await PostAsync(other, url, "{ Fourth", "text/plain");
        await PostAsync(other, url, "Fifth", null);

        var messages = await MessagesAsync(ben, channel);
        Assert.Equal(["Disk is **full** @everyone", "Second", "Third one", "{ Fourth", "Fifth"], messages.Select(m => m.GetProperty("body").GetString()));
        Assert.All(messages, m => Assert.Equal(("Monitoring", true), (m.GetProperty("actor").GetProperty("displayName").GetString(), m.GetProperty("automated").GetBoolean())));
        Assert.All(messages, m => Assert.Equal(JsonValueKind.Null, m.GetProperty("mentions").ValueKind)); // @everyone stays text
        Assert.Equal(unreadBefore + 5, await UnreadAsync(ben));
        Assert.NotEqual(JsonValueKind.Null, (await JsonAsync(await ana.GetAsync(addresses)))[0].GetProperty("lastUsedAtUtc").ValueKind);

        // A person's own message has no such mark, and the sender is nobody one can find or see in the channel.
        AssertStatus(HttpStatusCode.Created, await ben.PostAsync($"/api/v1/conversations/{channel}/messages", new { clientMessageId = "b1", body = "On it" }));
        Assert.False((await MessagesAsync(ben, channel))[^1].GetProperty("automated").GetBoolean());
        Assert.Equal(2, (await JsonAsync(await ana.GetAsync($"/api/v1/channels/{channel}"))).GetProperty("members").GetArrayLength());

        // What cannot be used is refused, with a reason.
        Assert.Equal((HttpStatusCode.BadRequest, "validation_failed"), await RefusedAsync(other, url, """{"message":"x"}""", "application/json"));
        Assert.Equal((HttpStatusCode.BadRequest, "validation_failed"), await RefusedAsync(other, url, "not json", "application/json"));
        Assert.Equal((HttpStatusCode.BadRequest, "validation_failed"), await RefusedAsync(other, url, """{"text":"\ud800"}""", "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, (await RefusedAsync(other, url, "  ", "text/plain")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await RefusedAsync(other, url, new string('x', 4001), "text/plain")).Status);
        Assert.Equal((HttpStatusCode.RequestEntityTooLarge, "incoming_message_too_large"), await RefusedAsync(other, url, new string('x', (64 * 1024) + 1), "text/plain"));
        Assert.Equal((HttpStatusCode.NotFound, "incoming_address_not_found"), await RefusedAsync(other, url[..^1] + "!", "x", "text/plain"));
        Assert.Equal(6, (await MessagesAsync(ben, channel)).Count);

        // Replacing stops the previous address at once; removing stops it for good and keeps the messages.
        var replaced = await ana.PostAsync($"{addresses}/{id}/secret");
        AssertStatus(HttpStatusCode.OK, replaced);
        var second = (await JsonAsync(replaced)).GetProperty("url").GetString()!;
        Assert.Equal((HttpStatusCode.NotFound, "incoming_address_not_found"), await RefusedAsync(other, url, "x", "text/plain"));
        await PostAsync(other, second, "Sixth", "text/plain");
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.SendAsync(HttpMethod.Delete, $"{addresses}/{id}")).StatusCode);

        // An archived channel takes no messages.
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/channels/{channel}/archived", new { archived = true }));
        Assert.Equal((HttpStatusCode.Conflict, "channel_archived"), await RefusedAsync(other, second, "x", "text/plain"));
        Assert.Equal("channel_archived", await ErrorCodeAsync(await ana.PostAsync(addresses, new { name = "Shop" })));
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/channels/{channel}/archived", new { archived = false }));

        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"{addresses}/{id}"));
        Assert.Equal("incoming_address_not_found", await ErrorCodeAsync(await ana.SendAsync(HttpMethod.Delete, $"{addresses}/{id}")));
        Assert.Equal((HttpStatusCode.NotFound, "incoming_address_not_found"), await RefusedAsync(other, second, "x", "text/plain"));
        Assert.Equal(0, (await JsonAsync(await ana.GetAsync(addresses))).GetArrayLength());
        Assert.Contains(await MessagesAsync(ben, channel), m => m.GetProperty("body").GetString() == "Sixth" && m.GetProperty("actor").GetProperty("displayName").GetString() == "Monitoring");

        await using var scope = api.Services.CreateAsyncScope();
        var data = scope.ServiceProvider.GetRequiredService<RuentisDbContext>();
        var actions = await data.AuditEntries.AsNoTracking().Where(e => e.Action.StartsWith("organization.incoming_address")).Select(e => new { e.Action, e.Details }).ToListAsync(Ct);
        Assert.Equal(["organization.incoming_address_created", "organization.incoming_address_removed", "organization.incoming_address_replaced"], actions.Select(a => a.Action).Order(StringComparer.Ordinal));
        Assert.All(actions, a => Assert.DoesNotContain("rtin_", a.Details ?? string.Empty, StringComparison.Ordinal));
        Assert.DoesNotContain(await data.IncomingAddresses.AsNoTracking().Select(a => a.SecretHash).ToListAsync(Ct), h => h is not null);
        // The stand-in goes with the organization, also after its address was removed.
        var sender = (await data.IncomingAddresses.AsNoTracking().SingleAsync(Ct)).SenderUserId;
        Assert.True(await data.Users.AnyAsync(u => u.Id == sender, Ct));
        var name = (await JsonAsync(await ana.GetAsync($"/api/v1/organizations/{org}"))).GetProperty("name").GetString();
        AssertStatus(HttpStatusCode.NoContent, await ana.PostAsync($"/api/v1/organizations/{org}/delete", new { confirmName = name }));
        Assert.False(await data.Users.AnyAsync(u => u.Id == sender, Ct));
        Assert.False(await data.IncomingAddresses.AnyAsync(Ct));
    }

    [Fact]
    public async Task Addresses_per_channel_and_messages_per_minute_are_limited()
    {
        await using var db = new SqliteTestDatabase();
        await using var api = await StartAsync(db, new Dictionary<string, string?> { ["Integrations:IncomingMessagesPerMinute"] = "3" });
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        using var _1 = ana;
        var channel = await ChannelAsync(ana, await CreateOrganizationAsync(ana));
        var addresses = $"/api/v1/channels/{channel}/incoming-addresses";
        var (_, first) = await CreateAsync(ana, addresses, "One");
        var (_, second) = await CreateAsync(ana, addresses, "Two");
        for (var i = 3; i <= 10; i++)
        {
            await CreateAsync(ana, addresses, "One"); // The same name twice is fine: the endings differ.
        }

        Assert.Equal("incoming_addresses_limit", await ErrorCodeAsync(await ana.PostAsync(addresses, new { name = "Eleven" })));

        using var other = api.CreateHttpsClient();
        for (var i = 0; i < 3; i++)
        {
            await PostAsync(other, first, $"Message {i}", "text/plain");
        }

        Assert.Equal((HttpStatusCode.TooManyRequests, "too_many_requests"), await RefusedAsync(other, first, "x", "text/plain"));
        await PostAsync(other, second, "Not affected", "text/plain");
        // Trying secrets runs into the limit per client address.
        HttpStatusCode last;
        var tries = 0;
        do
        {
            last = (await RefusedAsync(other, "/api/v1/incoming/rtin_guess", "x", "text/plain")).Status;
        }
        while (last == HttpStatusCode.NotFound && ++tries < 400);
        Assert.Equal(HttpStatusCode.TooManyRequests, last);
    }

    private static async Task<Guid> ChannelAsync(ApiSession owner, Guid org, params Guid[] others)
    {
        var ws = (await JsonAsync(await owner.GetAsync($"/api/v1/organizations/{org}/workspaces")))[0].GetProperty("id").GetGuid();
        foreach (var userId in others)
        {
            AssertStatus(HttpStatusCode.OK, await owner.PostAsync($"/api/v1/organizations/{org}/workspaces/{ws}/members", new { userId }));
        }

        var made = await owner.PostAsync($"/api/v1/organizations/{org}/workspaces/{ws}/channels", new { name = "operations", visibility = "private", userIds = others });
        AssertStatus(HttpStatusCode.Created, made);
        return (await JsonAsync(made)).GetProperty("channel").GetProperty("id").GetGuid();
    }

    private static async Task<(Guid Id, string Url)> CreateAsync(ApiSession manager, string addresses, string name)
    {
        var made = await manager.PostAsync(addresses, new { name });
        AssertStatus(HttpStatusCode.Created, made, await made.Content.ReadAsStringAsync(Ct));
        var json = await JsonAsync(made);
        return (json.GetProperty("address").GetProperty("id").GetGuid(), json.GetProperty("url").GetString()!);
    }

    private static async Task<int> UnreadAsync(ApiSession session) =>
        (await JsonAsync(await session.GetAsync("/api/v1/conversations"))).EnumerateArray().Single().GetProperty("unreadCount").GetInt32();

    private static async Task<List<JsonElement>> MessagesAsync(ApiSession session, Guid channel) =>
        (await JsonAsync(await session.GetAsync($"/api/v1/conversations/{channel}/history"))).GetProperty("items").EnumerateArray()
            .Where(i => i.GetProperty("kind").GetString() == "message").ToList();

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string url, string body, string? type)
    {
        using var content = new ByteArrayContent(Encoding.UTF8.GetBytes(body));
        content.Headers.ContentType = type is null ? null : MediaTypeHeaderValue.Parse(type);
        return await client.PostAsync(new Uri(url.Replace("https://chat.test", string.Empty, StringComparison.Ordinal), UriKind.Relative), content, Ct);
    }

    private static async Task PostAsync(HttpClient client, string url, string body, string? type)
    {
        using var response = await SendAsync(client, url, body, type);
        AssertStatus(HttpStatusCode.NoContent, response, await response.Content.ReadAsStringAsync(Ct));
    }

    private static async Task<(HttpStatusCode Status, string? Code)> RefusedAsync(HttpClient client, string url, string body, string? type)
    {
        using var response = await SendAsync(client, url, body, type);
        return (response.StatusCode, await ErrorCodeAsync(response));
    }
}
