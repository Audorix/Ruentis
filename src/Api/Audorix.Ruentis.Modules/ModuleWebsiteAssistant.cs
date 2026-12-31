namespace Audorix.Ruentis.Modules;

/// <summary>
/// Answers visitors of the website chat until a person takes over. Owners choose it for each website chat, and visitors always
/// see that it is an assistant. The server hands over to people when the visitor asks for one, when somebody of the team writes
/// or takes the case, and when the assistant fails, takes too long or has answered very often.
/// </summary>
/// <param name="Description">What it answers from, and what is sent where. Owners read it before they choose it.</param>
/// <param name="Handler">A class that implements <see cref="IModuleWebsiteAssistant"/>.</param>
public sealed record ModuleWebsiteAssistant(ModuleText Description, Type Handler);

/// <summary>The server creates the object for each answer, in a scope of its own.</summary>
public interface IModuleWebsiteAssistant
{
    /// <summary>
    /// Has 90 seconds, unless the operator changed it. It only answers with what every visitor may know: what a visitor writes is
    /// no proof of who they are. When a server stops in the middle, the same question comes again.
    /// </summary>
    Task<ModuleWebsiteReply> AnswerAsync(ModuleWebsiteQuestion question, CancellationToken cancellationToken);
}

/// <param name="Language">Of the chat window: <c>en</c>, <c>es</c> or <c>ro</c>, and perhaps more later. The visitor may write in another one.</param>
/// <param name="IsTest">An owner tries the chat from its settings.</param>
/// <param name="Messages">The last 30 messages with a text, the newest one last.</param>
public sealed record ModuleWebsiteQuestion(
    Guid OrganizationId, Guid WebsiteChatId, Guid ConversationId, string Language, bool IsTest, ModuleWebsiteVisitor Visitor, IReadOnlyList<ModuleWebsiteMessage> Messages);

/// <summary>What the server of the website signed. The visitor cannot change it. Name and email address are not passed on.</summary>
/// <param name="CustomerId">Their id at the website; null for somebody who is not signed in there.</param>
/// <param name="Details">For example "Plan" and "Business". Empty without a customer id.</param>
public sealed record ModuleWebsiteVisitor(string? CustomerId, IReadOnlyDictionary<string, string> Details);

public sealed record ModuleWebsiteMessage(bool FromVisitor, string Text);

/// <param name="Text">What the visitor reads, as in the chat with **bold** and links. Null: nothing.</param>
/// <param name="ToPeople">From now on people answer, for good.</param>
public sealed record ModuleWebsiteReply(string? Text, bool ToPeople)
{
    public static ModuleWebsiteReply Answer(string text) => new(text, ToPeople: false);

    /// <param name="text">For example what the assistant could not find out.</param>
    public static ModuleWebsiteReply HandOver(string? text = null) => new(text, ToPeople: true);
}
