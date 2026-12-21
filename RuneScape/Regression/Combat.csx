ConsoleSystem.Run("rs.interpolate false");
var scene=new Scene();using var scope=scene.Push();
try{
var mount=Sandbox.Mounting.Directory.Get("2009scape");
var result=new List<object>();
var arms=new GameObject(true,"View rig").AddComponent<SkinnedModelRenderer>();
arms.Model=Model.Load("weapons/shared/first_person/v_first_person_arms_human.vmdl");
arms.UseAnimGraph=false;
arms.Sequence.Name="Punching_Pose";
arms.PlaybackRate=0;
arms.CreateBoneObjects=true;
for(int i=0;i<5;i++)scene.GameTick(1f/60);
var socket=arms.GetBoneObject("hold_R");
if(!socket.IsValid()) throw new Exception("Missing grip bone");
Vector3 Bone(string name)=>arms.GetBoneObject(name).WorldPosition;
float Upper()=>Bone("arm_upper_R").Distance(Bone("arm_lower_R"));
float Lower()=>Bone("arm_lower_R").Distance(Bone("hand_R"));
float upper=Upper(),lower=Lower();
var rest=socket.WorldPosition;
bool moved=false;
foreach(var n in new[]{"spells/wind_strike","spells/ice_barrage","spells/miasmic_blitz","00841","01277"}){
var path="mount://2009scape/entities/weapons/"+n+".prefab";
if(mount.GetByPath(path)==null){result.Add(n+" missing");continue;}
var file=PrefabFile.Load(path);if(file==null){result.Add(n+" null");continue;}var go=GameObject.Clone(path,new CloneConfig(new Transform(Vector3.Zero)));
var w=go.Components.GetAll<Component>().First(c=>c.GetType().Name=="TestWeapon");
int id=(int)w.GetType().GetProperty("SequenceId").GetValue(w);
var type=w.GetType().Assembly.GetType("RuneScape.AttackMotion");
var motion=Activator.CreateInstance(type,new object[]{mount,id});
var apply=type.GetMethod("Apply");
float duration=(float)type.GetField("Duration").GetValue(motion);
for(int i=0;i<12;i++){
    apply.Invoke(motion,new object[]{arms,duration*i/12});
    scene.GameTick(1f/60);
    moved |= socket.WorldPosition.Distance(rest)>0.1f;
    if(Math.Abs(upper-Upper())>0.05f || Math.Abs(lower-Lower())>0.05f)
        throw new Exception("View rig stretched "+n);
}
arms.ClearPhysicsBones();
scene.GameTick(1f/60);
result.Add(new{n,id,duration=type.GetField("Duration").GetValue(motion),spell=w.GetType().GetProperty("Spell").GetValue(w),range=w.GetType().GetProperty("Ranged").GetValue(w)});
}
if(!moved) throw new Exception("No weapon motion");
return result;
}finally{scene.Destroy();}
