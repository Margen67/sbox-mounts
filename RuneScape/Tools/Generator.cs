using RuneScape;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

sealed class Generator(Cache530 cache)
{
    readonly List<string> slots = ["default","wood","metal","grass","dirt","glass","fabric","ceramic"];
    readonly Dictionary<string,Dictionary<string,List<string>>> tables = new();
    const string Common = "surface solid damage";
    const string Limits = "width baseHeight undersideWidth undersideExtension minHeight maxHeight minHeightPercent maxHeightPercent minAbsNormalZ maxAbsNormalZ minArea maxArea maxWidth";

    void Emit(string method, string key, string value)
    {
        if (!tables.TryGetValue(method,out var cases)) tables[method] = cases = new();
        if (!cases.TryGetValue(value,out var group)) cases[value] = group = [];
        group.Add(key);
    }

    static float Number(Node node)
    {
        string raw = node.Scalar();
        if (!Regex.IsMatch(raw,@"^(0|[1-9]\d*|([1-9]\d*)?\.\d*[1-9])$") ||
            !float.TryParse(raw,out var n) || !float.IsFinite(n) || n==0 && raw!="0")
        {
            string hint = decimal.TryParse(raw,out var canonical) && canonical>=0 ?
                " (use "+(canonical==0 ? "0" : canonical.ToString("#.############################"))+")" : "";
            throw node.Error($"Invalid {node.Key} {raw}{hint}");
        }
        return n;
    }

    void Rule(string method,string key,Node node)
    {
        if (node==null) return;
        node.Fields(Common + (method=="Base" ? " patchSeams textures colors" : ""),method=="Textured");
        var args = new List<string>();
        if (node.Find("surface") is {} surface)
        {
            var name = surface.Scalar();
            if (!slots.Contains(name)) slots.Add(name);
            if (slots.Count>256) throw surface.Error("Surface slot limit exceeded");
            args.Add($"Surface: {slots.IndexOf(name)}");
        }
        if (node.Find("solid") is {} solid)
        {
            int value = solid.Scalar() switch
            {
                "false" => 0,
                "true" when method!="Global" => 1,
                "passableToPlayers" when method!="Global" => 2,
                _ => throw solid.Error("Invalid solid value or global collision enable")
            };
            args.Add($"Solid: {value}");
        }
        if (node.Find("damage") is {} damage)
        {
            if (damage.Value=="false") args.Add("Damage: new Hazard()");
            else
            {
                damage.Fields("type amount interval");
                var type = damage.Find("type")?.Scalar();
                if (type is not ("FireDamage" or "ShockDamage" or "FallDamage" or "BlastDamage" or "PoisonDamage" or "CrushDamage"))
                    throw damage.Error("Unknown or missing damage type");
                var amount = Number(damage.Find("amount") ?? throw damage.Error("Missing amount"));
                var interval = damage.Find("interval") is {} time ? Number(time) : .6f;
                if (interval<=0 || interval==.6f && damage.Find("interval")!=null)
                    throw damage.Error("Interval must be positive. Omit default .6");
                args.Add($"Damage: new Hazard(\"{type}\", {amount}f, {interval}f)");
            }
        }
        if (args.Count>0) Emit(method,key,"new("+string.Join(", ",args)+")");
    }

    static void CheckSolid(Node node,Node inherited)
    {
        if (node.Find("solid") is { Value: "true" } solid && inherited?.Value=="true")
            throw solid.Error($"Redundant solid true. Already inherited from line {inherited.Line}");
    }

    static void CheckSurface(Node node,Node fallback)
    {
        if (fallback!=null && node.Find("surface") is {} surface &&
            surface.Value.Equals(fallback.Value,StringComparison.OrdinalIgnoreCase))
            throw surface.Error($"Redundant surface {surface.Value}. Already assigned on line {fallback.Line}");
    }

    ILookup<int,CatalogEntry> recolors;

