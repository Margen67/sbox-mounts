// Analyze the actual render buffers, including generated seam faces and their winding.
var asm=AppDomain.CurrentDomain.GetAssemblies().First(a=>a.GetName().Name=="package.local.runescape");
var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Static|
    System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Public;
var host=Sandbox.Mounting.Directory.Get("2009scape");
object Field(object o,string name)=>o.GetType().GetField(name,flags).GetValue(o);
var cache=host.GetType().GetMethod("Reader",flags).Invoke(host,new object[]{false});
var make=asm.GetType("RuneScape.CacheModel").GetMethod("MakeMesh",flags);
var rules=asm.GetType("RuneScape.SurfaceRules");
var models=(int[])rules.GetMethod("SeamModels",flags).Invoke(null,null);
var rt=asm.GetType("RuneScape.CacheRig");
// Placing the church wall as scenery must not manufacture an inner shell.
var wallRig=rt.GetConstructors(flags).First().Invoke(new object[]{cache,null,null});
rt.GetMethod("Read",flags).Invoke(wallRig,new object[]{36722});
int VertexCount(bool wall){
    var mesh=make.Invoke(null,new[]{wallRig,Field(host,"Floors"),(object)wall});
    return (int)mesh.GetType().GetProperty("VertexCount",flags).GetValue(mesh);
}
if(VertexCount(true)!=VertexCount(false))throw new Exception("Unexpected reverse faces on church wall 36722");
var results=new List<object>();
var directions=new Vector3[]{Vector3.Up,Vector3.Left,Vector3.Forward,new(1,1,1),new(-1,1,1),new(1,-1,1),new(-1,-1,1)};
foreach(int id in models){
    var rig=rt.GetConstructors(flags).First().Invoke(new object[]{cache,null,null});
    rt.GetMethod("Read",flags).Invoke(rig,new object[]{id});
    var batch=make.Invoke(null,new[]{rig,Field(host,"Floors"),(object)false});
    var buffers=(System.Collections.IDictionary)Field(batch,"buffers");
    var points=new List<Vector3>();
    foreach(System.Collections.IEnumerable list in buffers.Values)
        foreach(var vertex in list)points.Add((Vector3)Field(vertex,"Position"));
    var edges=new HashSet<(Vector3,Vector3)>();
    for(int i=0;i<points.Count;i++){
        var a=points[i];var b=points[i%3==2?i-2:i+1];
        if(!edges.Remove((b,a)))edges.Add((a,b));
    }
    // Project the surface onto seven grids, looking in both directions.
    // A back-facing nearest hit means light can escape from that direction.
    // Interior gaps hidden behind a nearer face never reach these grids.
    int leaks=0,rays=0;
    const int size=48;
    foreach(var d in directions){
        if(points.Count==0)continue;
        var u=Vector3.Cross(d,d==Vector3.Up?Vector3.Left:Vector3.Up).Normal;
        var v=Vector3.Cross(d,u).Normal;
        var p=points.Select(x=>new Vector3(Vector3.Dot(x,u),Vector3.Dot(x,v),Vector3.Dot(x,d.Normal))).ToArray();
        var box=BBox.FromPoints(p);
        if(box.Size.x<0.001f||box.Size.y<0.001f)continue;
        var near=new float[size*size];var far=new float[size*size];
        Array.Fill(near,float.PositiveInfinity);Array.Fill(far,float.NegativeInfinity);
        var front=new bool[size*size];var back=new bool[size*size];
        for(int i=0;i<p.Length;i++){
            p[i].x=(p[i].x-box.Mins.x)*size/box.Size.x;
            p[i].y=(p[i].y-box.Mins.y)*size/box.Size.y;
        }
        for(int i=0;i<p.Length;i+=3){
            var a=p[i];var b=p[i+1];var c=p[i+2];
            var ab=b-a;var ac=c-a;
            float det=ab.x*ac.y-ab.y*ac.x;
            if(Math.Abs(det)<0.0001f)continue;
            for(int y=Math.Max(0,(int)Math.Min(a.y,Math.Min(b.y,c.y)));y<size && y<=Math.Max(a.y,Math.Max(b.y,c.y));y++)
            for(int x=Math.Max(0,(int)Math.Min(a.x,Math.Min(b.x,c.x)));x<size && x<=Math.Max(a.x,Math.Max(b.x,c.x));x++){
                float dx=x+0.473f-a.x,dy=y+0.521f-a.y;
                float s=(dx*ac.y-dy*ac.x)/det,t=(ab.x*dy-ab.y*dx)/det;
                if(s<0||t<0||s+t>1)continue;
                int k=y*size+x;float z=a.z+s*ab.z+t*ac.z;
                if(z<near[k]-0.001f){near[k]=z;front[k]=false;}
                if(z>far[k]+0.001f){far[k]=z;back[k]=false;}
                if(z<=near[k]+0.001f&&det<0)front[k]=true;
                if(z>=far[k]-0.001f&&det>0)back[k]=true;
            }
        }
        for(int j=0;j<near.Length;j++)if(near[j]<=far[j]){
            rays+=2;if(!front[j])leaks++;if(!back[j])leaks++;
        }
    }
    int original=((System.Collections.ICollection)Field(rig,"Faces")).Count;
    results.Add(new{id,original,rendered=points.Count/3,boundaries=edges.Count,leaks,rays});
}
return results;
