ConsoleSystem.Run("rs.interpolate false");
var scene=new Scene();using var scope=scene.Push();
try{
var mount=Sandbox.Mounting.Directory.Get("2009scape");
var result=new List<object>();
var arms=new GameObject(true,"View rig").AddComponent<SkinnedModelRenderer>();
arms.Model=Model.Load("weapons/shared/first_person/v_first_person_arms_human.vmdl");
arms.WorldTransform=new Transform(new Vector3(-300,126,100),Rotation.From(new Angles(13,76,0)));
arms.UseAnimGraph=false;
arms.Sequence.Name="bindPose";
arms.PlaybackRate=0;
arms.CreateBoneObjects=true;
for(int i=0;i<5;i++)scene.GameTick(1f/60);
var socket=arms.GetBoneObject("hold_R");
if(!socket.IsValid()) throw new Exception("Missing grip bone");
Vector3 Bone(string name)=>arms.GetBoneObject(name).WorldPosition;
float Upper()=>Bone("arm_upper_R").Distance(Bone("arm_lower_R"));
float Lower()=>Bone("arm_lower_R").Distance(Bone("hand_R"));
float upper=Upper(),lower=Lower();
var view=mount.GetType().Assembly.GetType("RuneScape.AttackMotion").GetMethod("View");
void Pose(object clip,float time,float bend=0){
    view.Invoke(null,new object[]{arms,clip,time,bend});
    scene.GameTick(1f/60);
}
Pose(null,0);
var shoulder=Bone("arm_upper_R");
arms.TryGetBoneTransformAnimation("arm_upper_R",out var bind);
if (shoulder.Distance(bind.Position)>0.02f || socket.WorldPosition.Distance(arms.WorldPosition)>32)
    throw new Exception("World transform applied twice");
var elbow=Bone("arm_lower_R");
var wrist=Bone("hand_R");
var root=arms.WorldTransform;
Pose(null,0,35);
if (arms.WorldTransform!=root || shoulder.Distance(Bone("arm_upper_R"))>0.01f ||
    elbow.Distance(Bone("arm_lower_R"))>0.01f || wrist.Distance(Bone("hand_R"))<3)
    throw new Exception("Elbow-only flexion failed");
Pose(null,0);
var rest=socket.WorldPosition;
bool moved=false;
foreach(var n in new[]{"spells/wind_strike","spells/ice_barrage","spells/miasmic_blitz","00841","01277"}){
var path="mount://2009scape/entities/weapons/"+(n.Contains("/") ? n : "weapon_"+n)+".prefab";
if(mount.GetByPath(path)==null){result.Add(n+" missing");continue;}
var file=PrefabFile.Load(path);if(file==null){result.Add(n+" null");continue;}var go=GameObject.Clone(path,new CloneConfig(new Transform(Vector3.Zero)));
var w=go.Components.GetAll<Component>().First(c=>c.GetType().Name=="TestWeapon");
int id=(int)w.GetType().GetProperty("SequenceId").GetValue(w);
var type=w.GetType().Assembly.GetType("RuneScape.AttackMotion");
var motion=Activator.CreateInstance(type,new object[]{mount,id});
moved=false;
float duration=(float)type.GetField("Duration").GetValue(motion);
for(int i=0;i<12;i++){
    Pose(motion,duration*i/12);
    if (arms.WorldTransform!=root || shoulder.Distance(Bone("arm_upper_R"))>0.01f)
        throw new Exception("Arm moved at root "+n);
    moved |= socket.WorldPosition.Distance(rest)>0.1f;
    if(Math.Abs(upper-Upper())>0.05f || Math.Abs(lower-Lower())>0.05f)
        throw new Exception("View rig stretched "+n);
}
if(!moved) throw new Exception("No weapon motion "+n);
if(n=="01277"){
    var ticks=(int[])type.GetField("ticks",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(motion);
    if(Math.Abs(duration-ticks.Sum()*0.02f)>0.0001f)throw new Exception("Clip duration mismatch");
    ConsoleSystem.Run("rs.interpolate true");
    try{
        bool intermediate=false;
        float t=0;
        foreach(int length in ticks){
            Pose(motion,t);
            var a=socket.WorldPosition;
            Pose(motion,t+length*0.01f);
            var mid=socket.WorldPosition;
            t+=length*0.02f;
            Pose(motion,t);
            var b=socket.WorldPosition;
            if(a.Distance(b)>0.2f && a.Distance(mid)>0.05f && mid.Distance(b)>0.05f)
                intermediate=true;
        }
        if(!intermediate)throw new Exception("Missing interpolated poses");
    }finally{ConsoleSystem.Run("rs.interpolate false");}
}
arms.ClearPhysicsBones();
scene.GameTick(1f/60);
result.Add(new{n,id,duration=type.GetField("Duration").GetValue(motion),spell=w.GetType().GetProperty("Spell").GetValue(w),range=w.GetType().GetProperty("Ranged").GetValue(w)});
}

return result;
}finally{scene.Destroy();}
