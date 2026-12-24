using LinkEngine.UI.Foundation;

namespace LinkEngine.UI.Trellis;

/// <summary>
/// Semantic theme: surfaces, text, interaction, accent palette, editor/dock roles and metrics. A plain set of
/// properties with presets — hosts either use a preset, override properties or derive with <see cref="WithAccent"/>.
/// </summary>
public sealed class UiTheme
{
    public string Name { get; set; } = "Graphite";
    public bool IsLight { get; set; }
    public float BaseFontSize { get; set; } = 16f;
    public float SmallFontSize { get; set; } = 13f;
    public float HeaderFontSize { get; set; } = 19f;
    public float CornerRadius { get; set; } = 6f;
    public float Density { get; set; } = 1f;
    public float FontSmall => MathF.Max(10f, BaseFontSize - 3f);
    public float FontHeader => MathF.Max(12f, BaseFontSize + 3f);

    // surfaces
    public UiColor WindowBg { get; set; } = C("#10141A");
    public UiColor PanelBg { get; set; } = C("#181D25");
    public UiColor PanelAlt { get; set; } = C("#1E242E");
    public UiColor ToolbarBg { get; set; } = C("#1A2029");
    public UiColor PopupBg { get; set; } = C("#212834");
    public UiColor Border { get; set; } = C("#2B3441");
    public UiColor BorderSoft { get; set; } = C("#222A35");
    public UiColor BorderStrong { get; set; } = C("#3D495B");
    public UiColor Shadow { get; set; } = new(0f, 0f, 0f, 0.38f);
    public UiColor TooltipBg { get; set; } = new(0.07f, 0.09f, 0.12f, 0.96f);

    // text
    public UiColor Text { get; set; } = C("#E6EBF2");
    public UiColor TextDim { get; set; } = C("#96A3B5");
    public UiColor TextDisabled { get; set; } = C("#5B6779");

    // interaction
    public UiColor Hover { get; set; } = C("#252E3B");
    public UiColor Pressed { get; set; } = C("#2F3A4A");
    public UiColor InputBg { get; set; } = C("#11161D");
    public UiColor InputBorder { get; set; } = C("#303B4A");
    public UiColor InputFocus { get; set; } = C("#4C9AFF");
    public UiColor ButtonBg { get; set; } = C("#252E3B");
    public UiColor ButtonHover { get; set; } = C("#2E3948");
    public UiColor ButtonPressed { get; set; } = C("#1E2632");

    // palette
    public UiColor Accent { get; set; } = C("#4C9AFF");
    public UiColor AccentHover { get; set; } = C("#5FA7FF");
    public UiColor AccentSoft { get; set; } = new(0.298f, 0.604f, 1f, 0.22f);
    public UiColor Selection { get; set; } = new(0.298f, 0.604f, 1f, 0.30f);
    public UiColor SelectionSoft { get; set; } = new(0.298f, 0.604f, 1f, 0.14f);
    public UiColor Danger { get; set; } = C("#E5534B");
    public UiColor DangerSoft { get; set; } = new(0.898f, 0.325f, 0.294f, 0.20f);
    public UiColor Warning { get; set; } = C("#E3A341");
    public UiColor WarningSoft { get; set; } = new(0.89f, 0.64f, 0.255f, 0.20f);
    public UiColor Success { get; set; } = C("#4CC38A");
    public UiColor SuccessSoft { get; set; } = new(0.298f, 0.765f, 0.541f, 0.20f);

    // scrollbars
    public UiColor ScrollTrack { get; set; } = C("#11161C");
    public UiColor ScrollThumb { get; set; } = C("#3A4759");
    public UiColor ScrollThumbHover { get; set; } = C("#4B5B72");

