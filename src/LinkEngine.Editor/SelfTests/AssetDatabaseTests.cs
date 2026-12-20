using System.Numerics;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.Scene;
using Xunit;
using LScene = LinkEngine.Scene.Scene;

namespace LinkEngine.Tests;

public class AssetDatabaseTests : IDisposable
{
    private readonly string _root;

    public AssetDatabaseTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "LinkEngineTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_root, "Assets"));
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    private string WriteTestTexture(string name = "Grad.png")
    {
        string dir = Path.Combine(_root, "Assets", "Textures"); Directory.CreateDirectory(dir);
        var img = new RawImage(256, 128);
        for (int y = 0; y < 128; y++)
            for (int x = 0; x < 256; x++)
            {
                int o = (y * 256 + x) * 4;
                img.RGBA[o] = (byte)(x); img.RGBA[o + 1] = (byte)(y * 2); img.RGBA[o + 2] = 120; img.RGBA[o + 3] = 255;
            }
        string path = Path.Combine(dir, name); ImageUtil.SavePng(path, img);
        return path;
    }

    [Fact]
    public void Scan_Imports_Texture_Artifacts_Mips_Thumbnail_And_Is_Idempotent()
    {
        WriteTestTexture();
        var db = AssetDatabase.Open(_root, scan: true);
        Assert.Single(db.MainAssets);
        var info = db.MainAssets[0];
        Assert.Equal(AssetType.Texture, info.Type);
        Assert.True(File.Exists(info.FullPath + ".meta"));
        Assert.True(File.Exists(info.ThumbnailPath));
        var tex = db.LoadTextureArtifact(info.Guid);
        Assert.NotNull(tex);
        Assert.Equal(256, tex.Meta.Width); Assert.Equal(128, tex.Meta.Height);
        Assert.Equal("BC1", tex.Meta.Format);
        Assert.Equal(9, tex.Meta.Levels.Count); // 256x128 down to 1x1
        Assert.Equal(256, tex.Meta.Levels[0].Width); Assert.Equal(128, tex.Meta.Levels[0].Height);
        Assert.Equal(128, tex.Meta.Levels[1].Width); Assert.Equal(64, tex.Meta.Levels[1].Height);
        Assert.Equal(1, tex.Meta.Levels[^1].Width);
        Assert.Equal(BcCodec.EncodedSize(256, 128, TextureCompression.BC1), tex.Meta.Levels[0].Size);
        Assert.Equal(tex.Meta.DataSize, tex.Data.Length);

        // Rescanning must keep a single asset with the same stable GUID (regression: stale meta map used to duplicate entries).
        string guid = info.Guid;
        db.Scan();
        db.Scan();
        Assert.Single(db.MainAssets);
        Assert.Equal(guid, db.MainAssets[0].Guid);
    }

    [Fact]
    public void Changing_Import_Settings_Reimports_With_New_Compression_And_Size()
    {
        WriteTestTexture();
        var db = AssetDatabase.Open(_root, scan: true);
        var info = db.MainAssets[0];
        var meta = db.GetMeta(info.Guid);
        var ts = Assert.IsType<TextureImportSettings>(meta.Settings);
        ts.SRGB = false; ts.Compression = TextureCompression.BC5; ts.MaxSize = 128;
        db.SaveMeta(meta);
        db.ApplyImportSettings(info.Guid);
        var tex = db.LoadTextureArtifact(info.Guid);
        Assert.Equal("BC5", tex.Meta.Format);
        Assert.False(tex.Meta.SRGB);
        Assert.Equal(128, tex.Meta.Width); Assert.Equal(64, tex.Meta.Height);
        Assert.Equal(8, tex.Meta.Levels.Count);
    }

