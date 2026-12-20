ConsoleSystem.Run("rs.interpolate false");
var scene=new Scene();using var scope=scene.Push();
try{
var mount=Sandbox.Mounting.Directory.Get("2009scape");
var result=new List<object>();
foreach(var n in new[]{"spells/wind_strike","spells/ice_barrage","spells/miasmic_blitz","841","1277"}){
var path="mount://2009scape/entities/weapons/"+n+".prefab";
if(mount.GetByPath(path)==null){result.Add(n+" missing");continue;}
var file=PrefabFile.Load(path);if(file==null){result.Add(n+" null");continue;}var go=GameObject.Clone(path,new CloneConfig(new Transform(Vector3.Zero)));
var w=go.Components.GetAll<Component>().First(c=>c.GetType().Name=="TestWeapon");
int id=(int)w.GetType().GetProperty("SequenceId").GetValue(w);
var type=w.GetType().Assembly.GetType("RuneScape.AttackMotion");
var motion=Activator.CreateInstance(type,new object[]{mount,id});
result.Add(new{n,id,duration=type.GetField("Duration").GetValue(motion),spell=w.GetType().GetProperty("Spell").GetValue(w),range=w.GetType().GetProperty("Ranged").GetValue(w)});
}
return result;
}finally{scene.Destroy();}
