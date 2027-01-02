using Audorix.Ruentis.Application.Administration;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.Integrations;
using Audorix.Ruentis.Application.Widgets;
using Audorix.Ruentis.Application.Organizations;
using Audorix.Ruentis.Domain.Ai;
using Audorix.Ruentis.Domain.Organizations;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Application.Ai;

/// <summary>A source without its text.</summary>
/// <param name="InUse">False for a page that is gone or could not be read for too long.</param>
public sealed record KnowledgeItem(
    Guid Id, KnowledgeKind Kind, string Title, string? Address, string? FileName, bool InUse, Guid ApprovedByUserId, long ApprovedAtTicks, long ChangedAtTicks,
    long? CheckedAtTicks, string? ErrorCode);

/// <param name="Error">Null when the page was read; otherwise a <see cref="KnowledgeErrors"/> code.</param>
public sealed record KnowledgePage(string? Title, string Text, string? Error = null);

public static class KnowledgeErrors
{
    /// <summary>The website says the page does not exist (any more).</summary>
    public const string Gone = "knowledge_page_gone";
    public const string Refused = "knowledge_page_refused";
    public const string Unreachable = "knowledge_page_unreachable";
    public const string NotAllowed = "knowledge_page_not_allowed";
    public const string NoText = "knowledge_page_no_text";
    public const string TooLong = "knowledge_too_long";
}

/// <summary>Reads a public web page as plain text, without signing in and without running its scripts.</summary>
public interface IKnowledgePageReader
{
    Task<KnowledgePage> ReadAsync(Uri address, CancellationToken cancellationToken);
}

public interface IKnowledgeStore
{
    /// <summary>By title, without the texts.</summary>
    Task<IReadOnlyList<KnowledgeItem>> ListAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>What answers may use now, with the texts, one after the other. Not tracked.</summary>
    IAsyncEnumerable<KnowledgeSource> ReadApprovedAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>The characters of all texts that answers may use now.</summary>
    Task<long> MeasureApprovedAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>Answers of earlier test runs that name this source (Phase 99), and those that wait for a person in the team (Phase 101).</summary>
    Task EraseAnswersAsync(Guid organizationId, Guid sourceId, CancellationToken cancellationToken);

    Task<int> CountAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<bool> HasAddressAsync(Guid organizationId, string address, CancellationToken cancellationToken);

    /// <summary>Tracked; null when it was withdrawn or belongs to another organization.</summary>
    Task<KnowledgeSource?> FindAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    /// <summary>A page that is due, not tracked. Its next check is moved to <paramref name="againTicks"/>, so that no other instance reads it too.</summary>
    Task<KnowledgeSource?> ClaimDuePageAsync(long nowTicks, long againTicks, CancellationToken cancellationToken);

    /// <summary>The page was read. Nothing happens when it was withdrawn in the meantime.</summary>
    Task SavePageAsync(Guid id, string text, long changedAtTicks, long checkedAtTicks, long nextCheckTicks, CancellationToken cancellationToken);

    /// <summary>The page could not be read.</summary>
    /// <param name="eraseText">From now on no answer uses it.</param>
    Task SavePageErrorAsync(Guid id, string errorCode, bool eraseText, long nowTicks, long nextCheckTicks, CancellationToken cancellationToken);

    void Add(KnowledgeSource source);

