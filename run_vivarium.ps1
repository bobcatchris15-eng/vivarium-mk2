$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
dotnet build (Join-Path $root "src\RenderClient\VivariumMk2.RenderClient.csproj") --configuration Debug
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
& (Join-Path $root ".tools\godot_mono\Godot_v4.7.1-stable_mono_win64\Godot_v4.7.1-stable_mono_win64_console.exe") --path (Join-Path $root "src\RenderClient")
