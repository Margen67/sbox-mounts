ConsoleSystem.Run("rs.interpolate true");
var scene=Editor.SceneEditorSession.Active.Scene;
using var scope=scene.Push();
var cam=scene.Camera;
if(!cam.IsValid())return "camera missing";
foreach(var old in scene.GetAllObjects(true).Where(g=>g.Name=="RS preview 381" && g.Flags.HasFlag(GameObjectFlags.NotSaved)).ToArray())old.Destroy();
var root=new GameObject(true,"RS preview 381");
root.Flags|=GameObjectFlags.NotSaved;
root.WorldTransform=new Transform(new Vector3(0,0,100));
var mount=Sandbox.Mounting.Directory.Get("2009scape");
var path="mount://2009scape/entities/weapons/weapon_01277.prefab";
var file=PrefabFile.Load(path);
if(file==null)return "Missing sword";
var go=GameObject.Clone(path,new CloneConfig(new Transform(Vector3.Zero)));
go.SetParent(root,false);
var w=go.Components.GetAll<Component>().First(c=>c.GetType().Name=="TestWeapon");
var type=w.GetType().Assembly.GetType("RuneScape.AttackMotion");
int id=(int)w.GetType().GetProperty("SequenceId").GetValue(w);
var motion=Activator.CreateInstance(type,new object[]{mount,id});
var view=type.GetMethod("View");
var model=(GameObject)w.GetType().GetMethod("MakeModel",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).Invoke(w,new object[]{root,true});
model.Flags &= ~GameObjectFlags.Absolute;
model.LocalTransform=Transform.Zero;
var arms=model.GetComponentInChildren<SkinnedModelRenderer>();
foreach(var renderer in model.GetComponentsInChildren<ModelRenderer>()){
    renderer.RenderOptions.Game=true;
    renderer.RenderOptions.Overlay=false;
}
go.Destroy();
var ambient=new GameObject(root,true,"Lighting").AddComponent<AmbientLight>();ambient.Color=Color.White;
var timer=System.Diagnostics.Stopwatch.StartNew();
async Task Loop(){
    while(root.IsValid()&&arms.IsValid()&&scene.IsValid()){
        await Task.Delay(16);
        if(!root.IsValid()||!arms.IsValid()) break;
        view.Invoke(null,new object[]{arms,motion,(float)(timer.Elapsed.TotalSeconds%1.65),0f});
    }
}
_ = Loop();
return $"Playing {id} at {root.WorldPosition} camera {cam.FieldOfView}";
