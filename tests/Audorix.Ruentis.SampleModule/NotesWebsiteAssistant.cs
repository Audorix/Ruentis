using System.Globalization;
using Audorix.Ruentis.Modules;

namespace Audorix.Ruentis.SampleModule;

/// <summary>
/// Answers visitors of the website chat with the notes of the organization that contain a word of the question. It knows
/// nothing else, so without such a note people answer. A real assistant would ask <see cref="IModuleAi{TModule}"/>.
/// </summary>
public sealed class NotesWebsiteAssistant(NoteStore notes) : IModuleWebsiteAssistant
{
    public async Task<ModuleWebsiteReply> AnswerAsync(ModuleWebsiteQuestion question, CancellationToken cancellationToken)
    {
        var words = question.Messages[^1].Text.Split([' ', '?', '!', '.', ',', '¿', '¡'], StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length > 3).ToList();
        var found = (await notes.ListAsync(question.OrganizationId, cancellationToken))
            .Where(n => words.Any(w => CultureInfo.InvariantCulture.CompareInfo.IndexOf(n, w, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0))
            .Take(3).ToList();
        return found.Count > 0 ? ModuleWebsiteReply.Answer(string.Join("\n\n", found))
            : ModuleWebsiteReply.HandOver(question.Language switch
            {
                "es" => "Eso no lo sé. Te responderá una persona.",
                "ro" => "Nu știu acest lucru. Vă va răspunde o persoană.",
                _ => "I do not know that. A person will answer you.", // Also for languages added later.
            });
    }
}
