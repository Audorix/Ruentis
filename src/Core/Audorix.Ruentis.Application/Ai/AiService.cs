using Audorix.Ruentis.Application.Abstractions;
using Audorix.Ruentis.Application.Administration;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.Email;
using Audorix.Ruentis.Application.Identity;
using Audorix.Ruentis.Application.Integrations;
using Audorix.Ruentis.Application.Organizations;
using Audorix.Ruentis.Domain.Ai;
using Audorix.Ruentis.Domain.Organizations;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Application.Ai;

/// <param name="CanChange">Only owners decide about AI.</param>
/// <param name="Shared">The installation's provider when it is offered.</param>
public sealed record AiCapabilityView(AiCapability Capability, bool CanChange, AiSetting? Setting, AiTextProvider? Shared, IReadOnlyList<AiUsage> Usage, int Month);

/// <param name="Reason">Why it is not available, as an error code.</param>
/// <param name="Provider">Who receives the text.</param>
public sealed record AiAvailability(string? Reason, AiTextProvider? Provider);

/// <summary>
/// Which AI provider may be used for what, and how much (Phase 88, ADR-052). For organizations AI is
/// off until an owner switches it on. There is no way to another provider when one fails: text only
/// goes where the organization decided.
/// </summary>
public sealed class AiService(
    IAiStore store,
    IAiTextClient client,
    IAiSpeechClient speech,
    IAiConversationClient conversations,
    IAiEmbeddingClient embeddings,
    IAiJobStore jobs,
    IInstallationAi installation,
    IAiKeyProtector keys,
    OrganizationService organizations,
    IEmailSender emails,
    AccountEmailComposer composer,
    AuditService audit,
    IOptionsSnapshot<AiSettings> settings,
    IOptions<IntegrationSettings> network,
    IOptions<PublicUrlSettings> urls,
    TimeProvider time)
{
    public const string AnthropicEndpoint = "https://api.anthropic.com";
    private const int MonthsShown = 6;

    /// <summary>Room for an answer. Claude models also think within it.</summary>
    private const int OutputTokens = 4000;
    private const int ClaudeOutputTokens = 16_000;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    /// <summary>A long answer to a long conversation takes minutes.</summary>
    private static readonly TimeSpan AssistantTimeout = TimeSpan.FromMinutes(4);

    /// <summary>Servers of your own can be slow; nobody waits for this with an open request.</summary>
    public static readonly TimeSpan SpeechTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan SpeechTestTimeout = TimeSpan.FromSeconds(45);

    // ---- Settings of an organization ---

    public async Task<AiCapabilityView> GetAsync(Guid userId, Guid organizationId, AiCapability capability, CancellationToken cancellationToken)
    {
        var (_, membership) = await organizations.RequireMembershipAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        await organizations.RequirePermissionAsync(userId, organizationId, membership, "organization.manage", OrganizationPermission.Manage, cancellationToken).ConfigureAwait(false);
        return new AiCapabilityView(capability, membership.Role == OrganizationRole.Owner,
            await store.FindSettingAsync(organizationId, capability, cancellationToken).ConfigureAwait(false), Offered(capability),
            await store.ListUsageAsync(organizationId, capability, MonthsShown, cancellationToken).ConfigureAwait(false), AiUsage.MonthOf(time.GetUtcNow()));
    }

    /// <summary>
    /// The organization's own provider. It gets something small to do before it is saved. Without a key the saved one is used, but only
    /// for the same provider at the same address.
    /// </summary>
    public async Task UseOwnAsync(Guid userId, Guid organizationId, AiCapability capability, string? provider, string? endpoint, string? model, string? key, long limit, CancellationToken cancellationToken)
    {
        await RequireOwnerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        RequireLimit(capability, limit);

        // Claude takes no audio and has no embeddings.
        if (provider != AiProviderKinds.OpenAiCompatible && (provider != AiProviderKinds.Anthropic || capability is AiCapability.Speech or AiCapability.Embeddings))
        {
            throw new RequestValidationException("provider", "ai_provider_invalid");
        }

        var address = ReadAddress(string.IsNullOrWhiteSpace(endpoint) && provider == AiProviderKinds.Anthropic ? AnthropicEndpoint : endpoint);
        var name = model?.Trim();
        if (name is not { Length: > 0 and <= AiSetting.ModelMaxLength } || name.Any(char.IsControl))
        {
            throw new RequestValidationException("model", "ai_model_required");
        }

        var setting = await store.FindSettingAsync(organizationId, capability, cancellationToken).ConfigureAwait(false);
        var secret = key?.Trim();
        if (string.IsNullOrEmpty(secret))
        {
            secret = setting?.ProtectedKey is { } saved && setting.Provider == provider && setting.Endpoint == address.AbsoluteUri ? keys.Unprotect(saved) : null;
        }

        // Self-hosted servers often have no key.
        if ((secret is null && provider == AiProviderKinds.Anthropic) || secret is { Length: > AiSetting.KeyMaxLength } || secret?.Any(char.IsControl) == true)
        {
            throw new RequestValidationException("key", "ai_key_required");
        }

        var month = AiUsage.MonthOf(time.GetUtcNow());
        try
        {
            var candidate = Create(capability, provider, address, name, secret, chosenByOrganization: true);
            var (input, output) = await TryAsync(capability, candidate with { Timeout = capability == AiCapability.Speech ? SpeechTestTimeout : Timeout }, cancellationToken).ConfigureAwait(false);
            await store.SettleAsync(organizationId, capability, month, 0, input, output, cancellationToken).ConfigureAwait(false);
        }
        catch (AiException ex)
        {
            await store.SettleAsync(organizationId, capability, month, 0, ex.InputTokens, ex.OutputTokens, cancellationToken).ConfigureAwait(false);
            throw Failed(ex);
        }

        await SaveAsync(userId, organizationId, capability, setting, s => s.UseOwn(provider, address.AbsoluteUri, name, secret is null ? null : keys.Protect(secret), limit),
            new() { ["source"] = "own", ["provider"] = provider, ["host"] = address.Host, ["model"] = name, ["limit"] = limit, ["newKey"] = !string.IsNullOrWhiteSpace(key) }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Asks a provider for something small, and says what it cost.</summary>
    private async Task<(long Input, long Output)> TryAsync(AiCapability capability, AiTextProvider provider, CancellationToken cancellationToken)
    {
        switch (capability)
        {
            case AiCapability.Speech:
                await speech.TranscribeAsync(provider, new AiAudio(AudioLength.Silence(), "audio/wav", 1), cancellationToken).ConfigureAwait(false);
                return (1, 0);
            case AiCapability.Assistants:
                var reply = await conversations.AskAsync(provider, AiConversation.Probe, cancellationToken).ConfigureAwait(false);
                return (reply.InputTokens, reply.OutputTokens);
            case AiCapability.Embeddings:
                return ((await embeddings.EmbedAsync(provider, ["Hello"], cancellationToken).ConfigureAwait(false)).InputTokens, 0);
            default:
                var answer = await client.CompleteAsync(provider, Translation.MessageTranslationService.Instructions("es"), "Hello", cancellationToken).ConfigureAwait(false);
                return (answer.InputTokens, answer.OutputTokens);
        }
    }

    public async Task UseSharedAsync(Guid userId, Guid organizationId, AiCapability capability, long limit, CancellationToken cancellationToken)
    {
        await RequireOwnerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        RequireLimit(capability, limit);
        if (Offered(capability) is null)
        {
            throw new RequestValidationException("source", "ai_not_offered");
        }

        await SaveAsync(userId, organizationId, capability, await store.FindSettingAsync(organizationId, capability, cancellationToken).ConfigureAwait(false),
            s => s.UseShared(limit), new() { ["source"] = "shared", ["limit"] = limit }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The key goes too, and jobs that wait or run are stopped. Usage stays.</summary>
    public async Task SwitchOffAsync(Guid userId, Guid organizationId, AiCapability capability, CancellationToken cancellationToken)
    {
        await RequireOwnerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        if (await store.FindSettingAsync(organizationId, capability, cancellationToken).ConfigureAwait(false) is not { } setting)
        {
            return;
        }

        store.Remove(setting);
        await SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // A job that was added in this moment finds no setting when it starts.
        var stopped = await jobs.CancelAllAsync(organizationId, capability, null, "ai_off", time.GetUtcNow().UtcTicks, CancellationToken.None).ConfigureAwait(false);
        await audit.RecordAsync(AuditActions.AiSwitchedOff, userId, "organization", organizationId.ToString(),
            new Dictionary<string, object?> { ["capability"] = capability.ToString(), ["stoppedJobs"] = stopped }, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Phase 90: support cases translated both ways. Off until an owner has checked the quality and switches it on.</summary>
    public async Task SetSupportCasesAsync(Guid userId, Guid organizationId, bool enabled, CancellationToken cancellationToken)
    {
        await RequireOwnerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var setting = await store.FindSettingAsync(organizationId, AiCapability.Translation, cancellationToken).ConfigureAwait(false) ?? throw new ConflictException("ai_off");
        if (setting.SupportCases == enabled)
        {
            return;
        }

        setting.TranslateSupportCases(enabled);
        await SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync(AuditActions.AiSet, userId, "organization", organizationId.ToString(),
            new Dictionary<string, object?> { ["capability"] = AiCapability.Translation.ToString(), ["supportCases"] = enabled }, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Phase 92: members may have voice notes turned into text. Off until an owner allows it; what has been written down stays.</summary>
    public async Task SetVoiceNotesAsync(Guid userId, Guid organizationId, bool allowed, CancellationToken cancellationToken)
    {
        await RequireOwnerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var setting = await store.FindSettingAsync(organizationId, AiCapability.Speech, cancellationToken).ConfigureAwait(false) ?? throw new ConflictException("ai_off");
        if (setting.VoiceNotes == allowed)
        {
            return;
        }

        setting.AllowVoiceNotes(allowed);
        await SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        var stopped = allowed ? 0
            : await jobs.CancelAllAsync(organizationId, AiCapability.Speech, AiJobKind.VoiceNote, "ai_off", time.GetUtcNow().UtcTicks, CancellationToken.None).ConfigureAwait(false);
        await audit.RecordAsync(AuditActions.AiSet, userId, "organization", organizationId.ToString(),
            new Dictionary<string, object?> { ["capability"] = AiCapability.Speech.ToString(), ["voiceNotes"] = allowed, ["stoppedJobs"] = stopped }, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Phase 93: members may have long recordings and videos turned into text. Like voice notes, a decision of its own.</summary>
    public async Task SetRecordingsAsync(Guid userId, Guid organizationId, bool allowed, CancellationToken cancellationToken)
    {
        await RequireOwnerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var setting = await store.FindSettingAsync(organizationId, AiCapability.Speech, cancellationToken).ConfigureAwait(false) ?? throw new ConflictException("ai_off");
        if (setting.Recordings == allowed)
        {
            return;
        }

        setting.AllowRecordings(allowed);
        await SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        var stopped = allowed ? 0
            : await jobs.CancelAllAsync(organizationId, AiCapability.Speech, AiJobKind.Recording, "ai_off", time.GetUtcNow().UtcTicks, CancellationToken.None).ConfigureAwait(false);
        await audit.RecordAsync(AuditActions.AiSet, userId, "organization", organizationId.ToString(),
            new Dictionary<string, object?> { ["capability"] = AiCapability.Speech.ToString(), ["recordings"] = allowed, ["stoppedJobs"] = stopped }, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Phase 95: people may have meeting notes written from a transcript. The provider for assistants gets the whole transcript.</summary>
    public async Task SetMeetingNotesAsync(Guid userId, Guid organizationId, bool allowed, CancellationToken cancellationToken)
    {
        await RequireOwnerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var setting = await store.FindSettingAsync(organizationId, AiCapability.Assistants, cancellationToken).ConfigureAwait(false) ?? throw new ConflictException("ai_off");
        if (setting.MeetingNotes == allowed)
        {
            return;
        }

        setting.AllowMeetingNotes(allowed);
        await SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        var stopped = allowed ? 0
            : await jobs.CancelAllAsync(organizationId, AiCapability.Assistants, AiJobKind.MeetingNotes, "ai_off", time.GetUtcNow().UtcTicks, CancellationToken.None).ConfigureAwait(false);
        await audit.RecordAsync(AuditActions.AiSet, userId, "organization", organizationId.ToString(),
            new Dictionary<string, object?> { ["capability"] = AiCapability.Assistants.ToString(), ["meetingNotes"] = allowed, ["stoppedJobs"] = stopped }, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Phase 97: people who answer support cases may have texts drafted. The provider for assistants gets the whole case.</summary>
    public async Task SetSupportHelpAsync(Guid userId, Guid organizationId, bool allowed, CancellationToken cancellationToken)
    {
        await RequireOwnerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var setting = await store.FindSettingAsync(organizationId, AiCapability.Assistants, cancellationToken).ConfigureAwait(false) ?? throw new ConflictException("ai_off");
        if (setting.SupportHelp == allowed)
        {
            return;
        }

        setting.AllowSupportHelp(allowed);
        await SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync(AuditActions.AiSet, userId, "organization", organizationId.ToString(),
            new Dictionary<string, object?> { ["capability"] = AiCapability.Assistants.ToString(), ["supportHelp"] = allowed }, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Phase 100: people in support may have topics found for the cases they see. The provider gets the beginning of hundreds of cases.</summary>
    public async Task SetSupportReportsAsync(Guid userId, Guid organizationId, bool allowed, CancellationToken cancellationToken)
    {
        await RequireOwnerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var setting = await store.FindSettingAsync(organizationId, AiCapability.Assistants, cancellationToken).ConfigureAwait(false) ?? throw new ConflictException("ai_off");
        if (setting.SupportReports == allowed)
        {
            return;
        }

        setting.AllowSupportReports(allowed);
        await SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        var stopped = allowed ? 0
            : await jobs.CancelAllAsync(organizationId, AiCapability.Assistants, AiJobKind.SupportReport, "ai_off", time.GetUtcNow().UtcTicks, CancellationToken.None).ConfigureAwait(false);
        await audit.RecordAsync(AuditActions.AiSet, userId, "organization", organizationId.ToString(),
            new Dictionary<string, object?> { ["capability"] = AiCapability.Assistants.ToString(), ["supportReports"] = allowed, ["stoppedJobs"] = stopped }, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Phase 101: the AI assistant may work in the website chats it is chosen for. The provider gets what visitors write there.</summary>
    public async Task SetWebsiteAgentAsync(Guid userId, Guid organizationId, bool allowed, CancellationToken cancellationToken)
    {
        await RequireOwnerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var setting = await store.FindSettingAsync(organizationId, AiCapability.Assistants, cancellationToken).ConfigureAwait(false) ?? throw new ConflictException("ai_off");
        if (setting.WebsiteAgent == allowed)
        {
            return;
        }

        setting.AllowWebsiteAgent(allowed);
        await SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync(AuditActions.AiSet, userId, "organization", organizationId.ToString(),
            new Dictionary<string, object?> { ["capability"] = AiCapability.Assistants.ToString(), ["websiteAgent"] = allowed }, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    // ---- Use ---

    public async Task<bool> AllowsWebsiteAgentAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await store.FindSettingAsync(organizationId, AiCapability.Assistants, cancellationToken).ConfigureAwait(false) is { WebsiteAgent: true };

    public async Task<bool> AllowsSupportReportsAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await store.FindSettingAsync(organizationId, AiCapability.Assistants, cancellationToken).ConfigureAwait(false) is { SupportReports: true };

    public async Task<bool> AllowsSupportHelpAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await store.FindSettingAsync(organizationId, AiCapability.Assistants, cancellationToken).ConfigureAwait(false) is { SupportHelp: true };

    public async Task<bool> AllowsMeetingNotesAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await store.FindSettingAsync(organizationId, AiCapability.Assistants, cancellationToken).ConfigureAwait(false) is { MeetingNotes: true };

    public async Task<(bool VoiceNotes, bool Recordings)> FindAllowedSpeechAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await store.FindSettingAsync(organizationId, AiCapability.Speech, cancellationToken).ConfigureAwait(false) is { } setting ? (setting.VoiceNotes, setting.Recordings) : default;

    /// <summary>A long recording is not begun when the month has too few minutes left: half a text helps nobody.</summary>
    /// <exception cref="ConflictException"><c>ai_recording_over_limit</c></exception>
    public async Task RequireMinutesAsync(Guid organizationId, double seconds, CancellationToken cancellationToken)
    {
        if (await store.FindSettingAsync(organizationId, AiCapability.Speech, cancellationToken).ConfigureAwait(false) is not { } setting)
        {
            return; // Sending says so.
        }

        var usage = await store.ListUsageAsync(organizationId, AiCapability.Speech, 1, cancellationToken).ConfigureAwait(false);
        var used = usage is [var last] && last.Month == AiUsage.MonthOf(time.GetUtcNow()) ? last.InputTokens + last.OutputTokens : 0;
        if (used + seconds > setting.MonthlyTokenLimit)
        {
            throw new ConflictException(used >= setting.MonthlyTokenLimit ? "ai_limit_reached" : "ai_recording_over_limit");
        }
    }

    public async Task<bool> TranslatesSupportCasesAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await store.FindSettingAsync(organizationId, AiCapability.Translation, cancellationToken).ConfigureAwait(false) is { SupportCases: true };


    /// <summary>Whether a capability can be used, and who would receive the text. Null for the organization means personal chats.</summary>
    public async Task<AiAvailability> FindAsync(Guid? organizationId, AiCapability capability, CancellationToken cancellationToken)
    {
        if (organizationId is not { } id)
        {
            return installation.Find(capability) is { } shared ? new(null, shared) : new("ai_not_configured", null);
        }

        var setting = await store.FindSettingAsync(id, capability, cancellationToken).ConfigureAwait(false);
        var (reason, provider) = Provider(setting, capability);
        if (reason is not null)
        {
            return new(reason, null);
        }

        var usage = await store.ListUsageAsync(id, capability, 1, cancellationToken).ConfigureAwait(false);
        return new(usage is [var last] && last.Month == AiUsage.MonthOf(time.GetUtcNow()) && last.InputTokens + last.OutputTokens >= setting!.MonthlyTokenLimit ? "ai_limit_reached" : null, provider);
    }

    /// <summary>Sends one text to the provider decided for the organization, within its limit.</summary>
    public async Task<string> CompleteAsync(Guid? organizationId, AiCapability capability, string instructions, string text, CancellationToken cancellationToken)
    {
        if (organizationId is not { } id)
        {
            try
            {
                return (await client.CompleteAsync(installation.Find(capability) ?? throw new ConflictException("ai_not_configured"), instructions, text, cancellationToken).ConfigureAwait(false)).Text;
            }
            catch (AiException ex)
            {
                throw Failed(ex);
            }
        }

        return await SpendAsync(id, capability, 200 + (instructions.Length / 4) + text.Length, async provider =>
        {
            var result = await client.CompleteAsync(provider, instructions, text, cancellationToken).ConfigureAwait(false);
            return (result.Text, result.InputTokens, result.OutputTokens);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Has a recording written down by the organization's provider, within its limit (Phase 91). For
    /// jobs only: it can take minutes. A recording that was sent and given up is counted, because
    /// providers charge for it.
    /// </summary>
    public Task<string> TranscribeAsync(Guid organizationId, AiAudio audio, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(audio);
        return SpendAsync(organizationId, AiCapability.Speech, audio.Seconds, async provider =>
            (await speech.TranscribeAsync(provider, audio, cancellationToken).ConfigureAwait(false), audio.Seconds, 0), cancellationToken);
    }

    /// <summary>As <see cref="TranscribeAsync"/>, with times and speakers where the provider knows them (Phase 93).</summary>
    public Task<SpokenText> TranscribeWithTimesAsync(Guid organizationId, AiAudio audio, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(audio);
        return SpendAsync(organizationId, AiCapability.Speech, audio.Seconds, async provider =>
            (await speech.TranscribeWithTimesAsync(provider, audio, cancellationToken).ConfigureAwait(false), audio.Seconds, 0), cancellationToken);
    }

    /// <summary>The next answer of a conversation, within the limit (Phase 175). Tools are asked for, never used here.</summary>
    /// <exception cref="ArgumentException">Every provider would refuse the conversation.</exception>
    public Task<AiReply> AskAsync(Guid organizationId, AiConversation conversation, CancellationToken cancellationToken) =>
        AskAsync(organizationId, conversation, null, cancellationToken);

    /// <param name="patience">Shorter than usual, when a person waits for the answer.</param>
    public Task<AiReply> AskAsync(Guid organizationId, AiConversation conversation, TimeSpan? patience, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        return conversation.FindMistake() is { } mistake
            ? throw new ArgumentException(mistake, nameof(conversation))
            : SpendAsync(organizationId, AiCapability.Assistants, 1000 + (conversation.Length / 4), async provider =>
            {
                var reply = await conversations.AskAsync(patience is { } time ? provider with { Timeout = time } : provider, conversation, cancellationToken).ConfigureAwait(false);
                return (reply, reply.InputTokens, reply.OutputTokens);
            }, cancellationToken);
    }

    /// <summary>Texts as numbers for search by meaning, within the limit (Phase 175).</summary>
    /// <exception cref="ArgumentException">There are no texts, too many, or one is empty or too long.</exception>
    public Task<AiEmbeddings> EmbedAsync(Guid organizationId, IReadOnlyList<string> texts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(texts);
        return texts.Count is 0 or > IAiEmbeddingClient.MaxTexts || texts.Any(t => string.IsNullOrWhiteSpace(t) || t.Length > IAiEmbeddingClient.MaxTextLength)
            ? throw new ArgumentException($"Up to {IAiEmbeddingClient.MaxTexts} texts of up to {IAiEmbeddingClient.MaxTextLength} characters, none of them empty.", nameof(texts))
            : SpendAsync(organizationId, AiCapability.Embeddings, texts.Sum(t => (long)t.Length) / 4, async provider =>
            {
                var result = await embeddings.EmbedAsync(provider, texts, cancellationToken).ConfigureAwait(false);
                return (result, result.InputTokens, 0);
            }, cancellationToken);
    }

    private async Task<T> SpendAsync<T>(
        Guid id, AiCapability capability, long reserved, Func<AiTextProvider, Task<(T Result, long Input, long Output)>> ask, CancellationToken cancellationToken)
    {
        var setting = await store.FindSettingAsync(id, capability, cancellationToken).ConfigureAwait(false);
        var (reason, provider) = Provider(setting, capability);
        if (reason is not null)
        {
            throw new ConflictException(reason);
        }

        // Reserved first, so that many requests at once cannot run far over the limit.
        var month = AiUsage.MonthOf(time.GetUtcNow());
        if (!await store.ReserveAsync(id, capability, month, reserved, setting!.MonthlyTokenLimit, cancellationToken).ConfigureAwait(false))
        {
            throw new ConflictException("ai_limit_reached");
        }

        // Settled in every case, also when the person has left.
        try
        {
            var (result, input, output) = await ask(provider!).ConfigureAwait(false);
            await store.SettleAsync(id, capability, month, reserved, input, output, CancellationToken.None).ConfigureAwait(false);
            if (setting.ErrorCode is not null)
            {
                await store.SetErrorAsync(id, capability, null, CancellationToken.None).ConfigureAwait(false);
            }

            return result;
        }
        catch (AiException ex)
        {
            await store.SettleAsync(id, capability, month, reserved, ex.InputTokens, ex.OutputTokens, CancellationToken.None).ConfigureAwait(false);
            if (ex.Code is not ("ai_declined" or "ai_response_invalid"))
            {
                await store.SetErrorAsync(id, capability, ex.Code, CancellationToken.None).ConfigureAwait(false);
            }

            throw Failed(ex);
        }
        catch
        {
            await store.SettleAsync(id, capability, month, reserved, capability == AiCapability.Speech ? reserved : 0, 0, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    // ---- Warnings (worker) ---

    /// <summary>Emails owners once at 80 % and once at 100 % of a month's limit.</summary>
    public async Task<IReadOnlyList<(AiLimitWarning Warning, int Sent)>> WarnAsync(CancellationToken cancellationToken)
    {
        var done = new List<(AiLimitWarning, int)>();
        foreach (var warning in await store.ListWarningsAsync(AiUsage.MonthOf(time.GetUtcNow()), cancellationToken).ConfigureAwait(false))
        {
            if (!await store.ClaimWarningAsync(warning, cancellationToken).ConfigureAwait(false))
            {
                continue;
            }

            var owners = await store.ListOwnersAsync(warning.OrganizationId, cancellationToken).ConfigureAwait(false);
            var sent = 0;
            foreach (var owner in owners)
            {
                try
                {
                    await emails.SendAsync(composer.AiLimitWarning(owner.Email, owner.DisplayName, owner.Language, warning,
                        new Uri(urls.Value.BaseUri, $"organization?id={warning.OrganizationId}&tab=settings")), cancellationToken).ConfigureAwait(false);
                    sent++;
                }
                catch (EmailDeliveryException)
                {
                    // The others still get theirs.
                }
            }

            if (sent == 0 && owners.Count > 0)
            {
                await store.ReleaseWarningAsync(warning, cancellationToken).ConfigureAwait(false);
            }

            done.Add((warning, sent));
        }

        return done;
    }

    private (string? Reason, AiTextProvider? Provider) Provider(AiSetting? setting, AiCapability capability)
    {
        if (setting is null)
        {
            return ("ai_off", null);
        }

        if (setting.Source == AiSource.Shared)
        {
            return Offered(capability) is { } shared ? (null, shared) : ("ai_not_offered", null);
        }

        var key = setting.ProtectedKey is { } saved ? keys.Unprotect(saved) : null;
        return setting.ProtectedKey is not null && key is null
            ? ("ai_key_rejected", null) // Protected with keys this installation no longer has.
            : (null, Create(capability, setting.Provider!, new Uri(setting.Endpoint!), setting.Model!, key, chosenByOrganization: true));
    }

    private AiTextProvider? Offered(AiCapability capability) => settings.Value.OfferToOrganizations ? installation.Find(capability) : null;

    public static AiTextProvider Create(AiCapability capability, string provider, Uri address, string model, string? key, bool chosenByOrganization) =>
        new(provider, address, model, key, provider == AiProviderKinds.Anthropic ? ClaudeOutputTokens : OutputTokens, capability switch
        {
            AiCapability.Speech => SpeechTimeout,
            AiCapability.Assistants => AssistantTimeout,
            _ => Timeout,
        }, chosenByOrganization);

    private Uri ReadAddress(string? value) =>
        value?.Trim() is { Length: > 0 and <= AiSetting.EndpointMaxLength } text && Uri.TryCreate(text.TrimEnd('/'), UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && network.Value.AllowPrivateNetworks))
            && uri is { UserInfo.Length: 0, Query.Length: 0, Fragment.Length: 0 }
            ? uri
            : throw new RequestValidationException("endpoint", "ai_endpoint_invalid");

    private static void RequireLimit(AiCapability capability, long limit)
    {
        if (capability == AiCapability.Speech)
        {
            if (limit is < 60 or > AiSetting.MaxMinutes * 60)
            {
                throw new RequestValidationException("monthlyMinuteLimit", "ai_minutes_invalid");
            }

            return;
        }

        if (limit is < AiSetting.MinLimit or > AiSetting.MaxLimit)
        {
            throw new RequestValidationException("monthlyTokenLimit", "ai_limit_invalid");
        }
    }

    private async Task RequireOwnerAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        var (_, membership) = await organizations.RequireMembershipAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        if (membership.Role != OrganizationRole.Owner)
        {
            throw new ForbiddenException();
        }
    }

    private async Task SaveAsync(Guid userId, Guid organizationId, AiCapability capability, AiSetting? setting, Action<AiSetting> change, Dictionary<string, object?> details, CancellationToken cancellationToken)
    {
        var limit = setting?.MonthlyTokenLimit;
        if (setting is null)
        {
            setting = AiSetting.Create(organizationId, capability);
            store.Add(setting);
        }

        change(setting);
        await SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (limit != setting.MonthlyTokenLimit)
        {
            await store.ForgetWarningsAsync(organizationId, capability, AiUsage.MonthOf(time.GetUtcNow()), cancellationToken).ConfigureAwait(false);
        }

        details["capability"] = capability.ToString();
        await audit.RecordAsync(AuditActions.AiSet, userId, "organization", organizationId.ToString(), details, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        if (!await store.TrySaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new ConflictException("conflict");
        }
    }

    private static DependencyUnavailableException Failed(AiException ex) => new(ex.Code);
}
