var scene=new Scene();
using var scope=scene.Push();
try
{
    var cam=new GameObject(true,"Projection").AddComponent<CameraComponent>();
    cam.FieldOfView=73.739795f;
    scene.GameTick(1f/60);
    var pixels=new List<float[]>();
    var data=new int[][] { POINTS };
    foreach (var row in data)
    {
        Vector3 Point(int i) => new Vector3(-row[i+1],row[i],-row[i+2])*(46.75f/128);
        cam.WorldPosition=Point(0);
        cam.WorldRotation=Rotation.From(new Angles(row[3]*360f/2048,row[4]*360f/2048-180,0));
        for(int i=5;i<row.Length;i+=3)
        {
            var pos=Point(i);
            var screen=cam.BBoxToScreenPixels(new BBox(pos-0.01f,pos+0.01f),out var valid).Center;
            if(!valid) throw new Exception("Point outside camera");
            pixels.Add(new[]{screen.x*768/Screen.Width,288+(screen.y-Screen.Height/2)*768/Screen.Width});
        }
    }
    return pixels;
}
finally {scene.Destroy();}
