param([string]$Blender = 'C:\Program Files (x86)\Steam\steamapps\common\Blender\blender.exe')
$ErrorActionPreference = 'Stop'
if (-not (Test-Path -LiteralPath $Blender -PathType Leaf)) {
    $Blender = (Get-Command blender.exe -CommandType Application).Source
}
& $Blender --background --factory-startup --python-exit-code 1 --python (Join-Path $PSScriptRoot 'forest.py')
if ($LASTEXITCODE -ne 0) { throw "Blender export failed with exit code $LASTEXITCODE" }
