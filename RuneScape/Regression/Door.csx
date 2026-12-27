ConsoleSystem.Run("rs.interpolate false");
var scene=new Scene(); using var scope=scene.Push();
try{
await scene.LoadAsync("mount://2009scape/maps/Lumbridge.scene");
var stream=scene.GetAllComponents<Component>().First(c=>c.GetType().Name=="RegionStream");
var cam=new GameObject(true,"Camera").AddComponent<CameraComponent>();
cam.WorldPosition=new Vector3(0,0,180);
var pc=new GameObject(true,"Test").AddComponent<PlayerController>();
pc.WorldPosition=cam.WorldPosition;
for(int i=0;i<4;i++)scene.GameTick(1f/60);

for(int i=0;i<240;i++){scene.GameTick(1f/60);await Task.Delay(24);}
// The railing keeps its weapon collision and ignores both player movement tags.
var rail=new GameObject(true,"Rail test");
rail.Tags.Add("rs_passable");
rail.WorldPosition=Vector3.Up*10000;
rail.AddComponent<BoxCollider>().Scale=10;
scene.GameTick(1f/60);
var trace=scene.Trace.Ray(rail.WorldPosition-Vector3.Forward*20,rail.WorldPosition+Vector3.Forward*20);
if(trace.WithCollisionRules("player").Run().Hit || trace.WithCollisionRules("playercontroller").Run().Hit ||
   trace.Run().GameObject!=rail || trace.Radius(3).Run().GameObject!=rail)
    throw new Exception("Railing movement or weapon collision failed");
rail.Destroy();
var doors=scene.GetAllObjects(true).Where(o=>o.Name.EndsWith(" Door") && o.GetComponent<Component.IPressable>()!=null).ToArray();
var door=doors.First(o=>o.Name.StartsWith("Object 36846 "));
var collider=door.GetComponent<ModelCollider>();
if(!collider.IsValid() || !collider.Model.IsValid() || door.Tags.Has("rs_passable"))
    throw new Exception("Door is missing solid collision");
var pos=door.WorldPosition;
var yaw=door.WorldRotation.Angles().yaw;
cam.WorldPosition=pos+new Vector3(-96,0,80);
cam.WorldRotation=Rotation.From(new Angles(30,0,0));pc.WorldPosition=pos+Vector3.Up*3;
var e=new Component.IPressable.Event(pc,null);
var use=door.GetComponent<Component.IPressable>();var ok=use.Press(e);
var delta=(door.WorldPosition-pos)/46.75f;
var dist=pos.Distance(door.WorldPosition);
var turned=door.WorldRotation.Angles().yaw;
use.Press(e);
var previousIds=ConsoleSystem.GetValue("rs.debug_ids");
var previousSurface=ConsoleSystem.GetValue("rs.debug_ids_surface");
int labels=0;
try{
    ConsoleSystem.Run("rs.debug_ids_surface off");
    foreach(var filter in new[]{"ALL","VeRtEx_CoLoRs","colors","objects"}){
        ConsoleSystem.Run("rs.debug_ids "+filter);
        for(int tick=0;tick<8;tick++)scene.GameTick(1f/60);
        var screen=scene.GetAllComponents<ScreenPanel>().FirstOrDefault(o=>o.GameObject.Name=="RuneScape HUD");
        var rows=screen?.GetPanel()?.Children.OfType<Sandbox.UI.Label>()
            .Where(l=>l.Style.Display!=Sandbox.UI.DisplayMode.None).Select(l=>l.Text).ToArray()??Array.Empty<string>();
        if(rows.Length==0 || rows.Any(t=>!t.StartsWith("M ") || !int.TryParse(t.Split(' ')[1],out _)))
            throw new Exception("Expected model prefix for rs.debug_ids "+filter);
        if(filter!="objects" && !rows.Any(t=>t.Split(' ').Any(v=>v.StartsWith("#") && v.Length==9)))
            throw new Exception("Missing vertex color for rs.debug_ids "+filter);
        if(filter=="ALL")labels=rows.Length;
    }
    ConsoleSystem.Run("rs.debug_ids_surface nonexistent_test_surface");
    scene.GameTick(1f/60);
    if(scene.GetAllComponents<ScreenPanel>().Where(o=>o.GameObject.Name=="RuneScape HUD")
        .Any(o=>o.GetPanel().Children.OfType<Sandbox.UI.Label>().Any(l=>l.Style.Display!=Sandbox.UI.DisplayMode.None)))
        throw new Exception("Surface filter left unmatched labels visible");
    ConsoleSystem.Run("rs.getpos");
}finally{
    ConsoleSystem.Run("rs.debug_ids_surface "+(string.IsNullOrEmpty(previousSurface)?"off":previousSurface));
    ConsoleSystem.Run("rs.debug_ids "+(string.IsNullOrEmpty(previousIds)?"off":previousIds));
}
return new{dx=delta.y,dy=-delta.x,yaw,turned,labels,count=doors.Length,door.Name,ok,dist,closed=pos.Distance(door.WorldPosition),music=Game.Music.Track?.ResourcePath,fish=scene.GetAllObjects(true).Count(o=>o.Name.Contains("Fishing spot"))};
}finally{scene.Destroy();}
