using Audorix.Ruentis.Application.Abstractions;
using Audorix.Ruentis.Application.Identity;
using Audorix.Ruentis.Application.Installations;
using Audorix.Ruentis.Application.Sessions;
using Audorix.Ruentis.Application.Users;
using Audorix.Ruentis.Infrastructure.Captcha;
using Audorix.Ruentis.Infrastructure.AI;
using Audorix.Ruentis.Infrastructure.Email;
using Audorix.Ruentis.Infrastructure.Identity;
using Audorix.Ruentis.Infrastructure.KeyProtection;
using Audorix.Ruentis.Infrastructure.Persistence;
using Audorix.Ruentis.Infrastructure.Storage;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Infrastructure;

public static class DependencyInjection
{
    public const string ReadinessTag = "ready";

    // Never rename: the key ring of every installation is isolated by this name; a change signs
    // everyone out and makes protected secrets unreadable. Not the namespace (renamed 2026-11-25).
    public const string DataProtectionApplicationName = "Audorix.ChatX";

    /// <summary>
    /// Registers persistence and adapters. At least one <see cref="IDatabaseProvider"/> must be
    /// registered by the host; the configured <c>Database:Provider</c> selects among them.
    /// </summary>
    public static IServiceCollection AddRuentisInfrastructure(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions<DatabaseOptions>()
            .BindConfiguration(DatabaseOptions.SectionName)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<DatabaseOptions>, DatabaseOptionsValidator>();

        services.AddDbContext<RuentisDbContext>((sp, builder) =>
        {
            var options = sp.GetRequiredService<IOptions<DatabaseOptions>>().Value; // validated on first access
            var provider = sp.GetServices<IDatabaseProvider>().Single(p => p.Kind == options.ProviderKind);
            provider.Configure(builder, options.ConnectionString!);
        });

        services.AddScoped<IInstallationStore, EfInstallationStore>();
        services.AddScoped<IUserProfileStore, EfUserProfileStore>();
        services.AddScoped<IProfileLinkStore, EfProfileLinkStore>();
        services.AddScoped<ISessionStore, EfSessionStore>();
        services.AddScoped<IDeviceStore, EfDeviceStore>();
        services.AddScoped<IUserAccountManager, IdentityUserAccountManager>();
        services.AddScoped<ITwoStepRuleStore, EfTwoStepRuleStore>();
        services.AddScoped<ITwoStepCredentials, IdentityTwoStepCredentials>();
        services.AddScoped<Application.Organizations.IOrganizationStore, EfOrganizationStore>();
        services.AddSingleton<Application.Organizations.IDomainTxtRecordLookup, SystemDnsTxtRecordLookup>();
        services.AddScoped<Application.Contacts.IContactStore, EfContactStore>();
        services.AddScoped<IUserDirectory, EfUserDirectory>();
        services.AddScoped<Application.Realtime.IPresenceAudience, EfPresenceAudience>();
        services.AddScoped<Application.Conversations.IConversationStore, EfConversationStore>();
        services.AddScoped<Application.Exports.IConversationExportStore, EfConversationExportStore>();
        services.AddScoped<Application.Importing.IWorkspaceImportStore, EfWorkspaceImportStore>();
        // Phases 81 and 82: OneDrive and SharePoint, Google Drive. No redirects: the access token goes to the provider's API only.
        services.AddScoped<Application.Drives.IDriveStore, EfDriveStore>();
        services.AddSingleton<Application.Drives.IDriveSecretProtector, DataProtectionDriveSecretProtector>();
        services.AddSingleton<Application.Drives.IDriveProvider, Drives.MicrosoftDriveProvider>();
        services.AddSingleton<Application.Drives.IDriveProvider, Drives.GoogleDriveProvider>();
        // Phase 83: organizations' own storage. Uploads and downloads take longer than looking at lists.
        services.AddScoped<Application.Drives.IFileStoreStore, EfFileStoreStore>();
        services.AddScoped<Application.Drives.IFileMoveStore, EfFileMoveStore>();
        services.AddSingleton<Application.Drives.IFileStoreProvider, Drives.SharePointFileStore>();
        services.AddSingleton<Application.Drives.IFileStoreProvider, Drives.GoogleFileStore>();
        services.AddHttpClient(Drives.FileStoreHttp.HttpClientName, client => client.Timeout = TimeSpan.FromMinutes(5))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(10) });
        foreach (var name in new[] { Drives.MicrosoftDriveProvider.HttpClientName, Drives.GoogleDriveProvider.HttpClientName })
        {
            services.AddHttpClient(name, client =>
            {
                client.Timeout = TimeSpan.FromSeconds(15);
                client.MaxResponseContentBufferSize = 8 * 1024 * 1024;
            }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
        }
        services.AddScoped<Application.DirectorySync.IDirectoryStore, EfDirectoryStore>();
        // Phase 85: service accounts and webhooks. A connection is checked when it is opened, so there is no proxy and no redirect.
        services.AddScoped<Application.Integrations.IIntegrationStore, EfIntegrationStore>();
        services.AddScoped<Application.Integrations.IIncomingAddressStore, EfIncomingAddressStore>();
        services.AddScoped<Application.Integrations.IBotStore, EfBotStore>();
        services.AddSingleton<Application.Integrations.IWebhookSecretProtector, Integrations.WebhookSecretProtector>();
        services.AddSingleton<Application.Integrations.IWebhookSender, Integrations.WebhookSender>();
        services.AddHttpClient(Integrations.WebhookSender.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(10))
            .RemoveAllLoggers() // Addresses can contain tokens.
            .ConfigurePrimaryHttpMessageHandler(PublicHandler);
        services.AddScoped<Application.Recovery.IRecoveryStore, EfRecoveryStore>();
        services.AddScoped<Application.Diagnostics.IAppCrashStore, EfAppCrashStore>();
        services.AddScoped<Application.Moderation.IReportStore, EfReportStore>();
        services.AddScoped<Application.Recovery.IRestoreVerifier, Recovery.RestoreVerifier>();
        // Phase 86: tickets in the organization's Zendesk.
        services.AddScoped<Application.Tickets.ITicketStore, EfTicketStore>();
        services.AddSingleton<Application.Tickets.ITicketSecretProtector, Tickets.TicketSecretProtector>();
        services.AddSingleton<Application.Tickets.ITicketProvider, Tickets.ZendeskTickets>();
        services.AddHttpClient(Tickets.ZendeskTickets.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(10);
            client.MaxResponseContentBufferSize = 8 * 1024 * 1024;
        }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
        services.AddScoped<Application.Planning.IPlanningStore, EfPlanningStore>();
        services.AddScoped<Application.Recurring.IRecurringTaskStore, EfRecurringTaskStore>();
        services.AddScoped<Application.Search.ISavedSearchStore, EfSavedSearchStore>();
        services.AddScoped<Application.Realtime.IChangeFeedStore, EfChangeFeedStore>();
        services.AddScoped<Application.Realtime.IConversationAccess, EfConversationAccess>();
        services.AddScoped<DatabaseMigrator>();
        services.TryAddSingleton(TimeProvider.System);

        services.AddScoped<Application.Attachments.IAttachmentStore, EfAttachmentStore>();
        services.AddScoped<Application.Attachments.IStorageMigrationGate, EfStorageMigrationGate>();
        services.AddScoped<Application.Administration.IAuditStore, EfAuditStore>();
        services.AddScoped<Application.Administration.IInstallationSettingsStore, EfInstallationSettingsStore>();
        services.AddScoped<Application.Administration.IAdminDirectory, EfAdminDirectory>();
        services.AddScoped<EfScopedAccessStore>();
        services.AddScoped<Application.Administration.IScopedAccessStore>(sp => sp.GetRequiredService<EfScopedAccessStore>());
        services.AddScoped<Application.Administration.IEffectivePermissionReader>(sp => sp.GetRequiredService<EfScopedAccessStore>());
        services.AddScoped<Application.Identity.IRegistrationInvitations, EfRegistrationInvitations>();
        services.AddScoped<Application.Widgets.IWidgetStore, EfWidgetStore>();
        services.AddScoped<Application.Widgets.IAssistantTurnStore, EfAssistantTurnStore>();
        services.AddScoped<IAccountErasure, EfAccountErasure>();
        services.AddScoped<Application.Demo.IDemoDataStore, EfDemoDataStore>();
        services.AddScoped<Application.Notifications.INotificationStore, Notifications.EfNotificationStore>();
        services.AddScoped<Application.Notifications.IWebPushSender, Notifications.WebPushSender>();
        services.AddHttpClient(Notifications.WebPushSender.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(15))
            .RemoveAllLoggers()
            .ConfigurePrimaryHttpMessageHandler(PublicHandler); // The browser names the address (Phase 163).
        // Phase 74: push to the mobile app (FCM for Android, APNs over HTTP/2 for iOS).
        services.AddScoped<Application.Notifications.INativePushSender, Notifications.NativePushSender>();
        // Phase 126: or through the push gateway.
        services.AddScoped<Notifications.PhoneGateway>();
        services.AddScoped<Application.Notifications.IPhoneGateway>(sp => sp.GetRequiredService<Notifications.PhoneGateway>());
        services.AddHttpClient(Notifications.PhoneGateway.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(30));
        PhonePush.PhonePushServices.AddPhonePush(services);
        services.AddScoped<Application.Organizations.IOrganizationRemoval, EfOrganizationRemoval>();
        services.AddScoped<Application.Administration.IMessageRetentionStore, EfMessageRetentionStore>();
        services.AddScoped<Application.Widgets.IVisitorAccounts, IdentityVisitorAccounts>();
        services.AddSingleton<Application.Widgets.IWidgetSecretProtector, DataProtectionWidgetSecretProtector>();
        services.AddSingleton<Application.SupportEmail.IInboundEmailParser, Email.MimeInboundEmailParser>();

        services.AddRuentisEmail();
        services.AddRuentisCaptcha();
        services.AddRuentisStorage();
        services.AddRuentisSearch();
        services.AddOptions<AiTranslationOptions>().BindConfiguration(AiTranslationOptions.SectionName).ValidateOnStart();
        services.AddSingleton<IValidateOptions<AiTranslationOptions>, AiTranslationOptionsValidator>();
        services.AddOptions<AiSpeechOptions>().BindConfiguration(AiSpeechOptions.SectionName).ValidateOnStart();
        services.AddSingleton<IValidateOptions<AiSpeechOptions>, AiSpeechOptionsValidator>();
        services.AddOptions<AiAssistantOptions>().BindConfiguration(AiAssistantOptions.SectionName).ValidateOnStart();
        services.AddSingleton<IValidateOptions<AiAssistantOptions>, AiProviderOptionsValidator<AiAssistantOptions>>();
        services.AddOptions<AiEmbeddingOptions>().BindConfiguration(AiEmbeddingOptions.SectionName).ValidateOnStart();
        services.AddSingleton<IValidateOptions<AiEmbeddingOptions>, AiProviderOptionsValidator<AiEmbeddingOptions>>();
        // Phase 88: AI providers. Addresses entered by organizations are checked when a connection is opened, like webhooks.
        services.AddOptions<Application.Ai.AiSettings>().BindConfiguration(Application.Ai.AiSettings.SectionName);
        services.AddScoped<Application.Ai.IAiStore, EfAiStore>();
        services.AddScoped<Application.Translation.IMessageTranslationStore, EfMessageTranslationStore>();
        services.AddSingleton<Application.Ai.IInstallationAi, InstallationAi>();
        services.AddSingleton<Application.Ai.IAiKeyProtector, AiKeyProtector>();
        services.AddSingleton<Application.Ai.IAiTextClient, AiTextClient>();
        services.AddSingleton<Application.Ai.IAiSpeechClient, AiSpeechClient>();
        services.AddSingleton<Application.Ai.IAiConversationClient, AiConversationClient>();
        services.AddSingleton<Application.Ai.IAiEmbeddingClient, AiEmbeddingClient>();
        services.AddScoped<Application.Ai.IAiJobStore, EfAiJobStore>();
        services.AddScoped<Application.Ai.IKnowledgeStore, EfKnowledgeStore>();
        services.AddScoped<Application.Ai.IKnowledgeTestStore, EfKnowledgeTestStore>();
        services.AddScoped<Application.Ai.ISupportReportStore, EfSupportReportStore>();
        services.AddScoped<Application.Ai.IWebsiteAgentStore, EfWebsiteAgentStore>();
        services.AddSingleton<Application.Ai.IKnowledgePageReader, Ai.KnowledgePageReader>();
        services.AddHttpClient(Ai.KnowledgePageReader.HttpClientName)
            .RemoveAllLoggers()
            .ConfigurePrimaryHttpMessageHandler(PublicHandler); // Administrators name the address (Phase 98).
        foreach (var ownNetwork in new[] { true, false })
        {
            services.AddHttpClient(ownNetwork ? AiTextClient.InstallationClientName : AiTextClient.OrganizationClientName, client =>
                {
                    client.Timeout = TimeSpan.FromMinutes(5); // Each request has its own, shorter one.
                    client.MaxResponseContentBufferSize = AiTextClient.MaxAnswerBytes;
                })
                .RemoveAllLoggers()
                .ConfigurePrimaryHttpMessageHandler(sp =>
                {
                    var handler = new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, PooledConnectionLifetime = TimeSpan.FromMinutes(2) };
                    if (!ownNetwork)
                    {
                        handler.UseProxy = false;
                        handler.ConnectCallback = (context, ct) => Integrations.PublicAddresses.ConnectAsync(
                            context.DnsEndPoint, sp.GetRequiredService<IOptions<Application.Integrations.IntegrationSettings>>().Value.AllowPrivateNetworks, ct);
                    }

                    return handler;
                });
        }

        // Keys are stored in the application database so cookies and tokens survive restarts
        // and stay valid across instances that share the database (Architecture §17.7).
        services.AddDataProtection()
            .SetApplicationName(DataProtectionApplicationName)
            .PersistKeysToDbContext<RuentisDbContext>();

        // They are encrypted with a server key from outside the database, when there is one (Phase 159).
        services.AddOptions<KeyProtectionOptions>().BindConfiguration(KeyProtectionOptions.SectionName).ValidateOnStart();
        services.AddSingleton<IValidateOptions<KeyProtectionOptions>, KeyProtectionOptionsValidator>();
        services.AddSingleton<ServerKeys>();
        services.AddOptions<KeyManagementOptions>().Configure<ServerKeys>((options, keys) =>
            options.XmlEncryptor = keys.Current is { } key ? new ServerKeyXmlEncryptor(key) : null);
        services.AddScoped(sp => new DataKeyGuard(
            sp.GetRequiredService<RuentisDbContext>(), sp.GetRequiredService<ServerKeys>(), sp.GetRequiredService<IKeyManager>(),
            sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<DataKeyGuard>>()));

        services.AddHealthChecks()
            .AddCheck<DatabaseReadinessHealthCheck>(
                DatabaseReadinessHealthCheck.Name,
                failureStatus: HealthStatus.Unhealthy,
                tags: [ReadinessTag],
                timeout: TimeSpan.FromSeconds(5));

        return services;
    }

    /// <summary>Uses the Ruentis database for ASP.NET Core Identity users, roles, logins and tokens.</summary>
    public static IdentityBuilder AddRuentisIdentityStores(this IdentityBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.AddEntityFrameworkStores<RuentisDbContext>();
    }

    private static void AddRuentisEmail(this IServiceCollection services)
    {
        services.AddOptions<EmailOptions>().BindConfiguration(EmailOptions.SectionName).ValidateOnStart();
        services.AddSingleton<IValidateOptions<EmailOptions>, EmailOptionsValidator>();
        services.AddHttpClient<PostmarkEmailSender>(client => client.Timeout = TimeSpan.FromSeconds(30));
        services.AddTransient<SmtpEmailSender>();
        services.AddScoped<IEmailSender>(sp =>
            EmailProviders.Normalize(sp.GetRequiredService<IOptions<EmailOptions>>().Value.Provider) == EmailProviders.Postmark
                ? sp.GetRequiredService<PostmarkEmailSender>()
                : sp.GetRequiredService<SmtpEmailSender>());
    }

    /// <summary>
    /// Attachment content storage (Local or S3, ADR-007) and the optional malware scanner. Relative
    /// local paths are resolved by the host against its content root (see the API composition).
    /// </summary>
    private static void AddRuentisStorage(this IServiceCollection services)
    {
        services.AddOptions<StorageOptions>().BindConfiguration(StorageOptions.SectionName).ValidateOnStart();
        services.AddSingleton<IValidateOptions<StorageOptions>, StorageOptionsValidator>();
        services.AddHttpClient(S3AttachmentStorage.HttpClientName)
            .ConfigureHttpClient((sp, client) => client.Timeout = sp.GetRequiredService<IOptions<StorageOptions>>().Value.S3.Timeout);
        services.AddSingleton<Application.Attachments.IAttachmentStorageProviderRegistry, StorageProviderRegistry>();
        services.AddSingleton(sp => new FileProtector(
            sp.GetRequiredService<Application.Attachments.IAttachmentStorageProviderRegistry>(), sp.GetRequiredService<ServerKeys>(),
            sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<FileProtector>>()));
        services.AddSingleton<Application.Attachments.IAttachmentStorage>(sp =>
            sp.GetRequiredService<Application.Attachments.IAttachmentStorageProviderRegistry>().Resolve(null));

        services.AddOptions<ScanningOptions>().BindConfiguration(ScanningOptions.SectionName).ValidateOnStart();
        services.AddSingleton<IValidateOptions<ScanningOptions>, ScanningOptionsValidator>();
        services.TryAddSingleton<Application.Attachments.IMalwareScanner>(sp =>
            string.Equals(sp.GetRequiredService<IOptions<ScanningOptions>>().Value.Provider?.Trim(), ScanningOptions.ClamAvProvider, StringComparison.OrdinalIgnoreCase)
                ? new ClamAvScanner(sp.GetRequiredService<IOptions<ScanningOptions>>())
                : new Application.Attachments.DisabledMalwareScanner());
    }

    /// <summary>
    /// Message search (Phase 14): the queue, and the provider chosen by <c>Search:Provider</c> —
    /// the database (default) or OpenSearch. <c>SearchSettings</c> is bound by the host.
    /// </summary>
    private static void AddRuentisSearch(this IServiceCollection services)
    {
        services.AddScoped<Application.Search.ISearchBacklog, Search.EfSearchBacklog>();
        services.AddOptions<Search.OpenSearchOptions>().BindConfiguration(Search.OpenSearchOptions.SectionName).ValidateOnStart();
        services.AddSingleton<IValidateOptions<Search.OpenSearchOptions>, Search.OpenSearchOptionsValidator>();
        services.AddHttpClient(Search.OpenSearchProvider.HttpClientName)
            .ConfigureHttpClient((sp, client) =>
            {
                var options = sp.GetRequiredService<IOptions<Search.OpenSearchOptions>>().Value;
                if (Uri.TryCreate(options.Url.TrimEnd('/') + "/", UriKind.Absolute, out var url))
                {
                    client.BaseAddress = url;
                }

                client.Timeout = options.Timeout;
            });
        services.AddScoped<Search.DatabaseSearchProvider>();
        services.AddScoped<Application.Search.ISearchProvider>(sp =>
            Application.Search.SearchSettings.Normalize(sp.GetRequiredService<IOptions<Application.Search.SearchSettings>>().Value.Provider)
                == Application.Search.SearchSettings.OpenSearchProvider
                ? new Search.OpenSearchProvider(
                    sp.GetRequiredService<IHttpClientFactory>().CreateClient(Search.OpenSearchProvider.HttpClientName),
                    sp.GetRequiredService<IOptions<Search.OpenSearchOptions>>())
                : sp.GetRequiredService<Search.DatabaseSearchProvider>());
    }

    private static void AddRuentisCaptcha(this IServiceCollection services)
    {
        services.AddOptions<CaptchaOptions>().BindConfiguration(CaptchaOptions.SectionName).ValidateOnStart();
        services.AddSingleton<IValidateOptions<CaptchaOptions>, CaptchaOptionsValidator>();
        services.AddHttpClient<TurnstileCaptchaVerifier>();
        services.AddSingleton<DisabledCaptchaVerifier>();
        services.AddScoped<ICaptchaVerifier>(sp =>
            CaptchaProviders.Normalize(sp.GetRequiredService<IOptions<CaptchaOptions>>().Value.Provider) == CaptchaProviders.None
                ? sp.GetRequiredService<DisabledCaptchaVerifier>()
                : sp.GetRequiredService<TurnstileCaptchaVerifier>());
    }

    private static HttpMessageHandler PublicHandler(IServiceProvider services) => Integrations.PublicHttp.CreateHandler(
        services.GetRequiredService<IOptions<Application.Integrations.IntegrationSettings>>().Value.AllowPrivateNetworks);
}
