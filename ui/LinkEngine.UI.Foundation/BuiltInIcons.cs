namespace LinkEngine.UI.Foundation;

/// <summary>
/// The built-in "LE Line" icon family: every glyph is authored as data on a 24x24 grid (2-unit round stroke,
/// optical centre at 12,12). Registered into <see cref="UiIconRegistry.Default"/>; users can add or replace icons
/// on their own registry via <c>ui.RegisterIcon(name, b => b.Line(...).Circle(...))</c>.
/// </summary>
public static class BuiltInIcons
{
    public static readonly string[] Names =
    {
        "hand", "move", "rotate", "scale", "transform", "local", "snap", "grid", "stats", "camera",
        "light", "sun", "mesh", "cube", "sphere", "capsulecollider", "boxcollider", "spherecollider", "rigidbody", "physics",
        "gameplay", "component", "gamepad", "game", "scene", "texture", "material", "shader", "shadergraph", "animator",
        "script", "folder", "folder-open", "folder-plus", "save", "copy", "cut", "paste", "trash", "duplicate",
        "settings", "inspector", "hierarchy", "console", "rendering", "info", "warning", "error", "success", "lock",
        "eye", "eye-off", "search", "plus", "minus", "close", "check", "refresh", "locate", "dock",
        "float", "max", "play", "pause", "step", "stop", "chevron-down", "chevron-up", "chevron-left", "chevron-right",
        "frame-first", "frame-prev", "frame-next", "frame-last", "key-add",
        "tag", "layers", "record",
    };

    private static bool _registeredDefault;