    void CheckColors(int id,Dictionary<string,Node> requested)
    {
        var faces = Mesh.Read(cache,id).Select(f=>(f.Color,f.Alpha,f.Legacy)).Distinct().ToArray();
        var available = faces.Select(f=>Mesh.FaceHex(f.Color,f.Alpha,f.Legacy)).ToHashSet();
        if (requested.Keys.All(available.Contains)) return;

        // Only scan the object catalog if a color is absent from the base model.
        recolors ??= Mesh.ObjectModels(cache).Where(p=>p.Object.Colors?.Count>0).ToLookup(p=>p.Id,p=>p.Object);
        foreach (var obj in recolors[id])
        foreach (var face in faces)
            if (!face.Legacy && obj.Colors.ContainsKey(face.Color))
                available.Add(Mesh.FaceHex(face.Color,face.Alpha,false,obj));

        foreach (var (hex,node) in requested)
            if (!available.Contains(hex))
                throw node.Error($"Model {id} has no color #{hex}. Check the base and object colors with inspect --model {id}");
    }

    void Model(int id,Node model,Dictionary<int,Node> globalSurfaces)
    {
        Rule("Base",id.ToString(),model);
        HashSet<int> actual = null;
        void Check(Node n,int tex)
        {
            actual ??= Mesh.Read(cache,id).Select(x=>x.Texture).Where(t=>t>=0).ToHashSet();
            if (!actual.Contains(tex)) throw n.Error($"Model {id} has no texture {tex}. Available: {string.Join(' ',actual.Order())}");
        }
        var modelSolid = model.Find("solid");
        var modelSurface = model.Find("surface");
        bool sameSurface = modelSurface!=null;
        // Colors can match both plain and textured faces, including object retextures.
        bool allSolid = modelSolid?.Value=="true";
        if (model.Find("textures") is {} textures)
        {
            Rule("Textured",id.ToString(),textures);
            CheckSolid(textures,modelSolid);
            CheckSurface(textures,modelSurface);
            var texturedSurface = textures.Find("surface") ?? modelSurface;
            sameSurface &= texturedSurface==modelSurface;
            var texturedSolid = textures.Find("solid") ?? modelSolid;
            allSolid &= texturedSolid?.Value=="true";
            foreach (var (tex,n) in textures.Groups(checkMerges:false))
            {
                Check(n,tex);
                Rule("Specific",$"({id}, {tex})",n);
                CheckSolid(n,texturedSolid);
                CheckSurface(n,texturedSurface ?? globalSurfaces.GetValueOrDefault(tex));
                sameSurface &= n.Find("surface")==null;
                allSolid &= (n.Find("solid") ?? texturedSolid)?.Value=="true";
            }
        }
        if (model.Find("colors") is {} colors)
        {
            if (colors.Children.Count==0) throw colors.Error("Expected colors");
            var seen = new Dictionary<string,Node>();
            foreach (var n in colors.Children)
            foreach (var color in n.Key.Split(' '))
            {
                if (!Regex.IsMatch(color,"^#([a-fA-F0-9]{3,4}|[a-fA-F0-9]{6}|[a-fA-F0-9]{8})$"))
                    throw n.Error($"Invalid color {color}");
                var hex = color[1..].ToUpperInvariant();
                if (hex.Length<5) hex = string.Concat(hex.Select(c=>$"{c}{c}"));
                if (hex.Length==6) hex+="FF";
                var shortForm = hex.EndsWith("FF") ? hex[..6] : hex;
                if (shortForm.Chunk(2).All(p=>p[0]==p[1])) shortForm=string.Concat(shortForm.Chunk(2).Select(p=>p[0]));
                if (!seen.TryAdd(hex,n)) throw n.Error($"Duplicate color {color}");
                if (color.Length!=shortForm.Length+1) throw n.Error($"Use #{shortForm}");
                Rule("ColorRule",$"({id}, 0x{hex}u)",n);
                if (allSolid) CheckSolid(n,modelSolid);
                if (sameSurface) CheckSurface(n,modelSurface);
            }
            CheckColors(id,seen);
            Emit("HasColors",id.ToString(),"true");
        }
        if (model.Find("patchSeams") is not {} patch) return;
        var args = new List<string>();
        if (patch.Value!="true")
        {
            patch.Fields(Limits+" boundaries twoSidedTextures twoSided");
            var all = patch.Find("twoSided");
            var refs = patch.Find("twoSidedTextures");
            if (all!=null)
            {
                if (all.Scalar()!="true" || refs!=null) throw all.Error("Use twoSided true or twoSidedTextures");
                Emit("TwoSided",$"({id}, _)","true");
            }
            if (refs!=null)
                foreach (int tex in refs.Ids(refs.Scalar()))
                {
                    Check(refs,tex);
                    Emit("TwoSided",$"({id}, {tex})","true");
                }
            if (patch.Find("boundaries") is {} flag)
            {
                if (flag.Scalar()!="false") throw flag.Error("Omit default boundaries true");
                if (!patch.Children.Any(c=>c.Key is "baseHeight" or "width" or "undersideWidth"))
                {
                    if ((all!=null || refs!=null) && patch.Children.Count==2) return;
                    throw flag.Error("No enabled seam repair");
                }
                args.Add("Boundaries: false");
            }
            foreach (var n in patch.Children.Where(n=>Limits.Split(' ').Contains(n.Key)).OrderBy(n=>n.Key,StringComparer.Ordinal))
            {
                var k=n.Key;
                float v=Number(n);
                if (k.EndsWith("NormalZ") && v>1 || k.EndsWith("Percent") && v>100 ||
                    k.StartsWith("min") && patch.Find("max"+k[3..]) is {} max && v>Number(max))
                    throw n.Error("Invalid patch limits");
                if (v==0 && k is ("width" or "baseHeight" or "undersideWidth" or "minArea" or "minHeightPercent") ||
                    k=="maxHeightPercent" && v==100 || k=="maxAbsNormalZ" && v==1) throw n.Error("Omit redundant default");
                args.Add($"{char.ToUpperInvariant(k[0])}{k[1..]}: {v}f");
            }
        }
        Emit("PatchFor",id.ToString(),"new Patch("+string.Join(", ",args)+")");
    }

