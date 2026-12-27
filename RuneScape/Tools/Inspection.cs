using RuneScape;
using System.Text.Json;

// Catalog offsets are not applied to face attributes.
struct Vector3
{
    public float x,y,z;
    public static Vector3 One => new() {x=1,y=1,z=1};
}

sealed class BaseFileSystem(string path)
{
    public Stream OpenRead(string name) => File.OpenRead(Path.Combine(path,Path.GetFileName(name)));
    public bool FileExists(string name) => File.Exists(Path.Combine(path,Path.GetFileName(name)));
}

static class Mesh
{
    public static IEnumerable<(int Texture,int Color,int Alpha,bool Legacy)> Read(Cache530 cache,int id)
    {
        var m = ModelData.Read(cache.Group(7,id));
        for (int i=0;i<m.faces;i++)
        {
            var t = m.modern ? m.textureIds[i]-1 : (m.modes[i]&2)!=0 ? m.colors[i] : -1;
            yield return (t,m.colors[i],255-m.opacity[i],!m.modern && t>=0);
        }
    }

    public static IEnumerable<(int Id,CatalogEntry Object)> ObjectModels(Cache530 cache) =>
        CatalogEntry.Objects(cache).SelectMany(o=>o.Models.Concat(o.Shapes?.Values.AsEnumerable() ?? [])
            .Distinct().Select(id=>(id,o)));

    public static string FaceHex(int color,int alpha,bool legacy,CatalogEntry obj=null)
    {
        int h=legacy ? 127 : obj?.Colors?.GetValueOrDefault(color,color) ?? color;
        return $"{Palette.Channel(h,1.0/3):X2}{Palette.Channel(h,0):X2}{Palette.Channel(h,-1.0/3):X2}{alpha:X2}";
    }

    public static void Inspect(string cachePath,string output,int? model,int? texture)
    {
        Directory.CreateDirectory(output);
        var cache = new Cache530(new BaseFileSystem(cachePath));
        var objects = ObjectModels(cache).ToLookup(p=>p.Id,p=>p.Object);
        var ids = cache.Table(7).Keys.Where(k=>model==null || k==model).Order().ToArray();
        if (ids.Length==0) throw new InvalidDataException("Unknown model");
        var textures = new SortedDictionary<int,SortedSet<int>>();
        using var stream=File.Create(Path.Combine(output,"models.jsonc"));
        using var writer = new Utf8JsonWriter(stream,new(){Indented=true});
        writer.WriteStartObject();
        using var readers = new ThreadLocal<Cache530>(()=>new(new BaseFileSystem(cachePath)));
        foreach (var batch in ids.Chunk(256))
        {
            var decoded = batch.AsParallel().AsOrdered().WithDegreeOfParallelism(Math.Min(8,Environment.ProcessorCount))
                .Select(id=>(id,faces:Read(readers.Value,id).ToArray())).ToArray();
            foreach (var (id,faces) in decoded)
            {
                var variants=objects[id].OrderBy(o=>o.Id).ToArray();
                int Tex(int t,CatalogEntry o) => o?.Textures?.GetValueOrDefault(t,t) ?? t;
                var used=faces.Select(f=>f.Texture).Where(t=>t>=0).Distinct().ToArray();
                var mapped=used.Concat(variants.SelectMany(o=>used.Select(t=>Tex(t,o)))).Distinct().ToArray();
                if (texture.HasValue && !mapped.Contains(texture.Value)) continue;
                foreach (var t in mapped)
                {
                    if (texture.HasValue && t!=texture.Value) continue;
                    if (!textures.TryGetValue(t,out var models)) textures[t]=models=[];
                    models.Add(id);
                }
                void Write(string name,CatalogEntry o)
                {
                    writer.WriteStartObject(name);
                    if (o?.Name is {Length:>0} title && title!="null") writer.WriteString("name",title);
                    var colors=new SortedDictionary<int,SortedDictionary<string,int>>();
                    foreach (var (t,c,alpha,legacy) in faces)
                    {
                        int key=Tex(t,o);
                        if (!colors.TryGetValue(key,out var counts)) colors[key]=counts=new(StringComparer.Ordinal);
                        string rgba="#"+FaceHex(c,alpha,legacy,o);
                        counts[rgba]=counts.GetValueOrDefault(rgba)+1;
                    }
                    if (colors.Remove(-1,out var plain))
                    {
                        writer.WritePropertyName("untextured");
                        JsonSerializer.Serialize(writer,plain);
                    }
                    if (colors.Count>0)
                    {
                        writer.WritePropertyName("textures");
                        JsonSerializer.Serialize(writer,colors);
                    }
                    writer.WriteEndObject();
                }
                writer.WriteStartObject(id.ToString());
                Write("base",null);
                writer.WriteStartObject("objects");
                foreach (var o in variants) Write(o.Id.ToString(),o);
                writer.WriteEndObject();
                writer.WriteEndObject();
            }
        }
        writer.WriteEndObject();
        File.WriteAllText(Path.Combine(output,"textures.jsonc"),JsonSerializer.Serialize(textures,new JsonSerializerOptions{WriteIndented=true}));
    }
}
