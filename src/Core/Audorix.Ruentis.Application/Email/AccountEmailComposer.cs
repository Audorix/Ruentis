using System.Globalization;
using System.Net;
using Audorix.Ruentis.Application.Abstractions;
using Microsoft.Extensions.Localization;

namespace Audorix.Ruentis.Application.Email;

/// <summary>Marker type for <c>Resources/Email/AccountEmails*.resx</c>.</summary>
#pragma warning disable CA1812 // Used as a generic type argument for IStringLocalizer<T>.
internal sealed class AccountEmails;
#pragma warning restore CA1812

/// <summary>What happened to someone's two-step sign-in.</summary>
public enum TwoStepChange
{
    On,
    Off,
    ResetByAdministrator,
}

/// <summary>
/// Builds localized account emails. Every dynamic value is HTML-encoded in the HTML body;
/// links are absolute URLs to the web app built from <c>App:PublicBaseUrl</c>.
/// </summary>
public sealed class AccountEmailComposer
{
    private readonly IStringLocalizer _text;

    public AccountEmailComposer(IStringLocalizerFactory localizerFactory)
    {
        ArgumentNullException.ThrowIfNull(localizerFactory);
        _text = localizerFactory.Create(typeof(AccountEmails));
    }

    public EmailMessage EmailConfirmation(string to, string displayName, string language, Uri link, TimeSpan validity) =>
        Compose(language, "email-confirmation", to, "ConfirmSubject", displayName,
            [Text("ConfirmBody")], (Text("ConfirmAction"), link), Format("LinkExpiry", Hours(validity)));

    public EmailMessage PasswordReset(string to, string displayName, string language, Uri link, TimeSpan validity) =>
        Compose(language, "password-reset", to, "ResetSubject", displayName,
            [Text("ResetBody")], (Text("ResetAction"), link), Format("LinkExpiry", Hours(validity)));

    public EmailMessage AlreadyRegistered(string to, string displayName, string language, Uri signInLink, Uri resetLink) =>
        Compose(language, "already-registered", to, "ExistingSubject", displayName,
            [Text("ExistingBody"), Format("ExistingReset", resetLink.AbsoluteUri)], (Text("ExistingAction"), signInLink), null);

    /// <summary>Phase 155: two-step sign-in was switched on or off.</summary>
    public EmailMessage TwoStepChanged(string to, string displayName, string language, TwoStepChange change, Uri link) =>
        Compose(language, change switch { TwoStepChange.On => "two-step-on", TwoStepChange.Off => "two-step-off", _ => "two-step-reset" }, to,
            change == TwoStepChange.On ? "TwoStepOnSubject" : "TwoStepOffSubject", displayName,
            [Text(change switch { TwoStepChange.On => "TwoStepOnBody", TwoStepChange.Off => "TwoStepOffBody", _ => "TwoStepResetBody" }), Text("TwoStepNotYou")], (Text("TwoStepAction"), link), null, requested: false);

    /// <summary>Phase 158: a passkey was added or removed.</summary>
    public EmailMessage PasskeyChanged(string to, string displayName, string language, string name, bool added, Uri link) =>
        Compose(language, added ? "passkey-added" : "passkey-removed", to, added ? "PasskeyAddedSubject" : "PasskeyRemovedSubject", displayName,
            [Format(added ? "PasskeyAddedBody" : "PasskeyRemovedBody", name), Text(added ? "PasskeyAddedNotYou" : "TwoStepNotYou")],
            (Text("TwoStepAction"), link), null, requested: false);

    /// <summary>Phase 163: an organization's sign-in now opens this account.</summary>
    public EmailMessage OrganizationSsoConnected(string to, string displayName, string language, string organizationName, Uri link) =>
        Compose(language, "organization-sso-connected", to, "SsoConnectedSubject", displayName,
            [Format("SsoConnectedBody", organizationName), Text("TwoStepNotYou")], (Text("TwoStepAction"), link), null, requested: false);