    public string Generate(Node root)
    {
        var repairs = new List<int>();
        var rules = root.ResolveRules().ToArray();
        var globalSurfaces = rules.Where(r=>r.Texture!=null).ToDictionary(r=>r.Id,r=>r.Texture.Find("surface"));
        foreach (var (id,m,texture) in rules)
        {
            Rule("Global",id.ToString(),texture);
            if (m!=null)
            {
                Model(id,m,globalSurfaces);
                if (m.Find("patchSeams")!=null) repairs.Add(id);
            }
        }
        var output = new StringBuilder("namespace RuneScape;\n\ninternal static partial class SurfaceRules\n{\n");
        output.AppendLine($"    public static readonly string[] Names = [{string.Join(", ",slots.Select(s=>JsonSerializer.Serialize(s)))}];");
        output.AppendLine($"    internal static int[] SeamModels() => [{string.Join(", ",repairs)}];");
        var patches = new Dictionary<string,string>();
        foreach (var v in tables.GetValueOrDefault("PatchFor",new()).Keys)
        {
            patches[v]="patch"+patches.Count;
            output.AppendLine($"    static readonly Patch {patches[v]} = {v};");
        }
        foreach (var method in "Global Base Textured Specific ColorRule HasColors TwoSided PatchFor".Split(' '))
        {
            string type=method is "HasColors" or "TwoSided" ? "bool" : method=="PatchFor" ? "Patch" : "Rule";
            string extra=method=="ColorRule" ? ", uint value" : method is "Specific" or "TwoSided" ? ", int value" : "";
            output.AppendLine($"\n    public static {type} {method}(int id{extra}) => {(extra==""?"id":"(id,value)")} switch\n    {{");
            foreach (var (value,keys) in tables.GetValueOrDefault(method,new()))
            foreach (var chunk in keys.Chunk(8))
                output.AppendLine($"        {string.Join(" or ",chunk)} => {patches.GetValueOrDefault(value,value)},");
            output.AppendLine("        _ => default,\n    };");
        }
        return output.AppendLine("}").ToString();
    }
}
