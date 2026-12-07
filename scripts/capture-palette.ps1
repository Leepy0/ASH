# Renders the ASH palette outside ZWCAD to docs/images/palette-preview.png (280x760; -Width 260 to check the minimum width). Needs only the .NET SDK.
# -Step 1..7 or 3D picks the work step, -List 0..4 opens a list (문제, 찾기, 그룹, 루트, 원인), -Sample fills it with made-up steps, problems and lists.
param([string]$Step = "1", [int]$Width = 280, [int]$List = -1, [switch]$Sample, [string]$Out = "$PSScriptRoot\..\docs\images\palette-preview.png")
$ErrorActionPreference = 'Stop'
dotnet build "$PSScriptRoot\..\src\ASH.Plugin\ASH.Plugin.csproj" -c Debug -v q -nologo
if ($LASTEXITCODE) { exit $LASTEXITCODE }
dotnet build "$PSScriptRoot\PaletteHost\PaletteHost.csproj" -c Debug -v q -nologo
if ($LASTEXITCODE) { exit $LASTEXITCODE }
$out = [IO.Path]::GetFullPath($Out)
$a = @("`"$out`"", $Step, $Width, "--list", $List)
if ($Sample) { $a += "--sample" }
$p = Start-Process "$PSScriptRoot\PaletteHost\bin\Debug\net48\PaletteHost.exe" -ArgumentList $a -Wait -PassThru
if ($p.ExitCode) { exit $p.ExitCode }
Write-Host "saved $out"
