using LinkEngine.Core;

namespace LinkEngine.Editor;

/// <summary>
/// Bridge between engine colour types and the UI layer's own colour type. Only the host needs these conversions:
/// the UI library never references LinkEngine.Core.
/// </summary>
public static class UiCompatExtensions
{
    public static UiColor ToUi(this Color4 c) => new(c.R, c.G, c.B, c.A);
    public static Color4 ToEngine(this UiColor c) => new(c.R, c.G, c.B, c.A);
}
