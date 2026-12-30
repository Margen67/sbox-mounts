ConsoleSystem.Run("rs.interpolate false");
ConsoleSystem.Run("rs.debug_ids off");
var scene=new Scene();using var scope=scene.Push();
try{
await scene.LoadAsync("mount://2009scape/maps/Lumbridge.scene");
var cam=new GameObject(true,"compare").AddComponent<CameraComponent>();
cam.WorldPosition=POSITION;
cam.FieldOfView=73.7398f;
cam.ZNear=50*44.2f/128;
for(int n=0;n<300;n++){scene.GameTick(1f/60);if(n%3==0)await Task.Delay(40);}
// Hold the same pose across yaw samples so animated meshes cannot mimic depth conflicts.
foreach(var renderer in scene.GetAllComponents<SkinnedModelRenderer>()) renderer.PlaybackRate=0;
using var bitmap=new Bitmap(768,576);
for(int j=-1;j<=1;j++){
cam.WorldRotation=Rotation.From(new Angles(PITCH,YAW+j*360f/2048,0));
for(int k=0;k<3;k++){scene.GameTick(1f/60);cam.RenderToBitmap(bitmap,false);await Task.Delay(20);}
System.IO.File.WriteAllBytes($@"DIRECTORY/sampleINDEX_{j}.png",bitmap.ToPng().ToArray());}
return scene.GetAllObjects(true).Count(g=>g.Name.StartsWith("Region "));
}finally{scene.Destroy();}
