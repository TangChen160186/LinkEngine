using System.Numerics;
using LinkEngine.Core;
using LinkEngine.Runtime;
using LinkEngine.Scene;
using LScene = LinkEngine.Scene.Scene;
var scene = new LScene("FpsRange");
var ground = scene.CreateGameObject("Ground"); ground.Position = new Vector3(0, -0.5f, 0); ground.AddComponent<BoxCollider>().Size = new Vector3(60, 1, 60);
var player = scene.CreateGameObject("Player"); player.Position = new Vector3(0, 0.02f, -5f); player.Rotation = MathUtil.EulerToQuaternion(new Vector3(0, 180f, 0));
var cameraGo = scene.CreateGameObject("Main Camera", player); cameraGo.LocalPosition = new Vector3(0, 1.62f, 0); var cam = cameraGo.AddComponent<Camera>(); cam.FieldOfView = 80f; cam.NearClip = 0.03f;
var fpc = player.AddComponent<FirstPersonController>(); fpc.CameraName = "Main Camera"; fpc.WeaponRigName = ""; fpc.MuzzleFlashName = ""; fpc.RecoilPitch = 0; fpc.RecoilYaw = 0; fpc.MouseSensitivity = 0.12f;
Console.WriteLine($"pre: cam child parent={cameraGo.Parent?.Name} transformGo={cameraGo.Transform.GameObject?.Name} localRot={MathUtil.QuaternionToEuler(cameraGo.Transform.LocalRotation)}");
using var world = new RuntimeWorld(scene, null);
InputState.Reset(); InputState.Enabled = true; InputState.MouseCaptured = true;
for (int i=0;i<6;i++){ InputState.NewFrame(); world.Update(1/60f); }
var b = world.FirstPersonPlayers[0];
Console.WriteLine($"after settle: yaw={b.Yaw} pitch={b.Pitch} rootRot={MathUtil.QuaternionToEuler(player.Rotation)} camLocalPos={cameraGo.Transform.LocalPosition} camLocalRot={MathUtil.QuaternionToEuler(cameraGo.Transform.LocalRotation)} camWorldRot={MathUtil.QuaternionToEuler(cameraGo.Rotation)} camF={cam.Forward}");
InputState.OnMouseMove(100,100); for (int i=0;i<6;i++){ InputState.NewFrame(); world.Update(1/60f); }
Console.WriteLine($"after mouse base: yaw={b.Yaw} pitch={b.Pitch} camF={cam.Forward} camLocalRot={MathUtil.QuaternionToEuler(cameraGo.Transform.LocalRotation)} camWorldRot={MathUtil.QuaternionToEuler(cameraGo.Rotation)}");
InputState.OnMouseMove(200,60); InputState.NewFrame(); world.Update(0.1f);
Console.WriteLine($"after mouse look: yaw={b.Yaw} pitch={b.Pitch} rootRot={MathUtil.QuaternionToEuler(player.Rotation)} camPos={cameraGo.Transform.Position} camF={cam.Forward}");
Console.WriteLine($"camLocalRot={MathUtil.QuaternionToEuler(cameraGo.Transform.LocalRotation)} camWorldRot={MathUtil.QuaternionToEuler(cameraGo.Rotation)} expectedF={Vector3.Transform(-Vector3.UnitZ, MathUtil.EulerToQuaternion(new Vector3(b.Pitch,b.Yaw,0)))}");
