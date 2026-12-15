# Installs or removes Extra Pages (BepInEx + the mod) in the DEATH NOTE Killer Within folder.
# Started by "Install Extra Pages.bat" / "Uninstall Extra Pages.bat"; players never run this directly.
# Modes: install, uninstall, find (only prints the game folder; for testing).
param([ValidateSet("install", "uninstall", "find")][string]$Mode = "install")
$ErrorActionPreference = "Stop"
$GameName = "DEATH NOTE Killer Within"
$Exe = "$GameName.exe"
# Everything the installer puts in the game folder; uninstall removes exactly these.
$Ours = "BepInEx", "dotnet", "winhttp.dll", "doorstop_config.ini", ".doorstop_version", "changelog.txt"

function Find-Game {
    # Steam lists every library folder (C:, other drives) in libraryfolders.vdf.
    $steam = (Get-ItemProperty "HKCU:\Software\Valve\Steam" -ErrorAction SilentlyContinue).SteamPath
    $libraries = @()
    if ($steam) {
        $libraries += $steam
        $vdf = Join-Path $steam "steamapps\libraryfolders.vdf"
        if (Test-Path $vdf) {
            $libraries += [regex]::Matches((Get-Content $vdf -Raw), '"path"\s+"([^"]+)"') | ForEach-Object { $_.Groups[1].Value -replace '\\\\', '\' }
        }
    }
    foreach ($lib in $libraries | Select-Object -Unique) {
        $dir = Join-Path $lib "steamapps\common\$GameName"
        if (Test-Path (Join-Path $dir $Exe)) { return $dir }
    }
    return $null
}

function Ask-Game {
    Add-Type -AssemblyName System.Windows.Forms
    $dialog = New-Object System.Windows.Forms.FolderBrowserDialog
    $dialog.Description = "Couldn't find the game automatically. Select the folder that contains $Exe"
    while ($dialog.ShowDialog() -eq "OK") {
        if (Test-Path (Join-Path $dialog.SelectedPath $Exe)) { return $dialog.SelectedPath }
        Write-Host "That folder doesn't contain $Exe. Try again." -ForegroundColor Yellow
    }
    return $null
}

$game = Find-Game
if ($Mode -eq "find") { if ($game) { $game } else { "not found" }; exit }
if (-not $game) { $game = Ask-Game }
if (-not $game) { Write-Host "No game folder selected. Nothing was changed." -ForegroundColor Yellow; exit 1 }
Write-Host "Game folder: $game"

while (Get-Process -Name $GameName -ErrorAction SilentlyContinue) {
    Read-Host "The game is running. Close it, then press Enter" | Out-Null
}

if ($Mode -eq "install") {
    $files = $PSScriptRoot # this script ships inside the files\ folder it installs from
    if (-not (Test-Path (Join-Path $files "BepInEx"))) { Write-Host "The 'files' folder is missing. Extract the whole zip first, then run the installer again." -ForegroundColor Red; exit 1 }
    # -Force lists ".doorstop_version" too; this script stays behind in the zip.
    Get-ChildItem $files -Force | Where-Object Name -ne "setup.ps1" | Copy-Item -Destination $game -Recurse -Force
    Write-Host ""
    Write-Host "Extra Pages is installed." -ForegroundColor Green
    Write-Host "Start the game from Steam. The FIRST launch takes a few minutes and the window may stay blank: that's normal, just wait."
    Write-Host "Check it worked: in Training, a 'Shinigami Eyes' card appears next to the Investigator."
}
else {
    $present = $Ours | Where-Object { Test-Path (Join-Path $game $_) }
    if (-not $present) { Write-Host "Extra Pages isn't installed in $game. Nothing to remove."; exit }
    Write-Host "This removes Extra Pages, BepInEx, and their settings and logs from the game folder."
    if ((Read-Host "Type Y and press Enter to continue") -ne "Y") { Write-Host "Cancelled. Nothing was changed."; exit }
    foreach ($item in $present) { Remove-Item (Join-Path $game $item) -Recurse -Force }
    Write-Host "Extra Pages is removed. The game is back to normal." -ForegroundColor Green
}
