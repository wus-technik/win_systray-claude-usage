namespace ClaudeUsageTray.Core;

/// <summary>Keeps a dialog on its screen. Pixels in, pixels out; the dialog only applies the answer.</summary>
public static class DialogFit
{
    /// <summary>The height for a dialog's flexible part: what its content asks for, but no more than
    /// the available height leaves beside the fixed chrome around it. Never negative.</summary>
    public static int Height(int contentHeight, int chromeHeight, int availableHeight)
        => Math.Min(contentHeight, Math.Max(0, availableHeight - chromeHeight));

    /// <summary>Where a span must start to lie inside an area, along one axis. One longer than the
    /// area starts where the area does.</summary>
    public static int Position(int start, int length, int areaStart, int areaLength)
        => Math.Max(areaStart, Math.Min(start, areaStart + areaLength - length));
}
