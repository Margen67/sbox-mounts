param(
    [Parameter(Mandatory)][string] $Sbox,
    [string] $Cache = "$HOME\2009scape\cache\runescape"
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $Sbox).Path
$source = (Resolve-Path -LiteralPath $Cache).Path
if (!(Test-Path -LiteralPath "$root\sbox.exe" -PathType Leaf)) {
    throw "Supply the sbox installation directory containing sbox.exe"
}
foreach ($suffix in 'dat2','idx0','idx1','idx2','idx4','idx7','idx18','idx20','idx255') {
    if (!(Test-Path -LiteralPath "$source\main_file_cache.$suffix" -PathType Leaf)) {
        throw "Missing main_file_cache.$suffix in $source"
    }
}

$folder = Join-Path $root 'mounts\RuneScape'
New-Item -ItemType Directory -Path $folder -Force | Out-Null
$link = Join-Path $folder 'cache'
$current = Get-Item -LiteralPath $link -Force -ErrorAction SilentlyContinue
if ($current) {
    if ($current.LinkType -ne 'Junction' -or $current.Target -notcontains $source) {
        throw "Refusing to replace an existing directory or different link at $link"
    }
} else {
    New-Item -ItemType Junction -Path $link -Target $source | Out-Null
}
Write-Output "Cache junction ready at $link"
