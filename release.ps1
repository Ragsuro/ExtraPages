# Makes every file a GitHub release needs, in dist\:
#   ExtraPages.zip              the mod (also installed into your game, like any Release build)
#   ExtraPagesLauncher.exe      the launcher for Windows
#   ExtraPagesLauncher-linux    the launcher for Linux
# Close the game first. Run from the repo root:  powershell -ExecutionPolicy Bypass -File release.ps1
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

dotnet build -c Release
if ($LASTEXITCODE) { throw 'Mod build failed (is the game still open?)' }

foreach ($os in @(@{ Rid = 'win-x64'; From = 'ExtraPagesLauncher.exe'; To = 'ExtraPagesLauncher.exe' },
                  @{ Rid = 'linux-x64'; From = 'ExtraPagesLauncher'; To = 'ExtraPagesLauncher-linux' })) {
    $out = "launcher\bin\publish\$($os.Rid)"
    dotnet publish launcher -c Release -r $os.Rid -o $out
    if ($LASTEXITCODE) { throw "Launcher build failed ($($os.Rid))" }
    Copy-Item "$out\$($os.From)" "dist\$($os.To)" -Force
}

if (-not (Test-Path launcher\art\logo.png)) { Write-Warning 'launcher\art\ is missing: the launcher was built without the game art.' }
Write-Host "`nAttach these to the GitHub release (not as a prerelease, or the launcher won't see it):" -ForegroundColor Green
Get-ChildItem dist -File | Where-Object Name -in 'ExtraPages.zip', 'ExtraPagesLauncher.exe', 'ExtraPagesLauncher-linux' | ForEach-Object { "  $($_.FullName)" }
