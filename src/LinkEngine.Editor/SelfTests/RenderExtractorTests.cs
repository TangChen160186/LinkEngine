using LinkEngine.Assets;
using LinkEngine.Runtime;
using LinkEngine.Scene;
using Xunit;
using LScene = LinkEngine.Scene.Scene;

namespace LinkEngine.Tests;

public class RenderExtractorTests
{
    private static int RenderableCount(LScene scene) => SceneRenderExtractor.Extract(scene, null, 16f / 9f).Renderables.Count;

    [Fact]
    public void Render_Extractor_Respects_Enabled_Flags_On_MeshFilter_And_MeshRenderer()
    {
        var scene = new LScene();
        var go = scene.CreateGameObject("Box");
        var mf = go.AddComponent<MeshFilter>(); mf.SetBuiltin(BuiltinMesh.Cube);
        var mr = go.AddComponent<MeshRenderer>();
        Assert.Equal(1, RenderableCount(scene));
        Assert.True(go.TryGetLocalRenderBounds(out _));

        // disabling the MeshFilter hides the mesh from rendering, viewport picking and framing bounds (Unity behaviour)
        mf.Enabled = false;
        Assert.Equal(0, RenderableCount(scene));
        Assert.False(go.TryGetLocalRenderBounds(out _));
        mf.Enabled = true;
        Assert.Equal(1, RenderableCount(scene));
        Assert.True(go.TryGetLocalRenderBounds(out _));

        // disabling the MeshRenderer also hides it
        mr.Enabled = false;
        Assert.Equal(0, RenderableCount(scene));
        Assert.False(go.TryGetLocalRenderBounds(out _));
        mr.Enabled = true;
        Assert.Equal(1, RenderableCount(scene));

        // an inactive GameObject is skipped as well
        go.SetActive(false);
        Assert.Equal(0, RenderableCount(scene));
        go.SetActive(true);
        Assert.Equal(1, RenderableCount(scene));

        // disabled lights are excluded from the snapshot too
        var lightGo = scene.CreateGameObject("Lamp");
        var light = lightGo.AddComponent<Light>();
        Assert.Equal(1, SceneRenderExtractor.Extract(scene, null, 1f).Lights.Count);
        light.Enabled = false;
        Assert.Equal(0, SceneRenderExtractor.Extract(scene, null, 1f).Lights.Count);
    }
}