    // docking workspace / editor surfaces
    public UiColor MenuBg { get; set; } = C("#1B212B");
    public UiColor TabBarBg { get; set; } = C("#151A21");
    public UiColor TabActiveBg { get; set; } = C("#1B222C");
    public UiColor TabHoverBg { get; set; } = C("#1E2530");
    public UiColor FloatingBg { get; set; } = C("#1B212A");
    public UiColor FloatingTitleBg { get; set; } = C("#232B36");
    public UiColor Splitter { get; set; } = C("#0B0E13");
    public UiColor SplitterHover { get; set; } = C("#4C9AFF");
    public UiColor NodeCanvasBg { get; set; } = C("#11151B");
    public UiColor NodeGrid { get; set; } = C("#1C222B");
    public UiColor LinkColor { get; set; } = C("#8FA3BF");
    public UiColor TimelineBg { get; set; } = C("#141920");

    /// <summary>Contrasting ink for content drawn on a solid accent / coloured fill.</summary>
    public UiColor InkOn(UiColor fill) => fill.Luminance > 0.62f ? new UiColor(0.04f, 0.07f, 0.12f, 1f) : UiColor.White;

    public static UiColor C(string hex) => UiColor.FromHex(hex);

    public static UiTheme Dark() => new();
    public static UiTheme Graphite() => new();

    public static UiTheme Midnight() => new()
    {
        Name = "Midnight",
        WindowBg = C("#0D0B1A"), PanelBg = C("#151326"), PanelAlt = C("#1B1830"), ToolbarBg = C("#17142A"), PopupBg = C("#1E1A36"),
        Border = C("#2E294F"), BorderSoft = C("#252040"), BorderStrong = C("#443C70"), Shadow = new(0, 0, 0, 0.45f),
        TooltipBg = new(0.05f, 0.04f, 0.10f, 0.96f),
        Text = C("#ECE9FF"), TextDim = C("#A29CC4"), TextDisabled = C("#68628C"),
        Hover = C("#252044"), Pressed = C("#2F2953"), InputBg = C("#0F0D1E"), InputBorder = C("#342E59"), InputFocus = C("#4C9AFF"),
        ButtonBg = C("#231E40"), ButtonHover = C("#2C2650"), ButtonPressed = C("#1C1834"),
        Accent = C("#4C9AFF"), AccentHover = C("#5FA7FF"),
        ScrollTrack = C("#100E1F"), ScrollThumb = C("#3A3363"), ScrollThumbHover = C("#4E4582"),
        MenuBg = C("#18152C"), TabBarBg = C("#110F20"), TabActiveBg = C("#1D1A34"), TabHoverBg = C("#221E3B"),
        FloatingBg = C("#17142B"), FloatingTitleBg = C("#1C1834"), Splitter = C("#0B0917"), SplitterHover = C("#4C9AFF"),
        NodeCanvasBg = C("#121022"), NodeGrid = new(1, 1, 1, 0.055f), LinkColor = C("#9D8CFF"), TimelineBg = C("#141126"),
    };

    public static UiTheme HighContrast() => new()
    {
        Name = "HighContrast",
        WindowBg = C("#050607"), PanelBg = C("#0C0E10"), PanelAlt = C("#121518"), ToolbarBg = C("#0E1013"), PopupBg = C("#14171B"),
        Border = C("#31373F"), BorderSoft = C("#23282E"), BorderStrong = C("#5A636E"), Shadow = new(0, 0, 0, 0.6f),
        TooltipBg = new(0.02f, 0.02f, 0.03f, 0.97f),
        Text = C("#FFFFFF"), TextDim = C("#B3BCC8"), TextDisabled = C("#697380"),
        Hover = C("#232930"), Pressed = C("#2E3640"), InputBg = C("#07090A"), InputBorder = C("#3A424C"), InputFocus = C("#4C9AFF"),
        ButtonBg = C("#1D2228"), ButtonHover = C("#2A313A"), ButtonPressed = C("#15191D"),
        Accent = C("#4C9AFF"), AccentHover = C("#5FA7FF"),
        ScrollTrack = C("#07090A"), ScrollThumb = C("#3A424C"), ScrollThumbHover = C("#57626F"),
        MenuBg = C("#101215"), TabBarBg = C("#08090B"), TabActiveBg = C("#16191D"), TabHoverBg = C("#1C2025"),
        FloatingBg = C("#0E1013"), FloatingTitleBg = C("#14171B"), Splitter = C("#040506"), SplitterHover = C("#4C9AFF"),
        NodeCanvasBg = C("#0A0C0E"), NodeGrid = new(1, 1, 1, 0.07f), LinkColor = C("#6BB6FF"), TimelineBg = C("#0B0D0F"),
    };

