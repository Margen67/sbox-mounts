using RuneScape;
using System.Diagnostics;

try
{
    for (int i=0;i<args.Length;i++)
    {
        if (i==0 && args[i] is "check" or "inspect") continue;
        if (i==0 && args[i]=="install") continue;
        if (args[i] is "--cache" or "--engine" or "--rules" or "--output" or "--model" or "--texture")
        {
            if (++i>=args.Length || args[i].StartsWith("--")) throw new ArgumentException($"Missing value for {args[i-1]}");
            continue;
        }
        throw new ArgumentException($"Unknown argument {args[i]}");
    }
    var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../.."));
    string Option(string name) => Array.IndexOf(args,name) is int i && i>=0 ?
        i+1<args.Length ? args[i+1] : throw new ArgumentException($"Missing {name} value") : null;
    var home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    var steam=OperatingSystem.IsWindows() ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Steam")
        : OperatingSystem.IsMacOS() ? Path.Combine(home,"Library/Application Support/Steam") : Path.Combine(home,".local/share/Steam");
    var engine=Path.GetFullPath(Option("--engine") ?? Environment.GetEnvironmentVariable("FACEPUNCH_ENGINE") ?? Path.Combine(steam,"steamapps/common/sbox"));
    var mount=Path.Combine(engine,"mounts/RuneScape");
    var install=args.FirstOrDefault()=="install";
    var folder=Path.Combine(mount,"Assets/2009scape");
    var installed=Path.Combine(folder,"cache");
    var custom=Option("--cache") ?? Environment.GetEnvironmentVariable("RS_CACHE_PATH");
    if (string.IsNullOrWhiteSpace(custom)) custom=null;
    var linkData=OperatingSystem.IsWindows() || OperatingSystem.IsLinux();
    var cache=Path.GetFullPath(custom ?? (linkData && !Directory.Exists(installed)
        ? InstallData.DefaultCache(home) : installed));
    var data=new InstallData();
    if (install && linkData)
    {
        if (!Directory.Exists(Path.Combine(engine,"bin/managed"))) throw new DirectoryNotFoundException($"Invalid s&box installation: {engine}");
        cache=data.Prepare(folder,root,cache,custom!=null);
    }
    var build=Path.Combine(root,"build");
    if (args.FirstOrDefault()=="inspect")
    {
        int? Filter(string key) => Option(key) is {} s ? ushort.Parse(s) : null;
        Mesh.Inspect(cache,Path.Combine(build,"inspection"),Filter("--model"),Filter("--texture"));
        return 0;
    }
    var source=Path.Combine(root,"Code");
    var rules=Option("--rules") ?? Path.Combine(source,"Revision530/overrides.rules");
    var generated=new Generator(new Cache530(new BaseFileSystem(cache))).Generate(Node.Parse(rules));
    var stage=Path.Combine(build,"source","RuneScape");
    if (Option("--output")!=null && args.FirstOrDefault()!="check") throw new ArgumentException("--output is available for check only");
    string file=Path.Combine(Option("--output") ?? Path.Combine(stage,"Code","Revision530"),"SurfaceRules.g.cs");
    Directory.CreateDirectory(Path.GetDirectoryName(file));
    File.WriteAllText(file,generated);
    if (args.FirstOrDefault()=="check") return 0;
    void Copy(string src,string dst)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dst));
        File.Copy(src,dst,true);
    }
    foreach (var path in Directory.EnumerateFiles(Path.Combine(stage,"Code"),"*.cs",SearchOption.AllDirectories))
        if (path!=file && !File.Exists(Path.Combine(root,Path.GetRelativePath(stage,path)))) throw new IOException($"Stale staged file: {path}");
    foreach (var path in Directory.EnumerateFiles(source,"*.cs",SearchOption.AllDirectories))
        if (Path.GetFileName(path)!="SurfaceRules.g.cs") Copy(path,Path.Combine(stage,Path.GetRelativePath(root,path)));
    string project=Path.Combine(stage,"RuneScape.sbproj");
    Copy(Path.Combine(root,"RuneScape.sbproj"),project);
    void Run(string name,params string[] options)
    {
        var path=Path.Combine(engine,"bin/managed",name);
        var exe=OperatingSystem.IsWindows() ? path+".exe" : path;
        var info=new ProcessStartInfo(exe){WorkingDirectory=engine};
        if (!File.Exists(exe))
        {
            if (!File.Exists(path+".dll")) throw new FileNotFoundException($"Missing s&box tool {path}");
            info.FileName="dotnet";
            info.ArgumentList.Add(path+".dll");
        }
        foreach (var arg in options) info.ArgumentList.Add(arg);
        using var proc=Process.Start(info);
        proc.WaitForExit();
        if (proc.ExitCode!=0) throw new InvalidOperationException($"{name} exited {proc.ExitCode}");
    }
    var output=Path.Combine(build,"RuneScape");
    var dll=Path.Combine(output,"package.local.runescape.dll");
    Run("ProjectBuild","--project",project,"--out",output);
    if (!File.Exists(dll)) throw new FileNotFoundException(dll);
    const string shaders="Assets/shaders/2009scape";
    var files=Directory.GetFiles(Path.Combine(root,shaders),"*.shader").Select(path=>Path.Combine(shaders,Path.GetFileName(path))).ToArray();
    if (files.Length==0) throw new FileNotFoundException("No shaders");
    foreach (var path in files) Copy(Path.Combine(root,path),Path.Combine(output,path));
    Run("ShaderCompiler","-slang","-assets",Path.Combine(output,"Assets"));
    foreach (var path in files)
        if (!File.Exists(Path.Combine(output,path+"_c"))) throw new FileNotFoundException(path+"_c");
    if (install)
    {
        data.Connect();
        Copy(dll,Path.Combine(mount,Path.GetFileName(dll)));
        foreach (var path in files.SelectMany(p=>new[]{p,p+"_c"})) Copy(Path.Combine(output,path),Path.Combine(mount,path));
    }
    return 0;
}
catch (Exception e)
{
    // MSBuild's terminal logger hides plain stderr when an Exec task fails.
    var message=e.Message;
    if (args.FirstOrDefault()=="install")
    {
        var location=System.Text.RegularExpressions.Regex.Match(message, @"^.+?\(\d+,\d+\): ");
        message=location.Success ? message.Insert(location.Length,"error RS0001: Invalid override. ") : $"RuneScape : error RS0002: {message}";
    }
    Console.Error.WriteLine(message);
    return args.FirstOrDefault()=="install" ? 2 : 1;
}