    /// <summary>Registers the family into <paramref name="registry"/> (idempotent per registry).</summary>
    public static void Register(UiIconRegistry registry)
    {
        if (registry == null) return;
        void Add(string name, Action<UiIconBuilder> build) => registry.Register(name, build);

        // ---- navigation
        Add("chevron-down", b => b.Poly(6, 9, 12, 15, 18, 9));
        Add("chevron-up", b => b.Poly(6, 15, 12, 9, 18, 15));
        Add("chevron-right", b => b.Poly(9, 6, 15, 12, 9, 18));
        Add("chevron-left", b => b.Poly(15, 6, 9, 12, 15, 18));
        // ---- transport (solid)
        Add("play", b => b.Triangle(8, 4, 20, 12, 8, 20));
        Add("pause", b => b.FillRoundRect(7, 4.5f, 3.4f, 15, 1.3f).FillRoundRect(13.6f, 4.5f, 3.4f, 15, 1.3f));
        Add("stop", b => b.FillRoundRect(5.5f, 5.5f, 13, 13, 2.4f));
        Add("step", b => b.Triangle(5, 4.5f, 15, 12, 5, 19.5f).FillRoundRect(17, 4.5f, 2.5f, 15, 1.1f));
        Add("frame-first", b => b.FillRoundRect(3.2f, 4.8f, 2.4f, 14.4f, 1f)
            .Triangle(16.4f, 4.8f, 7.4f, 12, 16.4f, 19.2f).Triangle(21.8f, 4.8f, 12.8f, 12, 21.8f, 19.2f));
        Add("frame-prev", b => b.FillRoundRect(4f, 4.8f, 2.4f, 14.4f, 1f).Triangle(19.6f, 4.8f, 8f, 12, 19.6f, 19.2f));
        Add("frame-next", b => b.Triangle(4.4f, 4.8f, 16f, 12, 4.4f, 19.2f).FillRoundRect(17.6f, 4.8f, 2.4f, 14.4f, 1f));
        Add("frame-last", b => b.Triangle(2.2f, 4.8f, 11.2f, 12, 2.2f, 19.2f).Triangle(8.2f, 4.8f, 17.2f, 12, 8.2f, 19.2f).FillRoundRect(18.4f, 4.8f, 2.4f, 14.4f, 1f));
        Add("key-add", b => b.Triangle(9.2f, 3.4f, 16.8f, 11f, 9.2f, 18.6f).Triangle(9.2f, 3.4f, 1.6f, 11f, 9.2f, 18.6f)
            .FillRoundRect(17.4f, 17.9f, 5.4f, 1.9f, 0.9f).FillRoundRect(19.15f, 16.15f, 1.9f, 5.4f, 0.9f));
        Add("record", b => b.Dot(12, 12, 6.2f));
        // ---- basic
        Add("plus", b => b.Line(5, 12, 19, 12).Line(12, 5, 12, 19));
        Add("minus", b => b.Line(5, 12, 19, 12));
        Add("close", b => b.Line(6, 6, 18, 18).Line(18, 6, 6, 18));
        Add("check", b => b.Poly(5, 12.5f, 10, 17.5f, 19, 7));
        Add("search", b => b.Circle(10.5f, 10.5f, 6.4f).Line(15.4f, 15.4f, 19.6f, 19.6f));
        // ---- scene tools
        Add("hand", b => b.FillRoundRect(7.2f, 10.8f, 12.2f, 9.6f, 3.4f)
            .FillRoundRect(8.3f, 4.4f, 2.3f, 9f, 1.15f).FillRoundRect(11.2f, 3.3f, 2.3f, 10f, 1.15f).FillRoundRect(14.1f, 4f, 2.3f, 9.3f, 1.15f).FillRoundRect(16.9f, 6.6f, 2.2f, 7f, 1.1f)
            .Line(8.3f, 13.2f, 5.6f, 16.4f, 2.7f));
        Add("move", b => b.Line(12, 4.6f, 12, 19.4f).Line(4.6f, 12, 19.4f, 12)
            .Poly(9, 7.4f, 12, 4.4f, 15, 7.4f).Poly(9, 16.6f, 12, 19.6f, 15, 16.6f)
            .Poly(7.4f, 9, 4.4f, 12, 7.4f, 15).Poly(16.6f, 9, 19.6f, 12, 16.6f, 15));
        Add("rotate", b => b.Arc(12, 12.4f, 7.8f, 340, 630).Line(12, 4.6f, 9.2287f, 6.2f).Line(12, 4.6f, 9.2287f, 3.0f));
        Add("refresh", b => b.Arc(12, 12, 7.6f, -55, 55).Arc(12, 12, 7.6f, 125, 235)
            .Line(16.36f, 18.23f, 17.8392f, 15.0579f).Line(16.36f, 18.23f, 19.8467f, 17.9250f)
            .Line(7.64f, 5.77f, 6.1608f, 8.9421f).Line(7.64f, 5.77f, 4.1533f, 6.0750f));
        Add("scale", b => b.Line(10.8f, 13.2f, 19.4f, 4.6f).Poly(14.6f, 4.6f, 19.4f, 4.6f, 19.4f, 9.4f).RoundRect(4, 14, 6.2f, 6.2f, 1.8f));
        Add("transform", b => b.RoundRect(5, 5, 14, 14, 2.2f)
            .FillRoundRect(3.3f, 3.3f, 3.4f, 3.4f, 1f).FillRoundRect(17.3f, 3.3f, 3.4f, 3.4f, 1f)
            .FillRoundRect(3.3f, 17.3f, 3.4f, 3.4f, 1f).FillRoundRect(17.3f, 17.3f, 3.4f, 3.4f, 1f));
        Add("local", b => b.Circle(12, 12, 5.4f, 1.9f).Dot(12, 12, 1.5f)
            .Line(12, 2.8f, 12, 5.2f, 1.9f).Line(12, 18.8f, 12, 21.2f, 1.9f).Line(2.8f, 12, 5.2f, 12, 1.9f).Line(18.8f, 12, 21.2f, 12, 1.9f));
        Add("snap", b => b.Line(7, 6, 7, 13).Line(17, 6, 17, 13).Arc(12, 13, 5, 180, 0).Line(4.8f, 6, 9.2f, 6, 2.2f).Line(14.8f, 6, 19.2f, 6, 2.2f));
        // ---- scene actors & assets
        Add("camera", b => b.RoundRect(3, 5.8f, 12.6f, 12.4f, 2.6f).Poly(16.6f, 10f, 21, 7f, 21, 17f, 16.6f, 14f, 16.6f, 10f));
        Add("light", b =>
        {
            b.Circle(12, 12, 4.2f);
            for (int i = 0; i < 8; i++) { float a = i * MathF.PI / 4f; b.Line(12 + MathF.Cos(a) * 6.4f, 12 + MathF.Sin(a) * 6.4f, 12 + MathF.Cos(a) * 8.8f, 12 + MathF.Sin(a) * 8.8f); }
        });
        Add("sun", b =>
        {
            b.Dot(12, 12, 3);
            for (int i = 0; i < 8; i++) { float a = i * MathF.PI / 4f; b.Line(12 + MathF.Cos(a) * 6.2f, 12 + MathF.Sin(a) * 6.2f, 12 + MathF.Cos(a) * 8.8f, 12 + MathF.Sin(a) * 8.8f); }
        });
        Add("mesh", b => b.Poly(12, 3, 19.5f, 7.4f, 19.5f, 16.6f, 12, 21, 4.5f, 16.6f, 4.5f, 7.4f, 12, 3)
            .Poly(4.5f, 7.4f, 12, 11.8f, 19.5f, 7.4f).Line(12, 11.8f, 12, 21));
        void Cube(UiIconBuilder b) => b
            .Triangle(12, 3.2f, 19.4f, 7.4f, 12, 11.6f, 0.24f).Triangle(12, 3.2f, 12, 11.6f, 4.6f, 7.4f, 0.24f)
            .Triangle(4.6f, 7.4f, 12, 11.6f, 12, 20.8f, 0.38f).Triangle(4.6f, 7.4f, 12, 20.8f, 4.6f, 16.6f, 0.38f)
            .Triangle(12, 11.6f, 19.4f, 7.4f, 19.4f, 16.6f, 0.52f).Triangle(12, 11.6f, 19.4f, 16.6f, 12, 20.8f, 0.52f)
            .Poly(12, 3.2f, 19.4f, 7.4f, 19.4f, 16.6f, 12, 20.8f, 4.6f, 16.6f, 4.6f, 7.4f, 12, 3.2f)
            .Poly(4.6f, 7.4f, 12, 11.6f, 19.4f, 7.4f).Line(12, 11.6f, 12, 20.8f);
        Add("cube", Cube); Add("boxcollider", Cube);
        void Sphere(UiIconBuilder b) => b.Dot(12, 12, 8.3f, 0.32f).Circle(12, 12, 8.3f);
        Add("sphere", Sphere); Add("spherecollider", Sphere);
        Add("capsulecollider", b => b.RoundRect(6.4f, 3.4f, 11.2f, 17.2f, 5.6f));
        Add("rigidbody", b => b.Circle(12, 5.2f, 2.5f).Poly(8.2f, 9, 15.8f, 9, 19.4f, 20.4f, 4.6f, 20.4f, 8.2f, 9));
        Add("physics", b => b.Poly(13.6f, 2.6f, 5.6f, 13.6f, 11, 13.6f, 9.6f, 21.4f, 18.4f, 10.4f, 13, 10.4f, 13.6f, 2.6f));
        Add("gameplay", b => b.Circle(12, 12, 8.4f).Circle(12, 12, 4.3f).Dot(12, 12, 1.5f));
        Add("component", b => b.Poly(12, 3.4f, 20.4f, 7.8f, 12, 12.2f, 3.6f, 7.8f, 12, 3.4f).Poly(3.6f, 11.8f, 12, 16.2f, 20.4f, 11.8f).Poly(3.6f, 15.8f, 12, 20.2f, 20.4f, 15.8f));
        Add("gamepad", b => b.RoundRect(2.6f, 6.8f, 18.8f, 10.6f, 4.4f).Line(7, 10.6f, 7, 14.4f, 1.9f).Line(5.1f, 12.5f, 8.9f, 12.5f, 1.9f).Dot(15.4f, 11.5f, 1.25f).Dot(17.8f, 13.9f, 1.25f));
        Add("game", b => b.RoundRect(3, 5, 18, 14, 3).Triangle(10.2f, 8.4f, 16.2f, 12, 10.2f, 15.6f));
        Add("scene", b => b.RoundRect(3.4f, 8.2f, 17.2f, 11.6f, 2.2f).Poly(3.6f, 8.2f, 6.1f, 4.4f, 20.4f, 4.4f, 17.9f, 8.2f, 3.6f, 8.2f).Line(9, 4.6f, 7.5f, 8, 1.8f).Line(14.2f, 4.6f, 12.7f, 8, 1.8f));
        void Image(UiIconBuilder b) => b.RoundRect(3, 4.4f, 18, 15.2f, 2.4f).Dot(8.6f, 9.4f, 1.6f).Poly(4.2f, 17.6f, 9.4f, 12.2f, 13.6f, 16.2f, 16.4f, 13.6f, 20, 17.4f);
        Add("texture", Image); Add("rendering", Image);
        Add("material", b => b.Circle(12, 14, 6).Line(12, 3.2f, 7.0f, 10.7f).Line(12, 3.2f, 17.0f, 10.7f));
        Add("shader", b => b.Poly(7.4f, 4, 16.6f, 4, 20.6f, 9.2f, 12, 20.4f, 3.4f, 9.2f, 7.4f, 4).Line(4.2f, 9.2f, 19.8f, 9.2f, 1.8f).Line(7.6f, 4.4f, 10, 9.2f, 1.7f).Line(16.4f, 4.4f, 14, 9.2f, 1.7f));
        Add("animator", b => b.Dot(5.8f, 12, 2.6f).Dot(18, 6.4f, 2.6f).Dot(18, 17.6f, 2.6f).Line(8.2f, 11, 15.8f, 7.4f, 1.9f).Line(8.2f, 13, 15.8f, 16.6f, 1.9f));
        // ---- files & editing
        Add("folder", b => b.Poly(3.2f, 19.2f, 3.2f, 6.6f, 8.8f, 6.6f, 10.6f, 4.2f, 17.4f, 4.2f, 20.8f, 7.4f, 20.8f, 19.2f, 3.2f, 19.2f));
        Add("folder-open", b => b.Poly(3.2f, 9.4f, 3.2f, 6.6f, 8.8f, 6.6f, 10.6f, 4.2f, 17.4f, 4.2f, 20.4f, 7.2f, 20.4f, 9.4f).Poly(3.2f, 19.2f, 5.4f, 9.6f, 21.2f, 9.6f, 19, 19.2f, 3.2f, 19.2f));
        Add("folder-plus", b => b.Poly(3.2f, 19.2f, 3.2f, 6.6f, 8.8f, 6.6f, 10.6f, 4.2f, 17.4f, 4.2f, 20.8f, 7.4f, 20.8f, 19.2f, 3.2f, 19.2f).Line(12, 10.4f, 12, 15.8f).Line(9.3f, 13.1f, 14.7f, 13.1f));
        Add("save", b => b.RoundRect(4, 4, 16, 16, 2.6f).RoundRect(8.4f, 4.2f, 6.6f, 4.8f, 1f).RoundRect(8, 11.4f, 8, 8.6f, 1.2f));
        void Copy(UiIconBuilder b) => b.RoundRect(3.5f, 3.5f, 12, 12, 2.4f).FillRoundRect(8.5f, 8.5f, 12, 12, 2.4f, 0.30f).RoundRect(8.5f, 8.5f, 12, 12, 2.4f);
        Add("copy", Copy); Add("duplicate", Copy);
        Add("cut", b => b.Circle(6.4f, 6.6f, 2.7f, 1.9f).Circle(6.4f, 17.4f, 2.7f, 1.9f).Line(8.7f, 8.4f, 20.4f, 18.4f).Line(8.7f, 15.6f, 20.4f, 5.6f));
        Add("paste", b => b.RoundRect(4.5f, 5.2f, 15, 15.6f, 2.4f).FillRoundRect(8.4f, 2.8f, 7.2f, 4.4f, 1.5f).Line(8.4f, 11, 15.4f, 11, 1.8f).Line(8.4f, 15, 13.4f, 15, 1.8f));
        Add("trash", b => b.Line(4, 6.6f, 20, 6.6f).Poly(9.2f, 6.6f, 9.8f, 4.2f, 14.2f, 4.2f, 14.8f, 6.6f).Poly(5.8f, 6.6f, 6.8f, 19.4f, 17.2f, 19.4f, 18.2f, 6.6f).Line(10, 10.2f, 10.3f, 16, 1.8f).Line(14, 10.2f, 13.7f, 16, 1.8f));
        Add("script", b => b.Poly(5.4f, 20.8f, 5.4f, 3.2f, 13.8f, 3.2f, 18.8f, 8.2f, 18.8f, 20.8f, 5.4f, 20.8f).Poly(13.8f, 3.2f, 13.8f, 8.2f, 18.8f, 8.2f).Poly(9.2f, 12.8f, 11.8f, 15.2f, 9.2f, 17.6f, 1.7f).Line(13.2f, 17.6f, 15.8f, 17.6f, 1.7f));
        static UiIconBuilder Eye(UiIconBuilder b) => b.Arc(12, 16.2f, 9.8f, 205.4f, 334.6f).Arc(12, 7.8f, 9.8f, 25.4f, 154.6f).Circle(12, 12, 3.2f, 1.9f).Dot(12, 12, 1.3f);
        Add("eye", b => Eye(b));
        Add("eye-off", b => Eye(b).Line(4, 4, 20, 20, 2.0f));
        Add("lock", b => b.RoundRect(4.5f, 9.6f, 15, 10.4f, 2.6f).Arc(12, 9.6f, 4.8f, 180, 360).Dot(12, 14.6f, 1.5f));
        // ---- panels & status
        Add("settings", b =>
        {
            b.Circle(12, 12, 5.6f, 2.0f).Circle(12, 12, 2.4f, 1.8f);
            for (int i = 0; i < 8; i++)
            {
                float a = i * MathF.PI / 4f + MathF.PI / 8f;
                b.Line(12 + MathF.Cos(a) * 5.8f, 12 + MathF.Sin(a) * 5.8f, 12 + MathF.Cos(a) * 7.7f, 12 + MathF.Sin(a) * 7.7f, 2.8f);
            }
        });
        Add("inspector", b => b.Line(4, 6.6f, 12.7f, 6.6f).Line(17.3f, 6.6f, 20, 6.6f).Circle(15, 6.6f, 2.2f, 1.8f)
            .Line(4, 12, 6.2f, 12).Line(10.6f, 12, 20, 12).Circle(8.4f, 12, 2.2f, 1.8f).Line(4, 17.4f, 11.2f, 17.4f).Line(15.6f, 17.4f, 20, 17.4f).Circle(13.4f, 17.4f, 2.2f, 1.8f));
        Add("hierarchy", b => b.RoundRect(8.4f, 3.2f, 7.2f, 4.8f, 1.4f).Line(12, 8, 12, 11.8f).Line(5.9f, 11.8f, 18.1f, 11.8f).Line(5.9f, 11.8f, 5.9f, 14.8f).Line(18.1f, 11.8f, 18.1f, 14.8f).RoundRect(3.2f, 14.8f, 5.4f, 5.4f, 1.3f).RoundRect(15.4f, 14.8f, 5.4f, 5.4f, 1.3f));
        Add("console", b => b.RoundRect(3, 4.2f, 18, 15.6f, 2.4f).Poly(7.4f, 9.4f, 10.8f, 12.2f, 7.4f, 15f).Line(13.2f, 15f, 16.6f, 15f, 1.9f));
        Add("shadergraph", b => b.RoundRect(3, 4, 7.2f, 5.6f, 1.5f).RoundRect(13.8f, 4, 7.2f, 5.6f, 1.5f).RoundRect(8.4f, 14.4f, 7.2f, 5.6f, 1.5f).Line(10.2f, 6.8f, 13.8f, 6.8f, 1.8f).Line(12, 6.8f, 12, 14.4f, 1.8f));
        Add("info", b => b.Circle(12, 12, 8.4f).Dot(12, 7.9f, 1.3f).Line(12, 11, 12, 16.4f, 2.0f));
        Add("warning", b => b.Poly(12, 4.2f, 20.6f, 19.4f, 3.4f, 19.4f, 12, 4.2f).Line(12, 9.6f, 12, 14, 2.0f).Dot(12, 17, 1.25f));
        Add("error", b => b.Circle(12, 12, 8.4f).Line(8.9f, 8.9f, 15.1f, 15.1f, 2.0f).Line(15.1f, 8.9f, 8.9f, 15.1f, 2.0f));
        Add("success", b => b.Circle(12, 12, 8.4f).Poly(8.2f, 12.3f, 11, 15.2f, 16.4f, 8.9f));
        Add("stats", b => b.FillRoundRect(4.4f, 12.8f, 3.6f, 7.2f, 1.1f).FillRoundRect(10.2f, 8.4f, 3.6f, 11.6f, 1.1f).FillRoundRect(16, 4, 3.6f, 16, 1.1f));
        Add("grid", b => b.RoundRect(4, 4, 16, 16, 2.4f).Line(9.33f, 4.3f, 9.33f, 19.7f, 1.6f).Line(14.67f, 4.3f, 14.67f, 19.7f, 1.6f).Line(4.3f, 9.33f, 19.7f, 9.33f, 1.6f).Line(4.3f, 14.67f, 19.7f, 14.67f, 1.6f));
        Add("locate", b => b.Circle(12, 12, 5.6f, 1.9f).Dot(12, 12, 1.5f).Line(12, 3, 12, 6.2f, 1.9f).Line(12, 17.8f, 12, 21, 1.9f).Line(3, 12, 6.2f, 12, 1.9f).Line(17.8f, 12, 21, 12, 1.9f));
        Add("dock", b => b.RoundRect(3, 4, 18, 16, 2.4f).Line(14.6f, 4.4f, 14.6f, 19.6f, 1.8f).FillRoundRect(15.8f, 5.6f, 4, 12.8f, 1.2f, 0.5f));
        Add("float", b => b.RoundRect(3.4f, 4.4f, 12.2f, 10.6f, 2.2f).FillRoundRect(8.4f, 9, 12.2f, 10.6f, 2.2f, 0.28f).RoundRect(8.4f, 9, 12.2f, 10.6f, 2.2f));
        Add("max", b => b.Poly(9, 4, 4, 4, 4, 9).Poly(15, 4, 20, 4, 20, 9).Poly(20, 15, 20, 20, 15, 20).Poly(9, 20, 4, 20, 4, 15));
        Add("tag", b => b.Poly(3.6f, 12.4f, 11.6f, 4.4f, 20.4f, 4.4f, 20.4f, 13.2f, 12.4f, 21.2f, 3.6f, 12.4f).Circle(16.2f, 8.6f, 1.5f));
        Add("layers", b => b.Poly(12, 3.6f, 20.8f, 8, 12, 12.4f, 3.2f, 8, 12, 3.6f).Poly(3.2f, 12, 12, 16.4f, 20.8f, 12).Poly(3.2f, 16, 12, 20.4f, 20.8f, 16));
    }

    /// <summary>Ensures <see cref="UiIconRegistry.Default"/> contains the built-in family (called once on first use).</summary>
    public static UiIconRegistry EnsureDefault()
    {
        if (!_registeredDefault)
        {
            _registeredDefault = true;
            Register(UiIconRegistry.Default);
        }
        return UiIconRegistry.Default;
    }
}