    /// <summary>Phase 157: a sign-in on a device the person did not use before.</summary>
    public EmailMessage NewDevice(string to, string displayName, string language, string device, DateTimeOffset signedInAt, Uri link) =>
        Compose(language, "new-device", to, "NewDeviceSubject", displayName,
            [Format("NewDeviceBody", device, signedInAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)), Text("NewDeviceNotYou")],
            (Text("NewDeviceAction"), link), Text("NewDeviceWhy"), requested: false);

    /// <summary>Phase 87. <paramref name="lastGood"/> is null when there never was a good backup.</summary>
    public EmailMessage BackupWarning(string to, string displayName, string language, Domain.Recovery.RecoveryReportKind kind, Recovery.BackupState state, DateTimeOffset? lastGood, Uri link)
    {
        var files = kind == Domain.Recovery.RecoveryReportKind.FilesBackup;
        return Compose(language, "backup-warning", to, "BackupSubject", displayName,
            [Text((files ? "BackupFiles" : "BackupDatabase") + (state == Recovery.BackupState.Failed ? "Failed" : "Overdue")),
                lastGood is { } time ? Format("BackupLastGood", time.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)) : Text("BackupNeverGood")],
            (Text("BackupAction"), link), Text("BackupOnce"), requested: false);
    }

    /// <summary>Phase 88: an organization's monthly AI limit is near (80) or reached (100).</summary>
    public EmailMessage AiLimitWarning(string to, string displayName, string language, Ai.AiLimitWarning warning, Uri link)
    {
        ArgumentNullException.ThrowIfNull(warning);
        var reached = warning.Percent >= 100;
        var speech = warning.Capability == Domain.Ai.AiCapability.Speech; // Counted in seconds, told in minutes.
        var unit = speech ? 60 : 1;
        return Compose(language, "ai-limit", to, reached ? "AiReachedSubject" : "AiNearSubject", displayName,
            [Format((warning.Capability == Domain.Ai.AiCapability.Translation ? "Ai" : "Ai" + warning.Capability) + (reached ? "ReachedBody" : "NearBody"), warning.OrganizationName),
                Format(speech ? "AiSpeechUsed" : "AiUsed", (warning.Used / unit).ToString("N0", CultureInfo.GetCultureInfo(language)), (warning.Limit / unit).ToString("N0", CultureInfo.GetCultureInfo(language)))],
            (Text("AiAction"), link), Text("AiOnce"), requested: false);
    }

    private EmailMessage Compose(
        string language,
        string tag,
        string to,
        string subjectKey,
        string displayName,
        Func<string>[] paragraphs,
        (Func<string> Label, Uri Url) action,
        Func<string>? footnote,
        bool requested = true)
    {
        var previousCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            var subject = _text[subjectKey].Value;
            var greeting = string.Format(CultureInfo.CurrentCulture, _text["Greeting"].Value, displayName);
            var body = paragraphs.Select(p => p()).ToList();
            var actionLabel = action.Label();
            var note = footnote?.Invoke();
            var ignore = _text["IgnoreNotice"].Value;
            var signature = _text["Signature"].Value;

            var text = string.Join("\n\n", new[] { greeting }
                .Concat(body)
                .Append($"{actionLabel}: {action.Url.AbsoluteUri}")
                .Concat(note is null ? [] : [note])
                .Concat(requested ? [ignore] : [])
                .Append(signature));

            var html =
                "<!doctype html><html><body style=\"font-family:system-ui,-apple-system,'Segoe UI',Roboto,Arial,sans-serif;color:#122438;line-height:1.5\">" +
                $"<p>{Encode(greeting)}</p>" +
                string.Concat(body.Select(p => $"<p>{Encode(p)}</p>")) +
                $"<p><a href=\"{Encode(action.Url.AbsoluteUri)}\" style=\"display:inline-block;padding:10px 18px;background:#087e76;color:#ffffff;border-radius:6px;text-decoration:none\">{Encode(actionLabel)}</a></p>" +
                (note is null ? string.Empty : $"<p style=\"color:#5a6a80\">{Encode(note)}</p>") +
                (requested ? $"<p style=\"color:#5a6a80\">{Encode(ignore)}</p>" : string.Empty) + $"<p>{Encode(signature)}</p></body></html>";

            return new EmailMessage(to, subject, text, html, tag);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousCulture;
        }
    }

    private Func<string> Text(string key) => () => _text[key].Value;

    private Func<string> Format(string key, params object[] arguments) =>
        () => string.Format(CultureInfo.CurrentCulture, _text[key].Value, arguments);

    private static int Hours(TimeSpan validity) => (int)Math.Max(1, Math.Round(validity.TotalHours));

    private static string Encode(string value) => WebUtility.HtmlEncode(value);
}
