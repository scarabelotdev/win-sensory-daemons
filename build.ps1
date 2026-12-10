param(
    [string]$Configuration = "Release",
    [string]$OutDir = "dist"
)

$ErrorActionPreference = "Stop"
Write-Host "Building WinSensoryDaemons ($Configuration)..." -ForegroundColor Cyan
dotnet build "$PSScriptRoot\WinSensoryDaemons.sln" -c $Configuration
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$projects = @("Seer", "Typer", "Clipper", "Ears")
foreach ($p in $projects) {
    $dest = Join-Path $PSScriptRoot "$OutDir\$p"
    Write-Host "Publishing $p -> $dest" -ForegroundColor Green
    dotnet publish "$PSScriptRoot\src\$p\$p.csproj" -c $Configuration -o $dest --no-restore
}
Write-Host "Done! All 4 native Windows daemons published to $OutDir\" -ForegroundColor Yellow
