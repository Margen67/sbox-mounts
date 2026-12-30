var scene=new Scene();
using var scope=scene.Push();
try{
	var asm=Sandbox.Mounting.Directory.Get("2009scape").GetType().Assembly;
	var t=asm.GetType("RuneScape.HdBatch");
	var v=asm.GetType("RuneScape.HdVertex");
	foreach(byte solid in new byte[]{0,1,2}){
		var part=Activator.CreateInstance(t);
		var batch=Activator.CreateInstance(t);
		var list=(System.Collections.IList)t.GetMethod("Buffer").Invoke(part,new object[]{3});
		foreach(var p in new[]{new Vector3(-10,-10,0),new Vector3(10,-10,0),new Vector3(0,10,0)})list.Add(Activator.CreateInstance(v,p,Vector3.Up,Vector2.Zero,Vector4.One,(byte)0));
		var rule=Activator.CreateInstance(asm.GetType("RuneScape.SurfaceRules+Rule"),(byte)1,solid,null);
		t.GetMethod("Mark").Invoke(part,new object[]{3,0,1,rule});
		t.GetMethod("ReverseFace").Invoke(part,new object[]{3});
		t.GetMethod("Place").Invoke(batch,new object[]{part,Vector3.Zero,Rotation.Identity,true,false,null,(byte)0,false,false,0});
		if(solid==2)batch=t.GetField("passable",(System.Reflection.BindingFlags)36).GetValue(batch);
		var pts=(List<Vector3>)t.GetField("Points").GetValue(batch);
		if(pts.Count!=(solid==0?0:6))throw new Exception($"Collision vertex count for solid {solid}: {pts.Count}");
		if(solid==0)continue;
		t.GetMethod("Cook").Invoke(batch,null);
		var go=new GameObject(true,"test");
		go.AddComponent<ModelCollider>().Model=(Model)t.GetProperty("CollisionModel").GetValue(batch);
		scene.GameTick(1f/60);
		var expected=GameResource.Load<Surface>("surfaces/"+((string[])asm.GetType("RuneScape.SurfaceRules").GetField("Names",(System.Reflection.BindingFlags)56).GetValue(null))[1]+".surface");
		foreach(var dir in new[]{Vector3.Up,Vector3.Down})
		{
			var hit=scene.Trace.Ray(dir*5,-dir*5).Run();
			if(!hit.Hit || hit.Surface!=expected)throw new Exception($"Reverse surface mismatch for solid {solid}, ray {dir}");
		}
		go.Destroy();
		scene.GameTick(1f/60);
	}
	var player=new GameObject(true,"Player").AddComponent<PlayerController>();
	var d=new GameObject(player.GameObject,true,"Human").AddComponent<SkinnedModelRenderer>();
	player.Renderer=d;
	d.Model=Model.Load("models/citizen_human/human.vmdl");
	d.UseAnimGraph=false;
	d.Sequence.Name="IdlePose_Default";
	d.PlaybackRate=0;
	if(Game.ActiveScene!=scene)throw new Exception("Expected isolated scene");
	foreach(var id in new[]{"1","180","47","off"})
	{
		ConsoleSystem.Run("rs.pnpc "+id);
		for(int i=0;i<3;i++)scene.GameTick(1f/60);
		var replacement=scene.GetAllComponents<SkinnedModelRenderer>().SingleOrDefault(x=>x!=d);
		if(d.SceneObject.RenderingEnabled!=(id=="off") || (id=="off"?replacement!=null:replacement?.Model?.Name!=$"mount://2009scape/models/npcs/{int.Parse(id):D5}.vmdl"))
			throw new Exception("Player model switch failed: "+id);
	}
	return true;
}
finally { scene.Destroy(); }
