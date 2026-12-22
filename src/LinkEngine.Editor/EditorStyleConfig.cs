namespace LinkEngine.Editor;

/// <summary>
/// Serializable editor appearance configuration (Preferences panel / ProjectSettings/EditorStyle.json): preset,
/// accent colour, font size, corner radius, density and the four font file paths. Mapped onto a
/// <see cref="PaperTheme"/> by <see cref="EditorPaperTheme.Create"/>.
/// </summary>
public sealed class EditorStyleConfig
{
    public string Preset { get; set; } = "Graphite";
    public string AccentHex { get; set; } = "#4C9AFF";
    public float FontSize { get; set; } = 16f;
    public float CornerRadius { get; set; } = 6f;
    public float Density { get; set; } = 1f;
    public string RegularFont { get; set; } = @"C:\Windows\Fonts\segoeui.ttf";
    public string BoldFont { get; set; } = @"C:\Windows\Fonts\segoeuib.ttf";
    public string MonoFont { get; set; } = @"C:\Windows\Fonts\consola.ttf";
    public string MonoBoldFont { get; set; } = @"C:\Windows\Fonts\consolab.ttf";
}
