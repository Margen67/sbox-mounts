sealed class Node(string file, int line, int column, string key, string value)
{
    public string Key => key;
    public string Value => value;
    public int Line => line;
    public List<Node> Children { get; } = [];
    public Exception Error(string message) => new InvalidDataException($"{file}({line},{column}): {message}");
    public Node Find(string name) => Children.FirstOrDefault(c => c.Key == name);
    public bool Numeric => char.IsAsciiDigit(Key[0]);
    public string Scalar()
    {
        if (Children.Count != 0 || Value == "") throw Error($"Expected a value for {Key}");
        return Value;
    }

    public void Fields(string names, bool numbers = false)
    {
        if (Value.Length > 0 || Children.Count == 0) throw Error($"Expected an indented block for {Key}");
        var allowed = names.Split(' ');
        foreach (var child in Children)
            if (!(numbers && child.Numeric) && !allowed.Contains(child.Key)) throw child.Error($"Unknown property {child.Key}");
    }

    public int[] Ids(string text)
    {
        var ids = new List<int>();
        int Id(string s)
        {
            if (!ushort.TryParse(s, out var id) || id.ToString() != s) throw Error($"Invalid ID {s}");
            return id;
        }
        foreach (var token in text.Split(' '))
        {
            var pair = token.Split('-');
            int start = Id(pair[0]), end = Id(pair[^1]);
            if (pair.Length > 2 || pair.Length == 2 && start >= end || ids.Count > 0 && start <= ids[^1])
                throw Error("Expected unique ascending IDs or inclusive ranges");
            for (int i = start; i <= end; i++) ids.Add(i);
        }
        return ids.ToArray();
    }

    // The parser has already stripped comments. Property order does not affect a rule.
    bool SameBody(Node other) => Value==other.Value && Children.Count==other.Children.Count &&
        Children.All(c=>other.Find(c.Key) is {} match && c.SameBody(match));

    public SortedDictionary<int,Node> Groups(bool checkMerges = true)
    {
        var map = new SortedDictionary<int,Node>();
        int previous = -1;
        foreach (var child in Children.Where(c => c.Numeric))
        {
            var ids = child.Ids(child.Key);
            foreach (var id in ids)
                if (!map.TryAdd(id, child)) throw child.Error($"Duplicate ID {id} from line {map[id].Line}");
            if (ids[0] <= previous) throw child.Error($"IDs must be ascending across groups. Expected an ID after {previous}");
            if (checkMerges && previous>=0 && child.SameBody(map[previous]))
            {
                var prior = map[previous];
                throw child.Error($"Merge identical rules with line {prior.Line}. Use '{prior.Key} {child.Key}' with one shared block");
            }
            previous = ids[^1];
        }
        return map;
    }

    // Resolve references before generation so the mount only sees concrete rules.
    public IEnumerable<(int Id,Node Model,Node Texture)> ResolveRules()
    {
        var groups = Groups();
        var resolved = new Dictionary<Node,Node>();
        var active = new HashSet<Node>();
        var aliases = new Dictionary<Node,string>();
        Node Resolve(Node node)
        {
            if (node==null) return null;
            if (resolved.TryGetValue(node,out var cached)) return cached;
            var reference = node.Find("inherit");
            if (!active.Add(node)) throw (reference ?? node).Error("Circular inheritance");
            Node parent = null;
            if (reference!=null)
            {
                var parts = reference.Scalar().Split(' ');
                if (parts.Length!=2 || parts[0] is not ("model" or "texture") ||
                    !ushort.TryParse(parts[1],out var id) || id.ToString()!=parts[1])
                    throw reference.Error("Expected inherit model ID or inherit texture ID");
                var source = groups.GetValueOrDefault(id)?.Find(parts[0]);
                if (source==null) throw reference.Error($"Missing {reference.Value} override");
                parent = Resolve(source);
                if (aliases.TryGetValue(source,out var direct))
                    throw reference.Error($"Redundant inheritance through {reference.Value}. Use inherit {direct}");
            }
            var local = node.Copy(node.Key);
            if (node.Key=="textures") node.Groups();
            foreach (var child in node.Children)
            {
                if (child.Key=="inherit") continue;
                bool nested = child.Key=="textures" || (node.Key=="textures" && child.Numeric);
                local.Children.Add(nested ? Resolve(child) : child);
            }
            active.Remove(node);
            var result = parent==null ? local : Merge(parent,local);
            if (parent!=null && result.SameBody(parent)) aliases[node] = reference.Value;
            return resolved[node] = result;
        }

        foreach (var (id,group) in groups)
        {
            group.Fields("model texture");
            yield return (id,Resolve(group.Find("model")),Resolve(group.Find("texture")));
        }
    }

    Node Copy(string name) => new(file,line,column,name,Value);

    static Node Merge(Node parent,Node local)
    {
        if (local.Key=="surface" && local.Value.Equals(parent.Value,StringComparison.OrdinalIgnoreCase))
            throw local.Error($"Redundant surface {local.Value}. Already inherited from line {parent.Line}");
        // A local selector list replaces the inherited list of the same kind.
        if (local.Key=="twoSided" && local.Value=="")
        {
            var selection=local.Copy(local.Key);
            selection.Children.AddRange(local.Children);
            if (parent.Value=="true")
            {
                foreach (var name in new[]{"textures","colors"})
                    if (local.Find(name)==null) selection.Children.Add(parent.Copy(name));
            }
            else selection.Children.AddRange(parent.Children.Where(c=>local.Find(c.Key)==null));
            return selection;
        }
        if (local.Value!="" || parent.Value!="") return local;
        var merged=local.Copy(local.Key);
        // Expand grouped keys only while merging so an override for one ID
        // never changes the other members of its inherited group.
        bool textures=local.Key=="textures", colors=local.Key=="colors";
        IEnumerable<Node> Properties(Node node)
        {
            foreach (var child in node.Children)
            {
                if (!(textures && child.Numeric) && !colors) { yield return child; continue; }
                var keys=colors ? child.Key.ToUpperInvariant().Split(' ') :
                    child.Ids(child.Key).Select(id=>id.ToString());
                foreach (var key in keys)
                {
                    var item=child.Copy(key);
                    item.Children.AddRange(child.Children);
                    yield return item;
                }
            }
        }
        var values=Properties(parent).ToDictionary(c=>c.Key);
        var seen=new HashSet<string>();
        foreach (var child in Properties(local))
        {
            if (!seen.Add(child.Key)) throw child.Error($"Duplicate key {child.Key}");
            values[child.Key]=values.TryGetValue(child.Key,out var old) ? Merge(old,child) : child;
        }
        merged.Children.AddRange(values.Values.OrderBy(c=>c.Numeric ? int.Parse(c.Key) : -1));
        return merged;
    }

    public static Node Parse(string path)
    {
        var root = new Node(path,1,1,"rules","");
        var stack = new List<Node>{root};
        var lines = File.ReadAllText(path).Replace("\r\n","\n").Split('\n');
        int previous = 0, depth = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            var raw = lines[i];
            int indent = raw.Length - raw.TrimStart('\t').Length;
            Exception Fail(string msg, int? col = null) => new InvalidDataException($"{path}({i+1},{col ?? indent+1}): {msg}");
            if (raw.Length == 0 || indent == raw.Length) throw Fail("Blank lines and final newlines are forbidden");
            if (raw[indent]==' ') throw Fail("Indent with tabs, not spaces");
            int tab = raw.IndexOf('\t',indent);
            if (tab>=0) throw Fail("Tab outside indentation",tab+1);
            if (char.IsWhiteSpace(raw[^1])) throw Fail("Trailing whitespace",raw.Length);
            var text = raw[indent..];
            bool comment = depth > 0 || text.StartsWith("//") || text.StartsWith("/*");
            if (comment && indent != previous) throw Fail($"Expected {previous} tabs before comment");
            var code = new System.Text.StringBuilder();
            for (int j=0; j<text.Length; j++)
            {
                string pair = j+1<text.Length ? text.Substring(j,2) : "";
                if (depth==0 && pair=="//")
                {
                    if (j!=0 && (text[j-1]!=' ' || j>=2 && text[j-2]==' ') ||
                        j+3>=text.Length || text[j+2]!=' ' || char.IsWhiteSpace(text[j+3]))
                        throw Fail("Expected one space around // and nonempty comment",indent+j+1);
                    break;
                }
                if (pair=="/*")
                {
                    if (depth==0 && j>0 && text[j-1]!=' ') throw Fail("Missing space before block comment");
                    depth++; j++; continue;
                }
                if (pair=="*/")
                {
                    if (--depth<0) throw Fail("Unexpected */");
                    j++;
                    if (depth==0 && j+1<text.Length)
                    {
                        if (text[j+1]!=' ') throw Fail("Missing space after block comment");
                        j++;
                    }
                    continue;
                }
                if (depth==0) code.Append(text[j]);
            }
            text = code.ToString().TrimEnd(' ');
            if (text.Length==0) continue;
            if (text.Contains("  ") || text.StartsWith(' ') || text.Any(c=>char.IsWhiteSpace(c)&&c!=' ') ||
                text.IndexOfAny([',','"','\'','[',']','{','}',';',':'])>=0) throw Fail("Unexpected punctuation or spacing");
            int level = indent;
            if (level>=stack.Count) throw Fail("Expected one tab per level");
            stack.RemoveRange(level+1,stack.Count-level-1);
            var parent = stack[^1];
            if (parent.Value!="") throw Fail("Cannot nest under a scalar");
            bool group = char.IsAsciiDigit(text[0]) || text[0]=='#';
            string[] parts = group ? [text] : text.Split(' ',2);
            if (parent.Find(parts[0])!=null) throw Fail($"Duplicate key {parts[0]}");
            var child = new Node(path,i+1,indent+1,parts[0],parts.Length==1 ? "" : parts[1]);
            parent.Children.Add(child);
            stack.Add(child);
            previous=indent;
        }
        if (depth>0) throw root.Error("Unclosed block comment");
        root.Fields("",true);
        return root;
    }
}
