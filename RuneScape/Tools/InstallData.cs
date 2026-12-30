using System.Diagnostics;

sealed class InstallData
{
    static readonly string[] CacheFiles = "dat2 idx0 idx1 idx2 idx3 idx4 idx5 idx7 idx8 idx9 idx12 idx16 idx18 idx19 idx20 idx23 idx26 idx255"
        .Split().Select(ext => "main_file_cache." + ext).ToArray();

    public static string DefaultCache(string home)
    {
        var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        string[] locations = OperatingSystem.IsLinux() ?
            [!string.IsNullOrEmpty(xdg) && Path.IsPathFullyQualified(xdg) ? xdg : Path.Combine(home, ".local/share"),
             Path.Combine(home, ".var/app/org._2009scape.Launcher/data")] :
            [home, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)];
        var paths = locations.Select(dir => Path.Combine(dir, "2009scape/cache/runescape")).ToArray();
        return paths.FirstOrDefault(dir => CacheFiles.All(file => File.Exists(Path.Combine(dir, file))))
            ?? paths.FirstOrDefault(Directory.Exists) ?? paths[0];
    }

    readonly List<(string Link, string Source)> pending = new();

    public string Prepare(string folder, string root, string cache, bool explicitCache)
    {
        var server = Path.GetFullPath(Path.Combine(root, "../../2009scape/Server/data"));
        var selected = Check("cache", cache, CacheFiles);
        Check("configs", Path.Combine(server, "configs"),
            ["npc_configs.json", "npc_spawns.json", "item_configs.json", "door_configs.json", "xteas.json"]);
        Check("music", Path.Combine(server, "cache"), ["main_file_cache.idx14"], optional: true);
        return selected;

        string Check(string name, string source, string[] files, bool optional = false)
        {
            var link = Path.Combine(folder, name);
            var info = new DirectoryInfo(link);
            bool exists = info.Exists;
            if (!exists && (info.LinkTarget != null || File.Exists(link)))
                throw new IOException($"Invalid directory or broken link at {link}");
            if (!exists && optional && !File.Exists(Path.Combine(source, files[0]))) return null;
            var path = exists ? link : source;
            var hint = name == "cache" ? " Specify the cache directory with -p:CachePath=your/path/to/runescape." : "";
            if (name == "cache" && explicitCache && !Directory.Exists(source))
                throw new DirectoryNotFoundException($"Missing cache directory: {source}.{hint}");
            if (!Directory.Exists(path))
                throw new DirectoryNotFoundException($"Missing {name} directory: {path}.{hint}");
            foreach (var file in files)
                if (!File.Exists(Path.Combine(path, file)))
                    throw new FileNotFoundException($"Missing {file} in {path}.{hint}");
            if (!exists) pending.Add((link, source));
            else if (name == "cache" && explicitCache)
            {
                string Resolve(string dir) => Path.TrimEndingDirectorySeparator(
                    Directory.ResolveLinkTarget(dir, true)?.FullName ?? Path.GetFullPath(dir));
                if (!string.Equals(Resolve(link), Resolve(source), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                    throw new IOException($"Installed cache {link} differs from CachePath {source}. Refusing to replace it.");
            }
            return path;
        }
    }

    public void Connect()
    {
        foreach (var (link, source) in pending)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(link));
            if (OperatingSystem.IsLinux())
            {
                Directory.CreateSymbolicLink(link, source);
                continue;
            }
            // Pass paths as data so cmd never interprets path characters as commands.
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                "/d /v:off /c mklink /J \"%RS_LINK%\" \"%RS_SOURCE%\"") { UseShellExecute = false };
            start.Environment["RS_LINK"] = link;
            start.Environment["RS_SOURCE"] = source;
            using var process = Process.Start(start);
            process.WaitForExit();
            if (process.ExitCode != 0 || !Directory.Exists(link))
                throw new IOException($"Could not create junction {link} to {source}");
        }
    }
}
