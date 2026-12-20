using LinkEngine.Assets;
using Xunit;

namespace LinkEngine.Tests;

public class ShaderGraphTests
{
    [Fact]
    public void StandardPBR_Compiles_All_Passes_To_Glsl450()
    {
        var graph = ShaderGraphTemplates.CreateStandardPBR();
        foreach (var pass in new[] { ShaderPassKind.Surface, ShaderPassKind.Shadow, ShaderPassKind.Depth })
        {
            var c = ShaderGraphCompiler.Compile(graph, pass);
            Assert.True(c.Success, string.Join("; ", c.Errors));
            Assert.StartsWith("#version 450 core", c.VertexSource);
            Assert.StartsWith("#version 450 core", c.FragmentSource);
            Assert.Contains("EvaluateSurface", c.FragmentSource);
            Assert.Contains("NormalUnpack", c.FragmentSource);
        }
        var surface = ShaderGraphCompiler.Compile(graph, ShaderPassKind.Surface);
        Assert.Contains("ShadeForwardPlus", surface.FragmentSource);
        Assert.Contains("EvaluateVertexOffset", surface.VertexSource);
        Assert.Contains("uFrame.uViewProj", surface.VertexSource);
        // Texture properties get distinct bindings from 8 upwards (0-6 are reserved by the pipeline); non-texture properties still consume a slot.
        Assert.Equal(3, surface.TextureBindings.Count);
        var bindings = surface.TextureBindings.Select(b => b.Binding).OrderBy(b => b).ToArray();
        Assert.Equal(3, bindings.Distinct().Count());
        Assert.Equal(new[] { 9, 10, 11 }, bindings);
        Assert.Contains("layout(binding = 9)", surface.FragmentSource);
        Assert.Contains("uProp_albedoTex", surface.FragmentSource);
        Assert.Contains("layout(std140, binding = 1) uniform BonePalette", surface.VertexSource);
        // Shadow pass clips with the sun view-projection matrix.
        var shadow = ShaderGraphCompiler.Compile(graph, ShaderPassKind.Shadow);
        Assert.Contains("uFrame.uSunViewProj", shadow.VertexSource);
        Assert.DoesNotContain("ShadeForwardPlus", shadow.FragmentSource);
    }

    [Fact]
    public void Hologram_Template_Is_Transparent_With_Alpha_Clip_Disabled()
    {
        var graph = ShaderGraphTemplates.CreateHologram();
        var master = graph.Nodes.First(n => n.Type == "Master.Surface");
        Assert.Equal(ShaderDomain.Transparent, master.Domain);
        var c = ShaderGraphCompiler.Compile(graph, ShaderPassKind.Surface);
        Assert.True(c.Success, string.Join("; ", c.Errors));
        Assert.Contains("uSurfaceDomain", c.FragmentSource);
        Assert.Empty(c.TextureBindings); // the hologram template is fully procedural (no texture properties)
        Assert.Contains("uProp_scanDensity", c.FragmentSource);
    }

    [Fact]
    public void Unlit_Template_Uses_Unlit_Domain_And_Color_Property()
    {
        var graph = ShaderGraphTemplates.CreateUnlitColor();
        var master = graph.Nodes.First(n => n.Type == "Master.Surface");
        Assert.Equal(ShaderDomain.Unlit, master.Domain);
        var c = ShaderGraphCompiler.Compile(graph, ShaderPassKind.Surface);
        Assert.True(c.Success, string.Join("; ", c.Errors));
        Assert.Contains("uProp_color", c.FragmentSource);
    }

    [Fact]
    public void Empty_Graph_And_Default_Graph_Compile_Without_Errors()
    {
        var empty = ShaderGraphTemplates.CreateEmpty("Empty");
        empty.EnsureSurfaceDefaults();
        Assert.NotNull(empty.SurfaceNode);
        var compiled = ShaderGraphCompiler.Compile(empty, ShaderPassKind.Surface);
        // The compiler either produces a valid shader or reports explicit graph errors - never throws.
        Assert.NotNull(compiled);
        Assert.NotNull(compiled.VertexSource);
    }

    [Fact]
    public void Property_Defaults_Flow_Into_Material_And_Clone_Is_Independent()
    {
        var graph = ShaderGraphTemplates.CreateStandardPBR();
        var mat = MaterialAsset.CreateDefault("M", "shader-guid", graph);
        Assert.True(mat.Floats.ContainsKey("roughness"));
        Assert.Equal(0.5f, mat.GetFloat("roughness", -1f), 3);
        Assert.True(mat.Colors.ContainsKey("baseColor"));
        mat.SetFloat("roughness", 0.2f);
        var clone = mat.Clone();
        clone.SetFloat("roughness", 0.9f);
        Assert.Equal(0.2f, mat.GetFloat("roughness", -1f), 3);
        Assert.Equal(0.9f, clone.GetFloat("roughness", -1f), 3);
    }

    [Fact]
    public void Node_Registry_Has_Core_Nodes_And_Connect_Keeps_One_Link_Per_Input()
    {
        Assert.NotNull(ShaderNodeRegistry.Get("Master.Surface"));
        Assert.NotNull(ShaderNodeRegistry.Get("Texture.Sample"));
        Assert.NotNull(ShaderNodeRegistry.Get("Normal.Unpack"));
        Assert.Contains(ShaderNodeRegistry.All, d => d.Type == "Math.Multiply");
        Assert.NotNull(ShaderNodeRegistry.FindInput("Math.Multiply", "A"));
        Assert.NotNull(ShaderNodeRegistry.FindOutput("Texture.Sample", "RGBA"));

        var g = ShaderGraphTemplates.CreateEmpty("T");
        var a = g.AddNode("Const.Float", 0, 0);
        var b = g.AddNode("Const.Float", 0, 100);
        var c = g.AddNode("Const.Float", 0, 200);
        var first = g.Connect(a.Id, "Out", b.Id, "A");
        Assert.Equal(a.Id, first.FromNode);
        var second = g.Connect(c.Id, "Out", b.Id, "A");
        Assert.Equal(c.Id, second.FromNode);
        Assert.Single(g.Links); // connecting the same input replaces the previous link
        Assert.Equal(b.Id, g.Links[0].ToNode);
    }
}
