param(
    [Parameter(Mandatory)][string] $Sbox,
    [string] $Cache = "$HOME\2009scape\cache\runescape",
    [string] $MusicCache = "$PSScriptRoot\..\..\2009scape\Server\data\cache",
    [string] $Configs = "$PSScriptRoot\..\..\2009scape\Server\data\configs"
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $Sbox).Path
$targets = @{
    cache = (Resolve-Path -LiteralPath $Cache).Path
    configs = (Resolve-Path -LiteralPath $Configs).Path
}
if (Test-Path -LiteralPath (Join-Path ${MusicCache} 'main_file_cache.idx14')) {
    $targets.music = (Resolve-Path -LiteralPath ${MusicCache}).Path
}
if (!(Test-Path -LiteralPath "$root\sbox.exe" -PathType Leaf)) {
    throw "Supply the sbox installation directory containing sbox.exe"
}
foreach ($suffix in 'dat2','idx0','idx1','idx2','idx3','idx4','idx5','idx7','idx8','idx9','idx12','idx16','idx18','idx19','idx20','idx23','idx26','idx255') {
    if (!(Test-Path -LiteralPath (Join-Path $targets.cache "main_file_cache.$suffix") -PathType Leaf)) {
        throw "Missing main_file_cache.$suffix"
    }
}
foreach ($file in 'npc_configs.json','npc_spawns.json','item_configs.json','door_configs.json','xteas.json') {
    if (!(Test-Path -LiteralPath (Join-Path $targets.configs $file) -PathType Leaf)) {
        throw "Missing $file in the server configs directory"
    }
}

$mount = Join-Path $root 'mounts\RuneScape'
$folder = Join-Path $mount 'Assets\2009scape'
New-Item -ItemType Directory -Path $folder -Force | Out-Null
foreach ($name in $targets.Keys) {
    $link = Join-Path $folder $name
    $item = Get-Item -LiteralPath $link -Force -ErrorAction SilentlyContinue
    if ($item) {
        if ($item.LinkType -ne 'Junction' -or $item.Target -notcontains $targets[$name]) {
            throw "Refusing to replace an existing directory or different link at $link"
        }
    } else {
        New-Item -ItemType Junction -Path $link -Target $targets[$name] | Out-Null
    }
    Write-Output "$link -> $($targets[$name])"
}

# Only unlink the previous layout when it points at the same source.
foreach ($name in $targets.Keys) {
    $old = Get-Item -LiteralPath (Join-Path $mount $name) -Force -ErrorAction SilentlyContinue
    if ($old.LinkType -in 'Junction','SymbolicLink' -and $old.Target -contains $targets[$name]) {
        [System.IO.Directory]::Delete($old.FullName, $false)
    }
}