    [Fact]
    public void Creating_Assets_Builds_Index_Dependencies_And_Rename_Delete_Work()
    {
        WriteTestTexture();
        var db = AssetDatabase.Open(_root, scan: true);
        var graphRef = db.CreateShaderGraph("Shaders", "TestGraph", ShaderGraphTemplates.CreateStandardPBR());
        Assert.False(graphRef.IsEmpty);
        var graph = db.LoadShaderGraph(graphRef);
        Assert.NotNull(graph);
        Assert.Equal(ShaderDomain.Opaque, graph.SurfaceNode.Domain);

        var matRef = db.CreateMaterial("Materials", "TestMat", graph, graphRef.Guid);
        var mat = db.LoadMaterial(matRef);
        Assert.NotNull(mat);
        Assert.Equal(graphRef.Guid, mat.ShaderGuid);
        Assert.Contains(graphRef.Guid, db.GetDependencies(matRef.Guid));
        Assert.Equal(AssetType.Material, db.GetInfo(matRef).Type);

        var ctrlRef = db.CreateAnimatorController("Animation", "TestCtrl", new AnimatorControllerData { Name = "TestCtrl" });
        Assert.Equal(AssetType.AnimatorController, db.GetInfo(ctrlRef).Type);
        Assert.True(File.Exists(db.GetInfo(ctrlRef).ThumbnailPath));

        // Save material edits through the database and read them back.
        mat.SetFloat("roughness", 0.123f);
        Assert.True(db.SaveMaterial(matRef.Guid, mat));
        Assert.Equal(0.123f, db.LoadMaterial(matRef).GetFloat("roughness", -1f), 3);

        Assert.True(db.RenameAsset(matRef.Guid, "RenamedMat"));
        Assert.Equal("RenamedMat", db.GetMainInfo(matRef.Guid).Name);
        Assert.EndsWith("RenamedMat.mat", db.GetInfo(matRef).FullPath);

        Assert.True(db.DeleteAsset(ctrlRef.Guid));
        Assert.Null(db.GetMainInfo(ctrlRef.Guid));
        Assert.False(File.Exists(Path.Combine(_root, "Assets", "Animation", "TestCtrl.controller")));
    }

    [Fact]
    public void Scene_Thumbnail_Uses_Registered_Generator_And_Regenerates_Placeholder()
    {
        var db = AssetDatabase.Open(_root, scan: true);
        var scene = new LScene("Level1");
        var box = scene.CreateGameObject("Box"); box.Position = new Vector3(1, 2, 3);
        string scenePath = Path.Combine(_root, "Assets", "Scenes", "Level1.lescene");
        SceneSerializer.Save(scene, scenePath);

        int calls = 0;
        db.RegisterThumbnailGenerator(AssetType.Scene, path =>
        {
            calls++;
            var img = new RawImage(16, 16);
            for (int i = 0; i < 16 * 16; i++) { img.RGBA[i * 4] = 240; img.RGBA[i * 4 + 1] = 30; img.RGBA[i * 4 + 2] = 60; img.RGBA[i * 4 + 3] = 255; }
            return img;
        });
        db.Scan();
        var r = db.FindRefByPath(scenePath);
        Assert.False(r.IsEmpty);
        Assert.Equal(AssetType.Scene, db.GetInfo(r).Type);
        var meta = db.GetMeta(r.Guid);
        Assert.True(meta.CustomThumbnail);
        Assert.True(calls >= 1);
        var thumb = db.LoadThumbnail(r);
        Assert.NotNull(thumb);
        Assert.Equal(240, thumb.RGBA[0]);

        // A thumbnail generated before a generator was available carries the placeholder flag; the next scan must refresh it.
        meta.CustomThumbnail = false; db.SaveMeta(meta);
        File.Delete(db.MainThumbPath(r.Guid));
        int before = calls;
        db.Scan();
        Assert.True(calls > before);
        Assert.True(db.GetMeta(r.Guid).CustomThumbnail);
        Assert.True(File.Exists(db.MainThumbPath(r.Guid)));
    }

