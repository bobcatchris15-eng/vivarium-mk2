[CmdletBinding()]
param(
    [switch]$SkipZip
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root "src\RenderClient"
$godot = Join-Path $root ".tools\godot_mono\Godot_v4.7.1-stable_mono_win64\Godot_v4.7.1-stable_mono_win64_console.exe"
$outputDir = Join-Path $root "builds\VivariumMk2-Windows-x64"
$exe = Join-Path $outputDir "VivariumMk2.exe"
$zip = Join-Path $root "builds\VivariumMk2-Windows-x64.zip"

if (-not (Test-Path $godot)) {
    throw "Godot 4.7.1 .NET was not found at $godot"
}

New-Item -ItemType Directory -Force -Path $outputDir | Out-Null

dotnet build (Join-Path $project "VivariumMk2.RenderClient.csproj") --configuration Release
if ($LASTEXITCODE -ne 0) { throw "Release build failed" }

& $godot --headless --path $project --export-release "Windows Desktop" $exe
if ($LASTEXITCODE -ne 0) { throw "Godot Windows export failed" }
if (-not (Test-Path $exe)) { throw "Godot did not produce $exe" }
$managedAssembly = Get-ChildItem $outputDir -Recurse -Filter "VivariumMk2.RenderClient.dll" | Select-Object -First 1
if ($null -eq $managedAssembly) {
    throw "Godot produced an incomplete export without the C# runtime assembly. Check the export log for .NET errors."
}

# VivariumController currently loads these assets and simulation definitions
# directly from disk rather than through Godot's packed resource filesystem.
$copies = @(
    @{ Source = "data"; Destination = "data" },
    @{ Source = "src\RenderClient\assets\models"; Destination = "src\RenderClient\assets\models" },
    @{ Source = "src\RenderClient\assets\photogrammetry"; Destination = "src\RenderClient\assets\photogrammetry" },
    @{ Source = "src\RenderClient\assets\species"; Destination = "src\RenderClient\assets\species" },
    @{ Source = "src\RenderClient\assets\textures"; Destination = "src\RenderClient\assets\textures" }
)

foreach ($copy in $copies) {
    $source = Join-Path $root $copy.Source
    $destination = Join-Path $outputDir $copy.Destination
    & robocopy $source $destination /E /XF *.import *.uid /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -gt 7) { throw "Failed to copy runtime files from $source (robocopy exit $LASTEXITCODE)" }
}

New-Item -ItemType Directory -Force -Path (Join-Path $outputDir "saves") | Out-Null
@(
    "Vivarium Mk 2 - Windows x64",
    "",
    "Run VivariumMk2.exe to start the application.",
    "The .NET 8 runtime is included; no separate .NET installation is required.",
    "Keep every exported file and folder beside the executable.",
    "World saves are written to the saves folder beside the executable."
) | Set-Content -Path (Join-Path $outputDir "README.txt") -Encoding utf8

if (-not $SkipZip) {
    # bsdtar handles freshly exported executables without Compress-Archive's sharing-lock failures.
    & tar.exe -a -cf $zip -C (Split-Path $outputDir -Parent) (Split-Path $outputDir -Leaf)
    if ($LASTEXITCODE -ne 0) { throw "Failed to create Windows build ZIP" }
    Write-Output "ZIP: $zip"
}

Write-Output "Windows build: $outputDir"
