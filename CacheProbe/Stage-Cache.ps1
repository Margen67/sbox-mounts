param([string]$Cache = (Join-Path $HOME '2009scape/cache/runescape'))
$ErrorActionPreference = 'Stop'
$files = foreach ($ext in 'dat2','idx255','idx7','idx5') {
    Get-Item -LiteralPath (Join-Path $Cache "main_file_cache.$ext")
}
$dest = Join-Path $PSScriptRoot 'Assets/scapetest/cache'
New-Item -ItemType Directory -Path $dest -Force | Out-Null
foreach ($file in $files) {
    $target = Join-Path $dest $file.Name
    if (Test-Path -LiteralPath $target) { throw "Staged file already exists at $target. Use a fresh project copy." }
}
foreach ($file in $files) {
    Copy-Item -LiteralPath $file.FullName -Destination $dest
}
Write-Output 'Staged four local files. Open CacheProbe.sbproj in the s&box editor. Keep this project private.'
