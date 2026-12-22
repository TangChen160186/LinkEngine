using LinkEngine.UI.Core;

namespace LinkEngine.UI.Paper;

// Overlays are plain elements on the overlay layer — no popup manager, no queues: the caller declares them every frame
// while its own state says they are open (see the Paper.Demo app and the Dropdown widget).
public sealed partial class PaperUi
{
    /// <summary>
    /// Full-viewport transparent shield on the overlay layer. It hit-tests above regular content, so it blocks hover and
    /// clicks to everything beneath it; an optional press handler runs on left press (e.g. dismiss a menu or dialog).
    /// <paramref name="dim"/> optionally tints the backdrop with black at that opacity.
    /// </summary>
    public UiBuilder Backdrop(string id, Action onPress = null, float dim = 0f)
    {
        HasBackdrop = true; BackdropDeclared = true;
        var b = Box(id).Position(0, 0).Width(UnitValue.Percentage(100)).Height(UnitValue.Percentage(100)).Layer(LayerOverlay).MoveToRoot();
        if (dim > 0f) b.BackgroundColor(new UiColor(0f, 0f, 0f, Math.Clamp(dim, 0f, 1f)));
        if (onPress != null) b.OnPress(onPress);
        return b;
    }

    /// <summary>
    /// Floating panel on the overlay layer, positioned in screen coordinates from the root. Styled with the theme's popup
    /// surface (background, border, rounding, shadow, clipping); width is explicit, height is auto (content) unless given.
    /// Chain padding / gap / children like any column.
    /// </summary>
    public UiBuilder PopupPanel(string id, float x, float y, float width, UnitValue? height = null)
    {
        var t = Theme;
        var b = Column(id).Layer(LayerOverlay).Position(x, y).Width(width).MoveToRoot();
        if (height.HasValue) b.Height(height.Value);
        b.BackgroundColor(t.PopupBg).Border(t.BorderStrong, 1f).Rounded(t.CornerRadius + 2f).BoxShadow(t.Shadow, 14f, 0f, 4f).Clip();
        return b;
    }

    /// <summary>
    /// Menu / command row widget: optional icon, label, stretch spacer, shortcut text and check mark, with hover and
    /// active states and colour transitions. Disabled rows ignore input. <paramref name="onInvoke"/> fires on click
    /// (the caller closes its overlay state there).
    /// </summary>
    public UiBuilder MenuItem(string id, int intId, string label, Action onInvoke, string shortcut = null, string icon = null, bool enabled = true, bool checkedFlag = false, float height = 26f)
    {
        var t = Theme;
        var row = Row(id, intId).Height(height).Padding(8, 0).Gap(8).Rounded(4).AlignItems(UiAlign.Center)
            .BackgroundColor(UiColor.Transparent).TextColor(enabled ? t.Text : t.TextDisabled);
        row.Hovered.BackgroundColor(enabled ? t.Hover : UiColor.Transparent).End();
        row.Active.BackgroundColor(enabled ? t.Pressed : UiColor.Transparent).End();
        if (!enabled) row.Disabled().IsNotInteractable();
        else if (onInvoke != null) row.OnClick(onInvoke);
        using (row.Enter())
        {
            if (!string.IsNullOrEmpty(icon)) Box("icon", 0).Size(14).Icon(icon, 14, enabled ? t.Text : t.TextDisabled).IsNotInteractable();
            Box("label", 0).Text(label ?? "").FontSize(t.FontSmall + 0.5f).TextColor(enabled ? t.Text : t.TextDisabled).IsNotInteractable();
            Box("spring", 0).Width(UnitValue.Stretch()).Height(1).IsNotInteractable();
            if (!string.IsNullOrEmpty(shortcut)) Box("shortcut", 0).Text(shortcut).FontSize(t.FontSmall - 0.5f).TextColor(t.TextDim).IsNotInteractable();
            if (checkedFlag) Box("check", 0).Size(12).Icon("check", 12, t.Accent).IsNotInteractable();
        }
        return row;
    }
}