    void Remove(KnowledgeSource source);

    Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Approved knowledge (Phase 98, ADR-089): the questions, pages and documents that AI answers may be based on. Owners and
/// administrators choose them. Everything that answers reads them here, each time anew, with <see cref="ListApprovedAsync"/>
/// and <see cref="FindApprovedAsync"/>: what was withdrawn is then no longer there.
/// </summary>
public sealed class KnowledgeService(
    IKnowledgeStore store, IKnowledgePageReader pages, OrganizationService organizations, AuditService audit, IRateCounter limiter,
    IOptions<IntegrationSettings> settings, TimeProvider time)
{
    public const int MaxFileBytes = 5 * 1024 * 1024;
    private const int PagesPerMinute = 20;

    private static readonly TimeSpan CheckEvery = TimeSpan.FromDays(1);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromHours(1);

    /// <summary>How long a page that cannot be read is still used with the text it had.</summary>
    private static readonly TimeSpan KeepUnread = TimeSpan.FromDays(7);

    // ---- For answers ---

    /// <summary>What answers may be based on at this moment, without the texts.</summary>
    public async Task<IReadOnlyList<KnowledgeItem>> ListApprovedAsync(Guid organizationId, CancellationToken cancellationToken) =>
        (await store.ListAsync(organizationId, cancellationToken).ConfigureAwait(false)).Where(s => s.InUse).ToList();

    /// <summary>Null when it may not be used, or not any more.</summary>
    public async Task<KnowledgeSource?> FindApprovedAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        await store.FindAsync(organizationId, id, cancellationToken).ConfigureAwait(false) is { Text.Length: > 0 } source ? source : null;

    /// <summary>With the texts, for an answer that is made now. Keep none of them.</summary>
    public IAsyncEnumerable<KnowledgeSource> ReadApprovedAsync(Guid organizationId, CancellationToken cancellationToken) => store.ReadApprovedAsync(organizationId, cancellationToken);

    public Task<long> MeasureApprovedAsync(Guid organizationId, CancellationToken cancellationToken) => store.MeasureApprovedAsync(organizationId, cancellationToken);

    // ---- Owners and administrators ---

    public async Task<IReadOnlyList<KnowledgeItem>> ListAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        await RequireAdministratorAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        return await store.ListAsync(organizationId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<KnowledgeSource> GetAsync(Guid userId, Guid organizationId, Guid id, CancellationToken cancellationToken)
    {
        await RequireAdministratorAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        return await store.FindAsync(organizationId, id, cancellationToken).ConfigureAwait(false) ?? throw new ResourceNotFoundException("knowledge_not_found");
    }

    public async Task<KnowledgeSource> AddQuestionAsync(Guid userId, Guid organizationId, string? question, string? answer, CancellationToken cancellationToken)
    {
        await RequireRoomAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        return await AddAsync(KnowledgeSource.Question(Guid.CreateVersion7(now), organizationId, question, answer, userId, now), userId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads the page at once, so that a wrong address is noticed now.</summary>
    public async Task<KnowledgeSource> AddPageAsync(Guid userId, Guid organizationId, string? address, string? title, CancellationToken cancellationToken)
    {
        await RequireRoomAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var uri = ParseAddress(address);
        if (await store.HasAddressAsync(organizationId, uri.AbsoluteUri, cancellationToken).ConfigureAwait(false))
        {
            throw new ConflictException("knowledge_page_exists");
        }

        var page = await ReadAsync(organizationId, uri, cancellationToken).ConfigureAwait(false);
        if (page.Error is { } error)
        {
            throw new RequestValidationException("address", error);
        }

        var name = string.IsNullOrWhiteSpace(title) ? Shorten(page.Title is { Length: > 0 } own ? own : uri.Host + uri.AbsolutePath, KnowledgeSource.TitleMaxLength) : title;
        var now = time.GetUtcNow();
        return await AddAsync(KnowledgeSource.Page(Guid.CreateVersion7(now), organizationId, name, uri.AbsoluteUri, page.Text, userId, now, now + CheckEvery), userId, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Only the text is kept, not the file.</summary>
    public async Task<KnowledgeSource> AddDocumentAsync(Guid userId, Guid organizationId, string fileName, Stream content, CancellationToken cancellationToken)
    {
        await RequireRoomAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var (name, text) = await ReadFileAsync(fileName, content, cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        return await AddAsync(KnowledgeSource.Document(Guid.CreateVersion7(now), organizationId, Path.GetFileNameWithoutExtension(name), name, text, userId, now), userId, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<KnowledgeSource> ChangeAsync(Guid userId, Guid organizationId, Guid id, string? title, string? answer, CancellationToken cancellationToken)
    {
        var source = await GetAsync(userId, organizationId, id, cancellationToken).ConfigureAwait(false);
        source.Change(title, answer, userId, time.GetUtcNow());
        return await ChangedAsync(source, userId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<KnowledgeSource> ReplaceDocumentAsync(Guid userId, Guid organizationId, Guid id, string fileName, Stream content, CancellationToken cancellationToken)
    {
        var source = await GetAsync(userId, organizationId, id, cancellationToken).ConfigureAwait(false);
        var (name, text) = await ReadFileAsync(fileName, content, cancellationToken).ConfigureAwait(false);
        source.ReplaceFile(name, text, userId, time.GetUtcNow());
        return await ChangedAsync(source, userId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads a page again now. What went wrong is then in the source.</summary>
    public async Task CheckNowAsync(Guid userId, Guid organizationId, Guid id, CancellationToken cancellationToken)
    {
        var source = await GetAsync(userId, organizationId, id, cancellationToken).ConfigureAwait(false);
        if (source.Kind == KnowledgeKind.Page)
        {
            await SavePageAsync(source, await ReadAsync(organizationId, new Uri(source.Address!), cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Deletes it with its text. Every later answer is made without it.</summary>
    public async Task WithdrawAsync(Guid userId, Guid organizationId, Guid id, CancellationToken cancellationToken)
    {
        var source = await GetAsync(userId, organizationId, id, cancellationToken).ConfigureAwait(false);
        store.Remove(source);
        if (await store.TrySaveChangesAsync(cancellationToken).ConfigureAwait(false)) // Otherwise somebody else just did it.
        {
            await store.EraseAnswersAsync(organizationId, id, cancellationToken).ConfigureAwait(false);
            await RecordAsync(AuditActions.KnowledgeWithdrawn, userId, source, cancellationToken).ConfigureAwait(false);
        }
    }

    // ---- In the background ---

    /// <summary>Reads one page that is due. False when there is none.</summary>
    public async Task<bool> CheckNextAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (await store.ClaimDuePageAsync(now.UtcTicks, (now + RetryAfter).UtcTicks, cancellationToken).ConfigureAwait(false) is not { } source)
        {
            return false;
        }

        await SavePageAsync(source, await pages.ReadAsync(new Uri(source.Address!), cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        return true;
    }

    private async Task SavePageAsync(KnowledgeSource source, KnowledgePage page, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (page.Error is null)
        {
            await store.SavePageAsync(source.Id, page.Text, page.Text == source.Text ? source.ChangedAtTicks : now.UtcTicks, now.UtcTicks, (now + CheckEvery).UtcTicks, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        // A website may be down for a while. A page that is gone, or says something else entirely, was taken back by its owner.
        var erase = page.Error is KnowledgeErrors.Gone or KnowledgeErrors.NoText or KnowledgeErrors.TooLong || source.CheckedAtTicks < (now - KeepUnread).UtcTicks;
        await store.SavePageErrorAsync(source.Id, page.Error, erase, now.UtcTicks, (now + (erase ? CheckEvery : RetryAfter)).UtcTicks, cancellationToken).ConfigureAwait(false);
    }

    // ---- Helpers ---

    private async Task<KnowledgePage> ReadAsync(Guid organizationId, Uri address, CancellationToken cancellationToken) =>
        limiter.TryAcquire($"knowledge:{organizationId}", PagesPerMinute, TimeSpan.FromMinutes(1))
            ? await pages.ReadAsync(address, cancellationToken).ConfigureAwait(false)
            : throw new TooManyRequestsException();

    private Uri ParseAddress(string? address)
    {
        if (!Uri.TryCreate(address?.Trim(), UriKind.Absolute, out var uri) || uri.UserInfo.Length > 0
            || (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && settings.Value.AllowPrivateNetworks)))
        {
            throw new RequestValidationException("address", "knowledge_address_invalid");
        }

        uri = new Uri(uri.GetComponents(UriComponents.HttpRequestUrl, UriFormat.UriEscaped)); // Without "#…", which never reaches the website.
        return uri.AbsoluteUri.Length <= KnowledgeSource.AddressMaxLength ? uri : throw new RequestValidationException("address", "knowledge_address_invalid");
    }

    private static async Task<(string Name, string Text)> ReadFileAsync(string fileName, Stream content, CancellationToken cancellationToken)
    {
        var name = KnowledgeSource.Clean(Path.GetFileName(fileName.Replace('\\', '/')));
        if (name.Length > KnowledgeSource.FileNameMaxLength)
        {
            name = name[^KnowledgeSource.FileNameMaxLength..]; // The end has the kind of file.
        }

        using var file = new MemoryStream();
        var buffer = new byte[64 * 1024];
        int read;
        while ((read = await content.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (file.Length + read > MaxFileBytes)
            {
                throw new PayloadTooLargeException("knowledge_file_too_large");
            }

            file.Write(buffer, 0, read);
        }

        return (name, KnowledgeFile.Read(name, file));
    }

    private static string Shorten(string text, int length) => text.Length <= length ? text : text[..(length - 1)] + "…";

    private async Task<KnowledgeSource> AddAsync(KnowledgeSource source, Guid userId, CancellationToken cancellationToken)
    {
        store.Add(source);
        if (!await store.TrySaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new ConflictException("knowledge_page_exists"); // Somebody added the same address just now.
        }

        await RecordAsync(AuditActions.KnowledgeAdded, userId, source, cancellationToken).ConfigureAwait(false);
        return source;
    }

    private async Task<KnowledgeSource> ChangedAsync(KnowledgeSource source, Guid userId, CancellationToken cancellationToken)
    {
        if (!await store.TrySaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new ResourceNotFoundException("knowledge_not_found"); // Withdrawn just now.
        }

        await RecordAsync(AuditActions.KnowledgeChanged, userId, source, cancellationToken).ConfigureAwait(false);
        return source;
    }

    private async Task RequireRoomAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        await RequireAdministratorAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        if (await store.CountAsync(organizationId, cancellationToken).ConfigureAwait(false) >= KnowledgeSource.MaxPerOrganization)
        {
            throw new ConflictException("knowledge_limit");
        }
    }

    internal async Task RequireAdministratorAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        var (_, membership) = await organizations.RequireMembershipAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        await organizations.RequirePermissionAsync(userId, organizationId, membership, "organization.manage", OrganizationPermission.Manage, cancellationToken).ConfigureAwait(false);
    }

    private Task RecordAsync(string action, Guid userId, KnowledgeSource source, CancellationToken cancellationToken) =>
        audit.RecordAsync(action, userId, "organization", source.OrganizationId.ToString(), new Dictionary<string, object?>
        {
            ["kind"] = source.Kind.ToString().ToLowerInvariant(),
            ["title"] = source.Title,
            ["address"] = source.Address,
            ["file"] = source.FileName,
        }, cancellationToken: cancellationToken);
}
