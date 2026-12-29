namespace ClaudeUsageTray.Core;

/// <summary>One clickable component name inside the hint caption: the name itself, and where it sits
/// in the rendered text.</summary>
public readonly record struct ComponentHintLink(string Name, int Start, int Length);

/// <summary>One piece of the caption listing a page's own component names, with the span of each
/// name — the dialog renders a piece as one label of links that fill the watch filter, so the offsets
/// have to come from building the string rather than from searching it afterwards.</summary>
public sealed record ComponentHintText(string Text, IReadOnlyList<ComponentHintLink> Links);

public static class ComponentHint
{
    private const string Prefix = "Page lists: ";

    /// <summary>A LinkLabel spends one GDI+ measurable character range per link plus one of its own,
    /// of the 32 a StringFormat accepts, so it throws at 32 links. Kept one short of the 31 that
    /// still work.</summary>
    private const int MaxLinksPerPiece = 30;

    /// <summary>The caption for one page's names, in reading order: one piece, or as many as a long
    /// list needs. Never a prefill: the box still shows exactly what is stored, so "blank = all"
    /// stays literally true until the user clicks something.</summary>
    public static IReadOnlyList<ComponentHintText> For(IReadOnlyList<string>? names)
    {
        if (names is null || names.Count == 0) return [new(Prefix + "not fetched yet", [])];

        var pieces = new List<ComponentHintText>();
        for (int first = 0; first < names.Count; first += MaxLinksPerPiece)
        {
            var text = new System.Text.StringBuilder(first == 0 ? Prefix : "");
            var links = new List<ComponentHintLink>(MaxLinksPerPiece);
            int end = Math.Min(first + MaxLinksPerPiece, names.Count);
            for (int index = first; index < end; index++)
            {
                if (links.Count > 0) text.Append(", ");
                links.Add(new ComponentHintLink(names[index], text.Length, names[index].Length));
                text.Append(names[index]);
            }
            if (end < names.Count) text.Append(',');
            pieces.Add(new(text.ToString(), links));
        }
        return pieces;
    }
}