    public static UiTheme Light() => new()
    {
        Name = "Light", IsLight = true,
        WindowBg = C("#CFD6DF"), PanelBg = C("#EEF1F5"), PanelAlt = C("#E4E9EF"), ToolbarBg = C("#E7EBF1"), PopupBg = C("#FFFFFF"),
        Border = C("#C1CAD5"), BorderSoft = C("#D6DCE4"), BorderStrong = C("#A7B2C0"), Shadow = new(0.05f, 0.08f, 0.12f, 0.25f), TooltipBg = new(0.11f, 0.13f, 0.17f, 0.95f),
        Text = C("#1B2430"), TextDim = C("#5C6979"), TextDisabled = C("#9AA5B2"),
        Hover = C("#DFE5ED"), Pressed = C("#CFD7E2"), InputBg = C("#FFFFFF"), InputBorder = C("#BAC4D0"), InputFocus = C("#2F7FE0"),
        ButtonBg = C("#E5EAF0"), ButtonHover = C("#DAE1EA"), ButtonPressed = C("#CAD3DF"),
        Accent = C("#2F7FE0"), AccentHover = C("#3D8BEA"), AccentSoft = new(0.184f, 0.498f, 0.878f, 0.16f),
        Selection = new(0.184f, 0.498f, 0.878f, 0.24f), SelectionSoft = new(0.184f, 0.498f, 0.878f, 0.14f),
        Danger = C("#D1453C"), Warning = C("#C98A1E"), Success = C("#2F9E6B"),
        DangerSoft = new(0.82f, 0.27f, 0.235f, 0.16f), WarningSoft = new(0.79f, 0.54f, 0.12f, 0.16f), SuccessSoft = new(0.184f, 0.62f, 0.42f, 0.16f),
        ScrollTrack = C("#DCE2E9"), ScrollThumb = C("#AEB9C7"), ScrollThumbHover = C("#8D9AAB"),
        MenuBg = C("#F7F9FB"), TabBarBg = C("#DDE3EB"), TabActiveBg = C("#EEF1F5"), TabHoverBg = C("#D3DAE3"),
        FloatingBg = C("#EEF1F5"), FloatingTitleBg = C("#E2E7EE"),
        Splitter = C("#C2CBD6"), SplitterHover = C("#2F7FE0"),
        NodeCanvasBg = C("#E8ECF1"), NodeGrid = C("#D5DCE4"), LinkColor = C("#6F7F93"), TimelineBg = C("#E9EDF2"),
    };

    /// <summary>Built-in preset by name ("Graphite" default, "Light", "Midnight", "HighContrast").</summary>
    public static UiTheme Preset(string name) => (name ?? "").Trim().ToLowerInvariant() switch
    {
        "light" => Light(),
        "midnight" => Midnight(),
        "highcontrast" or "high contrast" or "high-contrast" => HighContrast(),
        _ => Graphite(),
    };

    /// <summary>Applies an accent colour (accent / hover / soft / selection / input focus) and returns this theme.</summary>
    public UiTheme WithAccent(UiColor accent)
    {
        Accent = accent;
        AccentHover = new UiColor(MathF.Min(1f, accent.R + 0.10f), MathF.Min(1f, accent.G + 0.10f), MathF.Min(1f, accent.B + 0.10f), 1f);
        AccentSoft = new UiColor(accent.R, accent.G, accent.B, IsLight ? 0.16f : 0.22f);
        Selection = new UiColor(accent.R, accent.G, accent.B, IsLight ? 0.24f : 0.30f);
        SelectionSoft = new UiColor(accent.R, accent.G, accent.B, 0.14f);
        InputFocus = accent;
        SplitterHover = accent;
        return this;
    }
}
