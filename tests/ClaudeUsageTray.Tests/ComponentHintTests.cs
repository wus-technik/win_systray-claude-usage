using ClaudeUsageTray.Core;
using Xunit;

namespace ClaudeUsageTray.Tests;

/// <summary>The caption that lists a page's own component names, and where each name sits inside it
/// — the dialog turns those spans into links, so an offset that is off by one clicks the wrong name.
/// </summary>
public class ComponentHintTests
{
    [Fact]
    public void EveryNameGetsASpanThatCoversExactlyThatName()
    {
        var hint = Assert.Single(ComponentHint.For(["claude.ai", "Claude Code", "Claude Cowork"]));

        Assert.Equal("Page lists: claude.ai, Claude Code, Claude Cowork", hint.Text);
        Assert.Equal(
            new[] { "claude.ai", "Claude Code", "Claude Cowork" },
            hint.Links.Select(link => hint.Text.Substring(link.Start, link.Length)));
        Assert.Equal(
            new[] { "claude.ai", "Claude Code", "Claude Cowork" },
            hint.Links.Select(link => link.Name));
    }

    /// <summary>A name that is a prefix of a later one is why the spans are counted while the text is
    /// built rather than searched for afterwards: IndexOf("Claude") would find the same occurrence
    /// twice and both links would insert the short name.</summary>
    [Fact]
    public void ANameThatRepeatsInsideALaterNameStillGetsItsOwnSpan()
    {
        var hint = Assert.Single(ComponentHint.For(["Claude", "Claude Code"]));

        Assert.Equal("Page lists: Claude, Claude Code", hint.Text);
        Assert.Equal(
            new[] { "Claude", "Claude Code" },
            hint.Links.Select(link => hint.Text.Substring(link.Start, link.Length)));
    }

    /// <summary>Nothing fetched yet: the caption still says so, and there is nothing to click.</summary>
    [Fact]
    public void NoNamesMeansTheFallbackTextAndNoLinks()
    {
        foreach (var names in new IReadOnlyList<string>?[] { [], null })
        {
            var hint = Assert.Single(ComponentHint.For(names));
            Assert.Equal("Page lists: not fetched yet", hint.Text);
            Assert.Empty(hint.Links);
        }
    }

    /// <summary>A LinkLabel throws at 32 links, so a long page list is handed out in pieces that
    /// each stay under that — the boundary, one either side of it, and well beyond.</summary>
    [Theory]
    [InlineData(1, new[] { 1 })]
    [InlineData(30, new[] { 30 })]
    [InlineData(31, new[] { 30, 1 })]
    [InlineData(36, new[] { 30, 6 })]
    [InlineData(100, new[] { 30, 30, 30, 10 })]
    public void LongListsAreDividedWithoutLosingAName(int count, int[] sizes)
    {
        var names = Enumerable.Range(1, count).Select(i => $"Component {i}").ToArray();

        var parts = ComponentHint.For(names);

        Assert.Equal(sizes, parts.Select(part => part.Links.Count));
        Assert.Equal(names, parts.SelectMany(part => part.Links).Select(link => link.Name));
        Assert.All(parts, part => Assert.All(part.Links,
            link => Assert.Equal(link.Name, part.Text.Substring(link.Start, link.Length))));
        // Stacked, the pieces read as the one list: one caption, and a comma across each break.
        Assert.Equal("Page lists: " + string.Join(", ", names),
            string.Join(" ", parts.Select(part => part.Text)));
    }
}