    [Fact]
    public void Model_Import_Produces_SubAssets_Animations_And_SubThumbnails()
    {
        string foxSource = @"E:\LinkEngine\samples\StarterProject\Assets\Models\Fox.glb";
        if (!File.Exists(foxSource)) return; // sample content is optional for the unit test run
        Directory.CreateDirectory(Path.Combine(_root, "Assets", "Models"));
        File.Copy(foxSource, Path.Combine(_root, "Assets", "Models", "Fox.glb"), true);
        var db = AssetDatabase.Open(_root, scan: true);
        var model = db.MainAssets.First(a => a.Type == AssetType.Model);
        var subs = db.GetSubAssets(model.Guid);
        Assert.Contains(subs, s => s.Type == AssetType.Mesh && s.SubKey.StartsWith("mesh:"));
        // clips are no longer model sub-assets: each one is extracted as a standalone .anim asset next to the model
        Assert.False(subs.Any(s => s.Type == AssetType.AnimationClip));
        var clips = db.MainAssets.Where(a => a.Type == AssetType.AnimationClip).ToList();
        Assert.True(clips.Count >= 3);
        Assert.Contains(clips, c => c.Name == "Survey");
        Assert.Contains(clips, c => c.Name == "Walk");
        Assert.Contains(clips, c => c.Name == "Run");
        foreach (var c in clips)
        {
            Assert.Equal(".anim", c.Extension);
            Assert.StartsWith("Assets/Models/Fox/", c.RelativePath);
            Assert.True(File.Exists(c.FullPath));
            Assert.True(File.Exists(c.FullPath + ".meta"));
            Assert.True(File.Exists(c.ThumbnailPath));
            Assert.Equal(model.Guid, db.LoadClipAsset(c.Guid).SourceGuid);
            Assert.Equal(c.Name, db.LoadClipAsset(c.Guid).SourceClip);
        }
        var artifact = db.LoadModel(model.Guid);
        Assert.NotNull(artifact);
        Assert.NotNull(artifact.Skeleton);
        Assert.Equal(24, artifact.Skeleton.Bones.Count);
        Assert.Single(artifact.Meshes);
        Assert.Equal(1728, artifact.Meshes[0].VertexCount);
        Assert.Equal(576, artifact.Meshes[0].TriangleCount);
        Assert.True(artifact.Meshes[0].Skinned);
        // standalone clip assets resolve directly by GUID (controllers point at them); old model sub-asset keys are gone
        var walk = clips.First(c => c.Name == "Walk");
        var clip = db.LoadClip(new AssetRef(walk.Guid));
        Assert.NotNull(clip);
        Assert.True(clip.Duration > 0.1f);
        Assert.True(clip.Tracks.Count > 0);
        Assert.Null(db.LoadClip(AssetRef.Parse(model.Guid + ":anim:Walk")));

        // reimporting the model refreshes the extracted clips in place and keeps their asset GUIDs
        var before = clips.Select(c => c.Guid).OrderBy(g => g).ToList();
        db.Reimport(model.Guid);
        var after = db.MainAssets.Where(a => a.Type == AssetType.AnimationClip).OrderBy(a => a.Name).ToList();
        Assert.Equal(before, after.Select(c => c.Guid).OrderBy(g => g).ToList());
        Assert.Equal(3, after.Count);
        // disabling Import Animations removes the clips that were extracted from this model
        var meta2 = db.GetMeta(model.Guid); ((ModelImportSettings)meta2.Settings).ImportAnimations = false; db.ApplyImportSettings(model.Guid);
        Assert.False(db.MainAssets.Any(a => a.Type == AssetType.AnimationClip));
        Assert.False(Directory.Exists(Path.Combine(_root, "Assets", "Models", "Fox")));
        // ... and turning it back on re-extracts them as new assets
        var meta3 = db.GetMeta(model.Guid); ((ModelImportSettings)meta3.Settings).ImportAnimations = true; db.ApplyImportSettings(model.Guid);
        Assert.Equal(3, db.MainAssets.Count(a => a.Type == AssetType.AnimationClip));
        Assert.Contains(db.MainAssets, a => a.Type == AssetType.AnimationClip && a.Name == "Walk");
    }
}
