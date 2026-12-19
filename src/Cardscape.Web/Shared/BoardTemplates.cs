namespace Cardscape.Web.Shared;

/// <summary>A starting set of lists for a new board (M2).</summary>
public sealed record BoardTemplate(string Key, string LabelKey, IReadOnlyList<string> ListKeys);

/// <summary>
/// Templates offered when creating a board. List names are resource
/// keys, so the lists are created in the creator's language.
/// </summary>
public static class BoardTemplates
{
    public const string DefaultKey = "kanban";

    public static IReadOnlyList<BoardTemplate> All { get; } =
    [
        new("kanban", "BoardTemplateKanban", ["TemplateListTodo", "TemplateListDoing", "TemplateListDone"]),
        new("scrum", "BoardTemplateScrum", ["TemplateListBacklog", "TemplateListTodo", "TemplateListDoing", "TemplateListReview", "TemplateListDone"]),
        new("bugs", "BoardTemplateBugs", ["TemplateListReported", "TemplateListConfirmed", "TemplateListDoing", "TemplateListResolved"]),
        new("empty", "BoardTemplateEmpty", []),
    ];

    public static BoardTemplate Find(string? key) =>
        All.FirstOrDefault(template => template.Key == key) ?? All[0];
}
