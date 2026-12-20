using LinkEngine.Rendering;
using Xunit;

namespace LinkEngine.Tests;

public class RenderGraphTests
{
    [Fact]
    public void Compile_Culls_Passes_Not_Contributing_To_Outputs()
    {
        var g = new RenderGraph { Name = "CullTest" };
        var a = g.CreateTexture(64, 64, RenderTextureFormat.RGBA8, "A");
        var b = g.CreateTexture(64, 64, RenderTextureFormat.RGBA8, "B");
        var unused = g.CreateTexture(64, 64, RenderTextureFormat.RGBA8, "Unused");
        var unusedInput = g.CreateTexture(32, 32, RenderTextureFormat.RGBA8, "UnusedInput");

        g.AddPass("WriteUnusedInput", p => p.WriteTexture(unusedInput));
        g.AddPass("Unused", p => { p.ReadTexture(unusedInput); p.WriteTexture(unused); });
        g.AddPass("WriteA", p => p.WriteTexture(a));
        g.AddPass("ReadAWriteB", p => { p.ReadTexture(a); p.WriteTexture(b); });
        g.MarkOutput(b);
        g.Compile();

        Assert.True(g.IsCompiled);
        Assert.False(g.DebugPasses.First(d => d.Name == "WriteA").Culled);
        Assert.False(g.DebugPasses.First(d => d.Name == "ReadAWriteB").Culled);
        Assert.True(g.DebugPasses.First(d => d.Name == "Unused").Culled);
        Assert.True(g.DebugPasses.First(d => d.Name == "WriteUnusedInput").Culled);
        var dbg = g.DebugPasses.First(d => d.Name == "ReadAWriteB");
        Assert.Contains("T:A", dbg.Reads);
        Assert.Contains("T:B", dbg.Writes);
    }

    [Fact]
    public void SideEffect_Passes_Survive_Even_When_Not_Connected_To_Output()
    {
        var g = new RenderGraph();
        var output = g.CreateTexture(64, 64, RenderTextureFormat.RGBA8, "Out");
        var shadow = g.CreateTexture(1024, 1024, RenderTextureFormat.Depth32F, "Shadow");
        g.AddPass("Shadow.Atlas", p => { p.WriteTexture(shadow); p.SetSideEffect(); });
        g.AddPass("Final", p => p.WriteTexture(output));
        g.MarkOutput(output);
        g.Compile();
        Assert.False(g.DebugPasses.First(d => d.Name == "Shadow.Atlas").Culled);
        Assert.True(g.DebugPasses.First(d => d.Name == "Shadow.Atlas").SideEffect);
        Assert.False(g.DebugPasses.First(d => d.Name == "Final").Culled);
    }

    [Fact]
    public void Latest_Producer_Before_A_Reader_Is_Used_For_Read_Write_Chains()
    {
        // A resource written by two passes: the consumer must depend on the most recent writer only, and earlier writes
        // are still needed when an intermediate pass reads the resource (regression for over-aggressive culling).
        var g = new RenderGraph();
        var depth = g.CreateTexture(640, 360, RenderTextureFormat.Depth32F, "SceneDepth");
        var output = g.CreateTexture(640, 360, RenderTextureFormat.RGBA8, "Color");
        g.AddPass("DepthPrepass", p => p.WriteTexture(depth));
        g.AddPass("Opaque", p => { p.ReadTexture(depth); p.WriteTexture(output); p.SetSideEffect(); });
        g.AddPass("DepthCopy", p => { p.ReadTexture(depth); p.WriteTexture(depth); });
        g.AddPass("Transparent", p => { p.ReadTexture(depth); p.WriteTexture(output); });
        g.MarkOutput(output);
        g.Compile();
        Assert.All(g.DebugPasses, d => Assert.False(d.Culled));
    }

    [Fact]
    public void Buffers_Can_Be_Created_Imported_And_Referenced()
    {
        var g = new RenderGraph();
        var buf = g.CreateBuffer(256, "Lights");
        var imported = g.ImportBuffer(7, 128, "External");
        var tex = g.ImportTexture(16, 16, RenderTextureFormat.RGBA8, 42, "ExtTex");
        g.AddPass("Compute", p => { p.ReadBuffer(buf); p.WriteBuffer(imported); p.ReadWriteTexture(tex); p.SetSideEffect(); });
        g.AddPass("Unused", p => { });
        g.Compile();
        Assert.Equal(256, g.GetBufferDesc(buf).Size);
        Assert.True(g.GetBufferDesc(imported).IsImported);
        Assert.Equal(42, g.GetTextureDesc(tex).ImportedTextureId);
        Assert.False(g.DebugPasses.First(d => d.Name == "Compute").Culled);
        Assert.True(g.DebugPasses.First(d => d.Name == "Unused").Culled);
        var dbg = g.DebugPasses.First(d => d.Name == "Compute");
        Assert.Contains("B:Lights", dbg.Reads);
        Assert.Contains("B:External", dbg.Writes);
        Assert.Contains("T:ExtTex", dbg.Reads);
        Assert.Contains("T:ExtTex", dbg.Writes);
    }

    [Fact]
    public void MarkOutput_After_Compile_Invalidates_Compilation()
    {
        var g = new RenderGraph();
        var t1 = g.CreateTexture(8, 8, RenderTextureFormat.RGBA8, "T1");
        var t2 = g.CreateTexture(8, 8, RenderTextureFormat.RGBA8, "T2");
        g.AddPass("P1", p => p.WriteTexture(t1));
        g.AddPass("P2", p => p.WriteTexture(t2));
        g.MarkOutput(t1);
        g.Compile();
        Assert.True(g.IsCompiled);
        Assert.True(g.DebugPasses.First(d => d.Name == "P2").Culled);
        g.MarkOutput(t2);
        Assert.False(g.IsCompiled);
        g.Compile();
        Assert.False(g.DebugPasses.First(d => d.Name == "P2").Culled);
    }
}
