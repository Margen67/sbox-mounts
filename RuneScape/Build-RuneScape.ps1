[CmdletBinding()]
param(
    [string]$ProjectDir = ${PSScriptRoot},
    [string]$Sbox = "${env:ProgramFiles(x86)}\Steam\steamapps\common\sbox",
    [switch]$Install
)

$ErrorActionPreference = 'Stop'
$project = (Resolve-Path -LiteralPath "${ProjectDir}\RuneScape.sbproj").Path
$engine = (Resolve-Path -LiteralPath ${Sbox}).Path
$managed = "${engine}\bin\managed"
$output = Join-Path ${PSScriptRoot} 'build\RuneScape'
$source = Split-Path -LiteralPath ${project}
$cache = "${engine}\mounts\RuneScape\Assets\2009scape\cache"
$stage = Join-Path ${PSScriptRoot} 'build\source\RuneScape'
$rules = "${stage}\Code\Revision530"
if (!(Test-Path -LiteralPath "${source}\Code\Revision530\overrides.json")) {
    throw "Missing overrides.json in ${source}. Refusing to reuse staged rules."
}
New-Item -ItemType Directory -Path ${rules} -Force | Out-Null
Copy-Item -LiteralPath ${project} -Destination ${stage} -Force
foreach ($old in (Get-ChildItem -LiteralPath "${stage}\Code" -Filter '*.cs' -Recurse -File)) {
    if (${old}.FullName -eq "${rules}\SurfaceRules.g.cs") { continue }
    if (!(Test-Path -LiteralPath (${source} + ${old}.FullName.Substring(${stage}.Length)))) {
        throw "Stale staged source. Clear ${stage} and rebuild."
    }
}
Copy-Item -LiteralPath "${source}\Code" -Destination ${stage} -Recurse -Force
& python "${rules}\generate.py" ${cache}
if (${LASTEXITCODE} -ne 0) { throw 'Surface rule generation failed.' }
$project = "${stage}\RuneScape.sbproj"
$assets = "${output}\Assets"
$shaders = "${assets}\shaders\2009scape"
$dll = "${output}\package.local.runescape.dll"
$files = Get-ChildItem -LiteralPath "${source}\Assets\shaders\2009scape" -Filter '*.shader' -File
if (!${files}) { throw 'No RuneScape shaders found.' }
New-Item -ItemType Directory -Path ${shaders} -Force | Out-Null
Push-Location -LiteralPath ${engine}
try {
    & "${managed}\ProjectBuild.exe" --project ${project} --out ${output}
    if (${LASTEXITCODE} -ne 0 -or !(Test-Path -LiteralPath ${dll})) {
        throw "ProjectBuild failed (exit ${LASTEXITCODE})."
    }
    ${files} | Copy-Item -Destination ${shaders} -Force
    & "${managed}\ShaderCompiler.exe" -slang -assets ${assets}
    if (${LASTEXITCODE} -ne 0) { throw "ShaderCompiler failed (exit ${LASTEXITCODE})." }
    foreach ($file in ${files}) {
        if (!(Test-Path -LiteralPath "${shaders}\$(${file}.Name)_c")) {
            throw "Missing compiled shader for $(${file}.Name)"
        }
    }
    Write-Host "Built ${output}"
    if (${Install}) {
        $mount = "${engine}\mounts\RuneScape"
        $target = "${mount}\Assets\shaders\2009scape"
        New-Item -ItemType Directory -Path ${target} -Force | Out-Null
        Copy-Item -LiteralPath ${dll} -Destination ${mount} -Force
        foreach ($file in ${files}) {
            Copy-Item -LiteralPath "${shaders}\$(${file}.Name)", "${shaders}\$(${file}.Name)_c" -Destination ${target} -Force
        }
        Write-Host "Installed ${mount}"
    }
}
finally {
    Pop-Location
}
