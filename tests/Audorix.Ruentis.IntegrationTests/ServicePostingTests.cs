using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Audorix.Ruentis.Infrastructure.Persistence;
using Audorix.Ruentis.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Audorix.Ruentis.IntegrationTests.Support.ApiSession;
using static Audorix.Ruentis.IntegrationTests.Support.TestUsers;

namespace Audorix.Ruentis.IntegrationTests;

/// <summary>Phase 177: service accounts that may post to chosen channels.</summary>
public sealed class ServicePostingTests
{
    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_service_account_posts_only_in_the_chosen_channels(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        var org = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));
        var ws = await WorkspaceAsync(ana, org, benId);
        var sales = await ChannelAsync(ana, org, ws, "sales", benId);
        var stock = await ChannelAsync(ana, org, ws, "stock");
        var secret = await ChannelAsync(ana, org, ws, "secret");
        var accounts = $"/api/v1/organizations/{org}/service-accounts";

        // Only administrators, and only channels they manage; without any right it would be useless.
        AssertStatus(HttpStatusCode.Forbidden, await ben.GetAsync(accounts + "/channels"));
        var choosable = (await JsonAsync(await ana.GetAsync(accounts + "/channels"))).EnumerateArray().Select(c => c.GetProperty("name").GetString()).ToList();
        Assert.Superset(new HashSet<string?> { "sales", "secret", "stock" }, choosable.ToHashSet());
        AssertStatus(HttpStatusCode.BadRequest, await ana.PostAsync(accounts, new { name = "Shop", readCases = false }));
        AssertStatus(HttpStatusCode.NotFound, await ana.PostAsync(accounts, new { name = "Shop", channelIds = new[] { Guid.NewGuid() } }));
        Assert.Empty((await JsonAsync(await ana.GetAsync(accounts))).EnumerateArray());

        var (id, key) = await CreateAsync(ana, accounts, new { name = "Shop", readCases = false, channelIds = new[] { sales, stock } });
        using var shop = WithKey(api, key);
        Assert.Equal([(sales, "sales"), (stock, "stock")], await ChannelsAsync(shop));
        AssertStatus(HttpStatusCode.Forbidden, await shop.GetAsync(new Uri("/api/v1/integration/cases", UriKind.Relative), Ct));

        var (status, first) = await PostAsync(shop, sales, "New order @everyone", "order-1");
        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.OK), (status, (await PostAsync(shop, sales, "New order @everyone", "order-1")).Status));
        Assert.Equal(first.GetProperty("id").GetGuid(), (await PostAsync(shop, sales, "New order @everyone", "order-1")).Body.GetProperty("id").GetGuid());
        Assert.Equal((HttpStatusCode.Conflict, "idempotency_conflict"), await RefusedAsync(shop, sales, "Another text", "order-1"));
        Assert.Equal(HttpStatusCode.Created, (await PostAsync(shop, sales, "Second", null)).Status);
        Assert.Equal(HttpStatusCode.Created, (await PostAsync(shop, sales, "Second", null)).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await RefusedAsync(shop, sales, " ", null)).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await RefusedAsync(shop, sales, "Text", new string('x', 65))).Status);

        // A channel that was not chosen answers like one that does not exist.
        Assert.Equal((HttpStatusCode.NotFound, "channel_not_found"), await RefusedAsync(shop, secret, "Hello", null));
        Assert.Equal((HttpStatusCode.NotFound, "channel_not_found"), await RefusedAsync(shop, Guid.NewGuid(), "Hello", null));

        // People see the name and the mark, and it is no member of the channel.
        var shown = await MessagesAsync(ben, sales);
        Assert.Equal(["New order @everyone", "Second", "Second"], shown.Select(m => m.GetProperty("body").GetString()));
        Assert.All(shown, m => Assert.Equal(("Shop", true), (m.GetProperty("actor").GetProperty("displayName").GetString(), m.GetProperty("automated").GetBoolean())));
        var members = (await JsonAsync(await ana.GetAsync($"/api/v1/channels/{sales}"))).GetProperty("members").EnumerateArray().ToList();
        Assert.DoesNotContain(members, m => m.GetProperty("user").GetProperty("displayName").GetString() == "Shop");

        // The key opens nothing that needs a person.
        AssertStatus(HttpStatusCode.Unauthorized, await shop.GetAsync(new Uri($"/api/v1/conversations/{sales}/history", UriKind.Relative), Ct));
        AssertStatus(HttpStatusCode.Unauthorized, await ana.GetAsync("/api/v1/integration/channels"));

        // Channels can be changed; an archived one refuses and leaves the list.
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"{accounts}/{id}/channels", new { channelIds = new[] { stock, secret } }));
        Assert.Equal(HttpStatusCode.NotFound, (await RefusedAsync(shop, sales, "Hello", null)).Status);
        Assert.Equal(HttpStatusCode.Created, (await PostAsync(shop, secret, "Hello", null)).Status);
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/channels/{stock}/archived", new { archived = true }));
        Assert.Equal(HttpStatusCode.Conflict, (await RefusedAsync(shop, stock, "Hello", null)).Status);
        Assert.Equal([(secret, "secret")], await ChannelsAsync(shop));
        // It stays chosen, but cannot be chosen anew.
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"{accounts}/{id}/channels", new { channelIds = new[] { stock } }));
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"{accounts}/{id}/channels", new { channelIds = Array.Empty<Guid>() }));
        AssertStatus(HttpStatusCode.Conflict, await ana.SendAsync(HttpMethod.Put, $"{accounts}/{id}/channels", new { channelIds = new[] { stock } }));
        Assert.Empty(await ChannelsAsync(shop));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Managers_of_a_channel_can_stop_an_account_and_its_messages_outlive_it(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        var org = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));
        var ws = await WorkspaceAsync(ana, org, benId);
        var sales = await ChannelAsync(ana, org, ws, "sales", benId);
        var stock = await ChannelAsync(ana, org, ws, "stock");
        var accounts = $"/api/v1/organizations/{org}/service-accounts";
        var (id, key) = await CreateAsync(ana, accounts, new { name = "Shop", channelIds = new[] { sales, stock } });
        using var shop = WithKey(api, key);
        Assert.Equal(HttpStatusCode.Created, (await PostAsync(shop, sales, "Order 1", null)).Status);
        AssertStatus(HttpStatusCode.OK, await shop.GetAsync(new Uri("/api/v1/integration/cases", UriKind.Relative), Ct));

        // Ben sees the accounts of the channel only once he manages it, and stops it in this channel only.
        var here = $"/api/v1/channels/{sales}/service-accounts";
        AssertStatus(HttpStatusCode.Forbidden, await ben.GetAsync(here));
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/channels/{sales}/members/{benId}", new { manager = true }));
        Assert.Equal("Shop", (await JsonAsync(await ben.GetAsync(here))).EnumerateArray().Single().GetProperty("name").GetString());
        AssertStatus(HttpStatusCode.NoContent, await ben.SendAsync(HttpMethod.Delete, $"{here}/{id}"));
        AssertStatus(HttpStatusCode.NotFound, await ben.SendAsync(HttpMethod.Delete, $"{here}/{id}"));
        Assert.Equal(HttpStatusCode.NotFound, (await RefusedAsync(shop, sales, "Order 2", null)).Status);
        Assert.Equal(HttpStatusCode.Created, (await PostAsync(shop, stock, "Order 2", null)).Status);

        // Removing the account ends its key; the messages keep their name.
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"{accounts}/{id}"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefusedAsync(shop, stock, "Order 3", null)).Status);
        Assert.Empty((await JsonAsync(await ana.GetAsync(accounts))).EnumerateArray());
        Assert.Equal("Shop", (await MessagesAsync(ben, sales)).Single().GetProperty("actor").GetProperty("displayName").GetString());

        // Erasing the organization takes the account its messages came from with it.
        await using var scope = api.Services.CreateAsyncScope();
        var data = scope.ServiceProvider.GetRequiredService<RuentisDbContext>();
        var kept = await data.ServiceAccounts.AsNoTracking().SingleAsync(Ct);
        Assert.Null(kept.KeyHash);
        Assert.Empty(await data.ServiceAccountChannels.AsNoTracking().ToListAsync(Ct));
        var name = (await JsonAsync(await ana.GetAsync($"/api/v1/organizations/{org}"))).GetProperty("name").GetString();
        AssertStatus(HttpStatusCode.NoContent, await ana.PostAsync($"/api/v1/organizations/{org}/delete", new { confirmName = name }));
        Assert.False(await data.Users.AnyAsync(u => u.Id == kept.SenderUserId, Ct));
        Assert.False(await data.ServiceAccounts.AnyAsync(Ct));
    }

    [Fact]
    public async Task Messages_per_minute_are_limited_for_each_account()
    {
        await using var db = new SqliteTestDatabase();
        await using var api = await StartAsync(db, new Dictionary<string, string?> { ["Integrations:IncomingMessagesPerMinute"] = "2" });
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        using var _1 = ana;
        var org = await CreateOrganizationAsync(ana);
        var channel = await ChannelAsync(ana, org, await WorkspaceAsync(ana, org), "sales");
        var accounts = $"/api/v1/organizations/{org}/service-accounts";
        using var one = WithKey(api, (await CreateAsync(ana, accounts, new { name = "One", readCases = false, channelIds = new[] { channel } })).Key);
        using var two = WithKey(api, (await CreateAsync(ana, accounts, new { name = "Two", readCases = false, channelIds = new[] { channel } })).Key);
        Assert.Equal(HttpStatusCode.Created, (await PostAsync(one, channel, "1", null)).Status);
        Assert.Equal(HttpStatusCode.Created, (await PostAsync(one, channel, "2", null)).Status);
        Assert.Equal((HttpStatusCode.TooManyRequests, "too_many_requests"), await RefusedAsync(one, channel, "3", null));
        Assert.Equal(HttpStatusCode.Created, (await PostAsync(two, channel, "1", null)).Status);
    }

    private static HttpClient WithKey(RuentisApiFactory api, string key)
    {
        var client = api.CreateHttpsClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return client;
    }

    private static async Task<Guid> WorkspaceAsync(ApiSession owner, Guid org, params Guid[] others)
    {
        var ws = (await JsonAsync(await owner.GetAsync($"/api/v1/organizations/{org}/workspaces")))[0].GetProperty("id").GetGuid();
        foreach (var userId in others)
        {
            AssertStatus(HttpStatusCode.OK, await owner.PostAsync($"/api/v1/organizations/{org}/workspaces/{ws}/members", new { userId }));
        }

        return ws;
    }

    private static async Task<Guid> ChannelAsync(ApiSession owner, Guid org, Guid ws, string name, params Guid[] userIds)
    {
        var made = await owner.PostAsync($"/api/v1/organizations/{org}/workspaces/{ws}/channels", new { name, visibility = "private", userIds });
        AssertStatus(HttpStatusCode.Created, made);
        return (await JsonAsync(made)).GetProperty("channel").GetProperty("id").GetGuid();
    }

    private static async Task<(Guid Id, string Key)> CreateAsync(ApiSession owner, string accounts, object request)
    {
        var made = await owner.PostAsync(accounts, request);
        AssertStatus(HttpStatusCode.OK, made, await made.Content.ReadAsStringAsync(Ct));
        var json = await JsonAsync(made);
        return (json.GetProperty("account").GetProperty("id").GetGuid(), json.GetProperty("key").GetString()!);
    }

    private static async Task<List<(Guid, string?)>> ChannelsAsync(HttpClient account) =>
        (await JsonAsync(await account.GetAsync(new Uri("/api/v1/integration/channels", UriKind.Relative), Ct))).EnumerateArray()
            .Select(c => (c.GetProperty("id").GetGuid(), c.GetProperty("name").GetString())).ToList();

    private static async Task<List<JsonElement>> MessagesAsync(ApiSession session, Guid channel) =>
        (await JsonAsync(await session.GetAsync($"/api/v1/conversations/{channel}/history"))).GetProperty("items").EnumerateArray()
            .Where(i => i.GetProperty("kind").GetString() == "message").ToList();

    private static async Task<(HttpStatusCode Status, JsonElement Body)> PostAsync(HttpClient account, Guid channel, string text, string? clientMessageId)
    {
        var response = await account.PostAsJsonAsync($"/api/v1/integration/channels/{channel}/messages", new { text, clientMessageId }, Ct);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return (response.StatusCode, await JsonAsync(response));
    }

    private static async Task<(HttpStatusCode Status, string? Code)> RefusedAsync(HttpClient account, Guid channel, string text, string? clientMessageId)
    {
        var response = await account.PostAsJsonAsync($"/api/v1/integration/channels/{channel}/messages", new { text, clientMessageId }, Ct);
        Assert.False(response.IsSuccessStatusCode);
        return (response.StatusCode, response.StatusCode == HttpStatusCode.Unauthorized ? null : await ErrorCodeAsync(response));
    }
}
