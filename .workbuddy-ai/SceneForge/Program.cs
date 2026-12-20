using System.Numerics;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.Scene;
using LScene = LinkEngine.Scene.Scene;

// Builds the FPSRange showcase scene using the engine's own asset + scene serialization APIs.
// Run: dotnet run --project .workbuddy-ai/SceneForge -- samples/StarterProject
string project = Path.GetFullPath(args.Length > 0 ? args[0] : "samples/StarterProject");
var db = AssetDatabase.Open(project);
var pbr = db.MainAssets.FirstOrDefault(a => a.Type == AssetType.ShaderGraph && a.Name.Equals("StandardPBR", StringComparison.OrdinalIgnoreCase))
          ?? throw new InvalidOperationException("StandardPBR shader graph not found in project.");
string shaderGuid = pbr.Guid;
string Tex(string name) => db.MainAssets.FirstOrDefault(a => a.Type == AssetType.Texture && a.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Guid
                           ?? throw new InvalidOperationException($"Texture '{name}' not found.");
var graph = db.LoadShaderGraph(new AssetRef(shaderGuid)) ?? throw new InvalidOperationException("Could not load StandardPBR graph.");

AssetRef UpsertMat(string name, Action<MaterialAsset> configure)
{
    var info = db.MainAssets.FirstOrDefault(a => a.Type == AssetType.Material && a.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    string guid = info?.Guid;
    if (string.IsNullOrEmpty(guid))
    {
        guid = db.CreateMaterial("Materials", name, graph, shaderGuid).Guid;
    }
    var mat = db.LoadMaterial(new AssetRef(guid)) ?? throw new InvalidOperationException($"Could not load '{name}'.");
    configure(mat);
    if (!db.SaveMaterial(guid, mat)) throw new InvalidOperationException($"Could not save '{name}'.");
    return new AssetRef(guid);
}

static Color4 C(float r, float g, float b, float a = 1f) => new(r, g, b, a);

string albedo = Tex("TileAlbedo"), normal = Tex("TileNormal");
var floorMat = UpsertMat("RangeFloor", m =>
{
    m.SetColor("baseColor", C(0.42f, 0.48f, 0.57f)); m.SetColor("emissionColor", C(0, 0, 0));
    m.SetFloat("metallic", 0.05f); m.SetFloat("roughness", 0.68f); m.SetFloat("normalStrength", 1.2f); m.SetFloat("occlusionStrength", 1f); m.SetFloat("emissionStrength", 0f); m.SetFloat("uvTiling", 12f);
    m.SetTexture("albedoTex", new AssetRef(albedo)); m.SetTexture("normalTex", new AssetRef(normal)); m.Textures.Remove("ormTex");
});
var wallMat = UpsertMat("RangeWall", m =>
{
    m.SetColor("baseColor", C(0.44f, 0.52f, 0.64f)); m.SetColor("emissionColor", C(0, 0, 0));
    m.SetFloat("metallic", 0.12f); m.SetFloat("roughness", 0.60f); m.SetFloat("normalStrength", 0.85f); m.SetFloat("occlusionStrength", 1f); m.SetFloat("emissionStrength", 0f); m.SetFloat("uvTiling", 3f);
    m.SetTexture("albedoTex", new AssetRef(albedo)); m.SetTexture("normalTex", new AssetRef(normal)); m.Textures.Remove("ormTex");
});
var panelMat = UpsertMat("RangePanel", m =>
{
    m.SetColor("baseColor", C(0.13f, 0.18f, 0.26f)); m.SetColor("emissionColor", C(0, 0, 0));
    m.SetFloat("metallic", 0.55f); m.SetFloat("roughness", 0.42f); m.SetFloat("normalStrength", 1f); m.SetFloat("occlusionStrength", 1f); m.SetFloat("emissionStrength", 0f); m.SetFloat("uvTiling", 2f);
    m.Textures.Clear();
});
var accentMat = UpsertMat("RangeAccent", m =>
{
    m.SetColor("baseColor", C(0.02f, 0.08f, 0.12f)); m.SetColor("emissionColor", C(0.08f, 0.72f, 1.0f));
    m.SetFloat("metallic", 0f); m.SetFloat("roughness", 0.32f); m.SetFloat("normalStrength", 1f); m.SetFloat("occlusionStrength", 1f); m.SetFloat("emissionStrength", 4.6f); m.SetFloat("uvTiling", 1f);
    m.Textures.Clear();
});
var targetCoreMat = UpsertMat("TargetCore", m =>
{
    m.SetColor("baseColor", C(0.42f, 0.11f, 0.02f)); m.SetColor("emissionColor", C(1.0f, 0.36f, 0.07f));
    m.SetFloat("metallic", 0.1f); m.SetFloat("roughness", 0.3f); m.SetFloat("normalStrength", 1f); m.SetFloat("occlusionStrength", 1f); m.SetFloat("emissionStrength", 4.4f); m.SetFloat("uvTiling", 1f);
    m.Textures.Clear();
});
var targetTrimMat = UpsertMat("TargetTrim", m =>
{
    m.SetColor("baseColor", C(0.95f, 0.62f, 0.20f)); m.SetColor("emissionColor", C(0, 0, 0));
    m.SetFloat("metallic", 0.88f); m.SetFloat("roughness", 0.26f); m.SetFloat("normalStrength", 1f); m.SetFloat("occlusionStrength", 1f); m.SetFloat("emissionStrength", 0f); m.SetFloat("uvTiling", 1f);
    m.Textures.Clear();
});
var gunMetalMat = UpsertMat("GunMetal", m =>
{
    m.SetColor("baseColor", C(0.09f, 0.11f, 0.15f)); m.SetColor("emissionColor", C(0, 0, 0));
    m.SetFloat("metallic", 0.92f); m.SetFloat("roughness", 0.30f); m.SetFloat("normalStrength", 1f); m.SetFloat("occlusionStrength", 1f); m.SetFloat("emissionStrength", 0f); m.SetFloat("uvTiling", 1f);
    m.Textures.Clear();
});
var gunGlowMat = UpsertMat("GunGlow", m =>
{
    m.SetColor("baseColor", C(0.02f, 0.09f, 0.13f)); m.SetColor("emissionColor", C(0.12f, 0.78f, 1.0f));
    m.SetFloat("metallic", 0.1f); m.SetFloat("roughness", 0.28f); m.SetFloat("normalStrength", 1f); m.SetFloat("occlusionStrength", 1f); m.SetFloat("emissionStrength", 6.0f); m.SetFloat("uvTiling", 1f);
    m.Textures.Clear();
});
var muzzleMat = UpsertMat("MuzzleFlash", m =>
{
    m.SetColor("baseColor", C(0.2f, 0.12f, 0.03f)); m.SetColor("emissionColor", C(1.0f, 0.68f, 0.24f));
    m.SetFloat("metallic", 0f); m.SetFloat("roughness", 0.4f); m.SetFloat("normalStrength", 1f); m.SetFloat("occlusionStrength", 1f); m.SetFloat("emissionStrength", 9.0f); m.SetFloat("uvTiling", 1f);
    m.Textures.Clear();
});

string Mat(string name) => db.MainAssets.FirstOrDefault(a => a.Type == AssetType.Material && a.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Guid
                           ?? throw new InvalidOperationException($"Material '{name}' not found.");
string crateRed = Mat("CrateRed"), teal = Mat("TealRubber"), brass = Mat("Brass"), glowCyan = Mat("GlowCyan"), metal = Mat("MetalPolished");
string rangeFloor = floorMat.Guid, rangeWall = wallMat.Guid, rangePanel = panelMat.Guid, rangeAccent = accentMat.Guid;
string targetCore = targetCoreMat.Guid, targetTrim = targetTrimMat.Guid, gunMetal = gunMetalMat.Guid, gunGlow = gunGlowMat.Guid, muzzle = muzzleMat.Guid;

static Quaternion E(float x, float y, float z) => MathUtil.EulerToQuaternion(new Vector3(x, y, z));

var scene = new LScene("FPSRange");
GameObject Group(string name)
{
    var g = scene.CreateGameObject(name);
    return g;
}

GameObject Primitive(GameObject parent, string name, BuiltinMesh mesh, Vector3 pos, Vector3 scale, string matGuid, Quaternion? rot = null, bool cast = true, bool receive = true)
{
    var go = scene.CreateGameObject(name, parent);
    go.LocalPosition = pos; go.Transform.LocalRotation = rot ?? Quaternion.Identity; go.LocalScale = scale;
    var mf = go.AddComponent<MeshFilter>(); mf.SetBuiltin(mesh);
    var mr = go.AddComponent<MeshRenderer>(); mr.Materials.Add(matGuid); mr.CastShadows = cast; mr.ReceiveShadows = receive;
    return go;
}

GameObject Box(GameObject parent, string name, Vector3 pos, Vector3 size, string matGuid, Quaternion? rot = null, bool collider = false, bool cast = true, bool receive = true)
{
    var go = Primitive(parent, name, BuiltinMesh.Cube, pos, size, matGuid, rot, cast, receive);
    if (collider) { var bc = go.AddComponent<BoxCollider>(); bc.Size = Vector3.One; }
    return go;
}

Light PointLight(GameObject parent, string name, Vector3 pos, Color4 color, float intensity, float range)
{
    var go = scene.CreateGameObject(name, parent); go.LocalPosition = pos;
    var l = go.AddComponent<Light>(); l.Type = LightType.Point; l.Color = color; l.Intensity = intensity; l.Range = range; l.CastShadows = false;
    return l;
}

// ====================================================================== Arena
var arena = Group("Arena");
// Built-in plane is 10x10 and sits at local y=0; scale it to 20x26 with its top face exactly at world y=0.
var ground = Primitive(arena, "Ground", BuiltinMesh.Plane, new Vector3(0f, 0f, 2f), new Vector3(2.0f, 1f, 2.6f), rangeFloor, null, false, true);
var gcol = ground.AddComponent<BoxCollider>(); gcol.Size = new Vector3(10f, 0.2f, 10f); gcol.Center = new Vector3(0f, -0.1f, 0f);

// Perimeter walls (inner faces at x=+-10, z=14 / z=-10), 4m tall.
Box(arena, "Wall_N", new Vector3(0, 2.0f, 14.25f), new Vector3(20.5f, 4.0f, 0.5f), rangeWall, null, true);
Box(arena, "Wall_S", new Vector3(0, 2.0f, -10.25f), new Vector3(20.5f, 4.0f, 0.5f), rangeWall, null, true);
Box(arena, "Wall_W", new Vector3(-10.25f, 2.0f, 2.0f), new Vector3(0.5f, 4.0f, 26.0f), rangeWall, null, true);
Box(arena, "Wall_E", new Vector3(10.25f, 2.0f, 2.0f), new Vector3(0.5f, 4.0f, 26.0f), rangeWall, null, true);
// Wall trim strips: cyan crown line, orange skirting.
Box(arena, "Trim_N", new Vector3(0, 3.55f, 13.96f), new Vector3(19.4f, 0.07f, 0.06f), rangeAccent, null, false, false, false);
Box(arena, "Trim_S", new Vector3(0, 3.55f, -9.96f), new Vector3(19.4f, 0.07f, 0.06f), rangeAccent, null, false, false, false);
Box(arena, "Trim_W", new Vector3(-9.96f, 3.55f, 2.0f), new Vector3(0.06f, 0.07f, 24.8f), rangeAccent, null, false, false, false);
Box(arena, "Trim_E", new Vector3(9.96f, 3.55f, 2.0f), new Vector3(0.06f, 0.07f, 24.8f), rangeAccent, null, false, false, false);
Box(arena, "Skirt_N", new Vector3(0, 0.28f, 13.965f), new Vector3(19.2f, 0.08f, 0.05f), targetCore, null, false, false, false);
Box(arena, "Skirt_W", new Vector3(-9.965f, 0.28f, 2.0f), new Vector3(0.05f, 0.08f, 24.4f), targetCore, null, false, false, false);
Box(arena, "Skirt_E", new Vector3(9.965f, 0.28f, 2.0f), new Vector3(0.05f, 0.08f, 24.4f), targetCore, null, false, false, false);

// Lane guide strips on the floor.
for (int side = -1; side <= 1; side += 2)
{
    float x = 2.9f * side;
    Box(arena, side < 0 ? "LaneL_A" : "LaneR_A", new Vector3(x, 0.012f, -4.6f), new Vector3(0.075f, 0.02f, 6.0f), rangeAccent, null, false, false, false);
    Box(arena, side < 0 ? "LaneL_B" : "LaneR_B", new Vector3(x + side * 0.6f, 0.012f, 6.4f), new Vector3(0.075f, 0.02f, 8.4f), rangeAccent, null, false, false, false);
    Box(arena, side < 0 ? "LaneL_C" : "LaneR_C", new Vector3(x + side * 1.2f, 0.012f, 12.6f), new Vector3(0.075f, 0.02f, 2.2f), rangeAccent, null, false, false, false);
}

// Spawn pad and ring.
Primitive(arena, "SpawnPad", BuiltinMesh.Cylinder, new Vector3(0, -0.005f, -8.6f), new Vector3(2.9f, 0.03f, 2.9f), teal, null, false, true);
Primitive(arena, "SpawnRing", BuiltinMesh.Torus, new Vector3(0, 0.025f, -8.6f), new Vector3(2.75f, 0.32f, 2.75f), rangeAccent, null, false, false);
Primitive(arena, "SpawnCore", BuiltinMesh.Cylinder, new Vector3(0, 0.004f, -8.6f), new Vector3(1.3f, 0.012f, 1.3f), rangePanel, null, false, true);

// Back-wall reactor ring focal point.
Primitive(arena, "CoreDisc", BuiltinMesh.Cylinder, new Vector3(0, 2.25f, 13.82f), new Vector3(3.5f, 0.14f, 3.5f), rangePanel, E(90, 0, 0), false, true);
Primitive(arena, "CoreRing", BuiltinMesh.Torus, new Vector3(0, 2.25f, 13.62f), new Vector3(4.25f, 4.25f, 0.9f), rangeAccent, E(90, 0, 0), false, false);
Primitive(arena, "CoreOrb", BuiltinMesh.Sphere, new Vector3(0, 2.25f, 13.35f), new Vector3(0.72f, 0.72f, 0.72f), targetCore, null, false, false);
Primitive(arena, "CoreBar_L", BuiltinMesh.Cube, new Vector3(-3.2f, 2.25f, 13.72f), new Vector3(2.1f, 0.12f, 0.12f), rangeAccent, null, false, false);
Primitive(arena, "CoreBar_R", BuiltinMesh.Cube, new Vector3(3.2f, 2.25f, 13.72f), new Vector3(2.1f, 0.12f, 0.12f), rangeAccent, null, false, false);

// Structural pillars.
var pillars = new (string name, float x, float z)[]
{
    ("Pillar_NW", -8.8f, -5.6f), ("Pillar_NE", 8.8f, -5.6f),
    ("Pillar_MW", -8.8f, 2.4f), ("Pillar_ME", 8.8f, 2.4f),
    ("Pillar_FW", -8.8f, 10.6f), ("Pillar_FE", 8.8f, 10.6f)
};
foreach (var (name, x, z) in pillars)
{
    Box(arena, name, new Vector3(x, 1.85f, z), new Vector3(0.95f, 3.7f, 0.95f), rangeWall, null, true);
    Box(arena, name + "_Plinth", new Vector3(x, 0.2f, z), new Vector3(1.35f, 0.4f, 1.35f), rangePanel, null, true);
    Box(arena, name + "_Vert", new Vector3(x, 1.95f, z - 0.485f), new Vector3(0.16f, 2.7f, 0.045f), rangeAccent, null, false, false, false);
    Box(arena, name + "_Cap", new Vector3(x, 3.72f, z), new Vector3(1.05f, 0.08f, 1.05f), rangeAccent, null, false, false, false);
}

// ====================================================================== Cover & physics props
var cover = Group("Cover");
void CoverBlock(string name, Vector3 pos, Vector3 size, bool accent = true)
{
    Box(cover, name, pos, size, rangeWall, null, true);
    if (accent) Box(cover, name + "_Glow", new Vector3(pos.X, pos.Y + size.Y * 0.5f + 0.025f, pos.Z), new Vector3(size.X + 0.02f, 0.055f, size.Z + 0.02f), rangeAccent, null, false, false, false);
}
CoverBlock("Cover_Left", new Vector3(-4.3f, 0.55f, -2.0f), new Vector3(2.6f, 1.1f, 0.55f));
CoverBlock("Cover_Right", new Vector3(4.3f, 0.55f, -1.4f), new Vector3(2.4f, 1.1f, 0.55f));
CoverBlock("Bunker_L", new Vector3(-5.4f, 0.75f, 4.2f), new Vector3(1.6f, 1.5f, 1.4f));
CoverBlock("Bunker_R", new Vector3(5.6f, 0.75f, 5.5f), new Vector3(1.8f, 1.5f, 1.4f));
CoverBlock("Barricade_L", new Vector3(-1.95f, 0.45f, 9.2f), new Vector3(2.2f, 0.9f, 0.5f));
CoverBlock("Barricade_R", new Vector3(2.4f, 0.45f, 10.6f), new Vector3(2.4f, 0.9f, 0.5f));
// Vertical accents on the front faces of the taller bunkers.
Box(cover, "Bunker_L_Stripe", new Vector3(-5.4f, 0.8f, 3.49f), new Vector3(0.22f, 1.05f, 0.04f), targetCore, null, false, false, false);
Box(cover, "Bunker_R_Stripe", new Vector3(5.6f, 0.8f, 4.79f), new Vector3(0.22f, 1.05f, 0.04f), targetCore, null, false, false, false);

GameObject DynamicBox(string name, BuiltinMesh mesh, Vector3 pos, Vector3 size, string matGuid, float mass, Quaternion? rot, float linearDamping = 0.05f, float angularDamping = 0.08f)
{
    var go = Primitive(cover, name, mesh, pos, size, matGuid, rot);
    if (mesh == BuiltinMesh.Cube) { var bc = go.AddComponent<BoxCollider>(); bc.Size = Vector3.One; }
    else { var sc = go.AddComponent<SphereCollider>(); sc.Radius = 0.5f; }
    var rb = go.AddComponent<RigidbodyComponent>(); rb.Mass = mass; rb.UseGravity = true; rb.LinearDamping = linearDamping; rb.AngularDamping = angularDamping;
    return go;
}
DynamicBox("Crate_A", BuiltinMesh.Cube, new Vector3(-2.1f, 0.46f, -4.4f), new Vector3(0.92f, 0.92f, 0.92f), crateRed, 3.0f, E(0, 14, 0));
DynamicBox("Crate_B", BuiltinMesh.Cube, new Vector3(1.8f, 0.42f, -5.2f), new Vector3(0.84f, 0.84f, 0.84f), crateRed, 2.4f, E(0, -22, 0));
DynamicBox("Crate_C", BuiltinMesh.Cube, new Vector3(7.4f, 0.46f, 0.3f), new Vector3(0.92f, 0.92f, 0.92f), crateRed, 3.0f, E(0, 8, 0));
DynamicBox("Crate_D", BuiltinMesh.Cube, new Vector3(-7.3f, 0.44f, 1.1f), new Vector3(0.88f, 0.88f, 0.88f), crateRed, 2.8f, E(0, 33, 0));
DynamicBox("EnergyCell_A", BuiltinMesh.Cube, new Vector3(-2.6f, 0.31f, 2.4f), new Vector3(0.58f, 0.58f, 0.58f), glowCyan, 1.2f, E(0, 18, 0), 0.03f, 0.05f);
DynamicBox("EnergyCell_B", BuiltinMesh.Cube, new Vector3(2.8f, 0.31f, 3.2f), new Vector3(0.58f, 0.58f, 0.58f), glowCyan, 1.2f, E(0, -12, 0), 0.03f, 0.05f);

// ====================================================================== Targets
var targets = Group("Targets");
void Target(string name, Vector3 pos, float scale, float health, float score, float respawn)
{
    var go = Primitive(targets, name, BuiltinMesh.Sphere, pos, new Vector3(scale), targetCore, null, false, true);
    var col = go.AddComponent<SphereCollider>(); col.Radius = 0.62f;
    var td = go.AddComponent<TargetDummy>(); td.Health = health; td.ScoreValue = score; td.RespawnSeconds = respawn; td.HitPulse = 0.16f;
    var ringA = Primitive(go, "RingA", BuiltinMesh.Torus, Vector3.Zero, new Vector3(1.35f), targetTrim, E(90, 0, 0), false, true);
    var ra = ringA.AddComponent<RotatorBehaviour>(); ra.Axis = Vector3.UnitX; ra.DegreesPerSecond = 62f;
    var ringB = Primitive(go, "RingB", BuiltinMesh.Torus, Vector3.Zero, new Vector3(1.08f), metal, E(55, 0, 30), false, true);
    var rb = ringB.AddComponent<RotatorBehaviour>(); rb.Axis = Vector3.UnitY; rb.DegreesPerSecond = 84f;
}
Target("Target_01", new Vector3(-3.7f, 1.75f, 1.6f), 0.90f, 100f, 100f, 4.0f);
Target("Target_02", new Vector3(3.2f, 1.72f, 2.4f), 0.90f, 100f, 100f, 4.0f);
Target("Target_03", new Vector3(0.0f, 1.65f, 5.0f), 0.90f, 100f, 100f, 4.0f);
Target("Target_04", new Vector3(-7.6f, 2.25f, 8.8f), 0.95f, 150f, 150f, 5.0f);
Target("Target_05", new Vector3(7.6f, 1.95f, 9.8f), 0.95f, 150f, 150f, 5.0f);
Target("Target_06", new Vector3(-2.8f, 3.05f, 12.0f), 1.08f, 200f, 200f, 6.0f);

// ====================================================================== Lighting
var lighting = Group("Lighting");
{
    var sunGo = scene.CreateGameObject("Sun", lighting);
    sunGo.LocalPosition = new Vector3(0, 7, 0);
    var dir = Vector3.Normalize(new Vector3(0.34f, -0.80f, 0.50f));
    sunGo.Transform.LookAt(sunGo.Transform.Position + dir, Vector3.UnitY);
    var sun = sunGo.AddComponent<Light>(); sun.Type = LightType.Directional; sun.Color = C(0.80f, 0.89f, 1.0f); sun.Intensity = 1.72f; sun.CastShadows = true; sun.ShadowStrength = 0.9f;
}
PointLight(lighting, "Warm_Spawn", new Vector3(-6.4f, 3.1f, -5.4f), C(1.0f, 0.55f, 0.25f), 2.2f, 12f);
PointLight(lighting, "Cyan_Mid", new Vector3(6.0f, 3.2f, 3.0f), C(0.24f, 0.72f, 1.0f), 2.0f, 14f);
PointLight(lighting, "Amber_Back", new Vector3(-6.0f, 3.2f, 10.4f), C(1.0f, 0.50f, 0.22f), 2.5f, 12f);
{
    var spotGo = scene.CreateGameObject("Lane_Spot", lighting);
    spotGo.LocalPosition = new Vector3(0, 4.7f, -1.2f);
    spotGo.Transform.LookAt(new Vector3(0, 0.2f, 7.0f), Vector3.UnitY);
    var spot = spotGo.AddComponent<Light>(); spot.Type = LightType.Spot; spot.Color = C(0.35f, 0.76f, 1.0f); spot.Intensity = 5.0f; spot.Range = 19f; spot.SpotAngle = 48f; spot.InnerSpotAngle = 22f; spot.CastShadows = false;
}

// ====================================================================== Player + weapon viewmodel
var player = scene.CreateGameObject("FPS_Player"); player.Tag = "Player";
player.LocalPosition = new Vector3(0, 0.02f, -8.6f);
player.Transform.LocalRotation = E(0, 180f, 0); // root -Z faces +Z down-range
var camGo = scene.CreateGameObject("Main Camera", player);
camGo.LocalPosition = new Vector3(0, 1.62f, 0);
var cam = camGo.AddComponent<Camera>(); cam.FieldOfView = 80f; cam.NearClip = 0.03f; cam.FarClip = 300f; cam.IsMainCamera = true; cam.HDR = true; cam.Depth = 0;
var fpc = player.AddComponent<FirstPersonController>();
fpc.CameraName = "Main Camera"; fpc.StartPitch = 0f; fpc.EyeHeight = 1.62f;
fpc.MoveSpeed = 5.2f; fpc.SprintSpeed = 7.4f; fpc.Acceleration = 22f; fpc.AirControl = 0.35f; fpc.Gravity = 20f; fpc.JumpSpeed = 6.2f;
fpc.MouseSensitivity = 0.12f; fpc.BaseFov = 80f; fpc.SprintFovBoost = 5f;
fpc.MagazineSize = 12; fpc.FireRate = 7.5f; fpc.ReloadTime = 0.85f; fpc.Damage = 50f; fpc.Range = 80f; fpc.RecoilPitch = 0.85f; fpc.RecoilYaw = 0.22f; fpc.HitImpulse = 5.5f;
fpc.WeaponRigName = "WeaponRig"; fpc.MuzzleFlashName = "MuzzleFlash";

var rig = scene.CreateGameObject("WeaponRig", camGo);
rig.LocalPosition = new Vector3(0.315f, -0.265f, -0.54f);
rig.Transform.LocalRotation = E(0, -5f, -2f);
rig.LocalScale = new Vector3(0.68f, 0.68f, 0.68f);
Primitive(rig, "GunBody", BuiltinMesh.Cube, new Vector3(0, 0, -0.02f), new Vector3(0.105f, 0.13f, 0.50f), gunMetal, null, false, false);
Primitive(rig, "GunTop", BuiltinMesh.Cube, new Vector3(0, 0.082f, -0.05f), new Vector3(0.074f, 0.036f, 0.46f), metal, null, false, false);
Primitive(rig, "GunBarrel", BuiltinMesh.Cylinder, new Vector3(0, 0.010f, -0.44f), new Vector3(0.062f, 0.42f, 0.062f), metal, E(90, 0, 0), false, false);
Primitive(rig, "GunGlow", BuiltinMesh.Cube, new Vector3(0, 0.107f, -0.06f), new Vector3(0.022f, 0.010f, 0.34f), gunGlow, null, false, false);
Primitive(rig, "GunGrip", BuiltinMesh.Cube, new Vector3(0, -0.155f, 0.15f), new Vector3(0.078f, 0.19f, 0.10f), gunMetal, E(-18, 0, 0), false, false);
Primitive(rig, "GunMag", BuiltinMesh.Cube, new Vector3(0, -0.122f, -0.045f), new Vector3(0.064f, 0.15f, 0.095f), teal, E(8, 0, 0), false, false);
Primitive(rig, "GunSightRear", BuiltinMesh.Cube, new Vector3(0, 0.132f, 0.095f), new Vector3(0.030f, 0.052f, 0.055f), gunMetal, null, false, false);
Primitive(rig, "GunSightFront", BuiltinMesh.Cube, new Vector3(0, 0.123f, -0.36f), new Vector3(0.020f, 0.038f, 0.040f), gunMetal, null, false, false);
Primitive(rig, "GunSideGlowL", BuiltinMesh.Cube, new Vector3(-0.054f, 0.012f, -0.11f), new Vector3(0.008f, 0.030f, 0.26f), gunGlow, null, false, false);
Primitive(rig, "GunSideGlowR", BuiltinMesh.Cube, new Vector3(0.054f, 0.012f, -0.11f), new Vector3(0.008f, 0.030f, 0.26f), gunGlow, null, false, false);
var flash = Primitive(rig, "MuzzleFlash", BuiltinMesh.Sphere, new Vector3(0, 0.012f, -0.685f), new Vector3(0.17f, 0.17f, 0.30f), muzzle, null, false, false);
var fl = flash.AddComponent<Light>(); fl.Type = LightType.Point; fl.Color = C(1.0f, 0.70f, 0.32f); fl.Intensity = 6.5f; fl.Range = 7f; fl.CastShadows = false;
flash.ActiveSelf = false;

string scenesDir = Path.Combine(project, "Assets", "Scenes");
Directory.CreateDirectory(scenesDir);
string outPath = Path.Combine(scenesDir, "FPSRange.lescene");
SceneSerializer.Save(scene, outPath);
db.Scan();
var sceneRef = db.FindRefByPath(outPath);
Console.WriteLine($"Saved {outPath}");
Console.WriteLine($"Objects: {scene.AllObjects().Count()}  Scene asset guid: {(sceneRef.IsEmpty ? "<pending meta>" : sceneRef.Guid)}");
Console.WriteLine($"Materials: RangeFloor={rangeFloor} RangeWall={rangeWall} RangeAccent={rangeAccent} TargetCore={targetCore} TargetTrim={targetTrim} GunMetal={gunMetal}");
