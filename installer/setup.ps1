# Installs or removes the Birds Hunting Guns mod. Install.bat and Uninstall.bat start this file.
# It only touches the game's own folder: no downloads, no registry changes, no saves.
param([switch]$Uninstall, [string]$GameFolder, [switch]$Yes, [switch]$Elevated)
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$exe = 'Birds Hunting.exe'; $modName = 'BirdsHuntingRifles'; $settings = 'local.birdshunting.rifles.cfg'; $marker = 'loader-came-with-this-mod.txt'
$loaderFiles = 'winhttp.dll', 'doorstop_config.ini', '.doorstop_version', 'changelog.txt'

function Write-Line([string]$text, [string]$colour = 'Gray') { Write-Host "  $text" -ForegroundColor $colour }
function Stop-Here([int]$code) { if (-not $Yes) { Write-Host ''; [void](Read-Host '  Press Enter to close this window') }; exit $code }
function Stop-With([string[]]$lines) { Write-Host ''; Write-Line $lines[0] 'Yellow'; foreach ($l in ($lines | Select-Object -Skip 1)) { Write-Line $l }; Stop-Here 1 }
function Test-Game([string]$folder) { return [bool]($folder -and (Test-Path -LiteralPath (Join-Path $folder $exe) -PathType Leaf)) }

# Steam keeps a list of all the folders (and drives) it installs games to
function Find-Game {
    $steam = @()
    foreach ($k in @(@('HKCU:\Software\Valve\Steam', 'SteamPath'), @('HKLM:\SOFTWARE\WOW6432Node\Valve\Steam', 'InstallPath'), @('HKLM:\SOFTWARE\Valve\Steam', 'InstallPath'))) {
        try { $steam += (Get-ItemProperty -Path $k[0] -Name $k[1] -ErrorAction Stop).($k[1]) } catch { }
    }
    $steam += (Join-Path ${env:ProgramFiles(x86)} 'Steam')
    $libraries = @()
    foreach ($s in ($steam | Where-Object { $_ })) {
        $s = $s -replace '/', '\'; $libraries += $s
        $list = Join-Path $s 'steamapps\libraryfolders.vdf'
        if (Test-Path -LiteralPath $list) {
            foreach ($m in [regex]::Matches([IO.File]::ReadAllText($list), '"path"\s+"((?:[^"\\]|\\.)*)"')) { $libraries += ($m.Groups[1].Value -replace '\\\\', '\') }
        }
    }
    foreach ($l in ($libraries | Select-Object -Unique)) {
        $folder = Join-Path $l 'steamapps\common\Birds Hunting'
        if (Test-Game $folder) { return $folder }
    }
    return $null
}

function Select-Game {
    Write-Line 'I could not find Birds Hunting by myself.' 'Yellow'
    Write-Line 'In Steam: right-click BIRDS HUNTING > Manage > Browse local files. That is the folder to pick now.'
    Add-Type -AssemblyName System.Windows.Forms
    $pick = New-Object System.Windows.Forms.FolderBrowserDialog
    $pick.Description = "Pick the Birds Hunting folder (the one with '$exe' in it)"; $pick.ShowNewFolderButton = $false
    $front = New-Object System.Windows.Forms.Form; $front.TopMost = $true
    if ($pick.ShowDialog($front) -eq 'OK') {
        if (Test-Game $pick.SelectedPath) { return $pick.SelectedPath }
        $inside = Join-Path $pick.SelectedPath 'Birds Hunting'
        if (Test-Game $inside) { return $inside }
    }
    return $null
}

function Test-Write([string]$folder) {
    $probe = Join-Path $folder ('write-test-' + [guid]::NewGuid().ToString('N'))
    try { [IO.File]::WriteAllText($probe, 'x'); [IO.File]::Delete($probe); return $true } catch { return $false }
}

function Copy-Tree([string]$from, [string]$to, [string]$what) {
    $files = @(Get-ChildItem -LiteralPath $from -Recurse -File -Force); $n = 0
    foreach ($f in $files) {
        $target = Join-Path $to $f.FullName.Substring($from.Length).TrimStart('\')
        [void][IO.Directory]::CreateDirectory((Split-Path -Parent $target))
        [IO.File]::Copy($f.FullName, $target, $true)
        $n++; if ($n % 10 -eq 0) { Write-Progress -Activity $what -PercentComplete (100 * $n / $files.Count) }
    }
    Write-Progress -Activity $what -Completed
}

try {
    $host.UI.RawUI.WindowTitle = 'Birds Hunting Guns'
} catch { }
Write-Host ''
Write-Host '  =====================================' -ForegroundColor DarkYellow
Write-Host '    BIRDS HUNTING GUNS' -ForegroundColor Yellow
Write-Host '  =====================================' -ForegroundColor DarkYellow
Write-Host ''

try {
    # 1. the game
    if ($GameFolder) { if (-not (Test-Game $GameFolder)) { Stop-With 'That is not the Birds Hunting folder:', $GameFolder } }
    else { $GameFolder = Find-Game; if (-not $GameFolder) { $GameFolder = Select-Game } }
    if (-not $GameFolder) { Stop-With 'Birds Hunting was not found, so nothing was changed.', 'Install the game in Steam first, then run this again.' }
    Write-Line "Found the game: $GameFolder"

    while (Get-Process -Name 'Birds Hunting' -ErrorAction SilentlyContinue) {
        if ($Yes) { Stop-With 'The game is running. Close it first.' }
        Write-Host ''; Write-Line 'The game is running. Please close it.' 'Yellow'
        [void](Read-Host '  Press Enter when it is closed')
    }
    if (-not (Test-Write $GameFolder)) {
        if ($Elevated) { Stop-With 'Windows does not let me write to the game folder, so nothing was changed.', 'Is another program using it?' }
        Write-Line 'Windows will ask for permission to change the game folder. Click Yes.' 'Yellow'
        $again = "-NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$($MyInvocation.MyCommand.Path)`" -Elevated -GameFolder `"$($GameFolder.TrimEnd('\'))`""
        if ($Uninstall) { $again += ' -Uninstall' }
        try { Start-Process powershell.exe -Verb RunAs -ArgumentList $again } catch { Stop-With 'Permission was not given, so nothing was changed.' }
        exit 0
    }

    $loader = Join-Path $GameFolder 'BepInEx'; $plugins = Join-Path $loader 'plugins'; $mod = Join-Path $plugins $modName; $config = Join-Path $loader "config\$settings"

    if ($Uninstall) {
        # 2a. remove
        if (-not (Test-Path -LiteralPath $mod)) { Stop-With 'The mod is not installed, so there is nothing to remove.' }
        if (-not $Yes) {
            Write-Host ''; Write-Line 'This removes the new guns from the game. Your saved hunts stay.'
            if ((Read-Host '  Type Y and press Enter to remove the mod') -notmatch '^\s*y') { Stop-With 'Nothing was changed.' }
        }
        $ours = Test-Path -LiteralPath (Join-Path $mod $marker)
        Remove-Item -LiteralPath $mod -Recurse -Force
        foreach ($f in $config, ($config -replace '\.cfg$', '.gnomes.txt')) { if (Test-Path -LiteralPath $f) { Remove-Item -LiteralPath $f -Force } }
        $others = @(foreach ($d in $plugins, (Join-Path $loader 'patchers')) { if (Test-Path -LiteralPath $d) { Get-ChildItem -LiteralPath $d -Force } })
        if ($ours -and $others.Count -eq 0) {
            Remove-Item -LiteralPath $loader -Recurse -Force
            foreach ($f in $loaderFiles) { $p = Join-Path $GameFolder $f; if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Force } }
        } elseif ($others.Count) { Write-Line 'You have other mods too, so the mod loader (BepInEx) stays.' }
        Write-Host ''; Write-Line 'DONE! The mod is gone and the game is back to normal.' 'Green'
        Write-Line 'New guns you own in a saved hunt turn into the game''s ordinary shotguns.'
        Stop-Here 0
    }

    # 2b. install
    $new = Join-Path $here 'BepInEx\plugins\BirdsHuntingRifles'
    $expected = Join-Path $here 'files.txt'
    $broken = -not (Test-Path -LiteralPath $expected)
    if (-not $broken) {
        foreach ($line in [IO.File]::ReadAllLines($expected)) {
            $size, $name = $line -split ' ', 2; $f = New-Object IO.FileInfo (Join-Path $here $name)
            if (-not $f.Exists -or $f.Length -ne [long]$size) { $broken = $true; Write-Line "missing or damaged: $name"; break }
        }
    }
    if ($broken) { Stop-With 'Some files of the download are missing, so nothing was changed.', 'Download the zip again, right-click it, choose "Extract All..." and run Install from the new folder.', 'If it happens again, your virus scanner may have taken a file away.' }
    $drive = New-Object IO.DriveInfo ([IO.Path]::GetPathRoot($GameFolder))
    if ($drive.AvailableFreeSpace -lt 1GB) { Stop-With 'There is not enough free space on the drive with the game (1 GB is needed). Nothing was changed.' }

    $core = Join-Path $loader 'core\BepInEx.dll'; $haveLoader = $false
    if (Test-Path -LiteralPath $core) {
        $version = [Diagnostics.FileVersionInfo]::GetVersionInfo($core)
        if ($version.FileMajorPart -gt 5) { Stop-With 'This game has a newer kind of mod loader (BepInEx 6) that this mod cannot use. Nothing was changed.' }
        $haveLoader = $version.FileMajorPart -eq 5 -and $version.FileMinorPart -eq 4 -and $version.FileBuildPart -ge 21
    }
    $ours = (Test-Path -LiteralPath (Join-Path $mod $marker)) -or -not (Test-Path -LiteralPath $core)
    $update = Test-Path -LiteralPath $mod
    Write-Line $(if ($update) { 'Updating the mod... (your settings and gun parts stay)' } else { 'Installing the mod...' })

    # everything is copied first and swapped in last, so a problem halfway leaves the old version working
    $fresh = Join-Path $loader "$modName.new"
    if (Test-Path -LiteralPath $fresh) { Remove-Item -LiteralPath $fresh -Recurse -Force }
    Copy-Tree $new $fresh 'Copying the guns'
    if ($ours) { [IO.File]::WriteAllText((Join-Path $fresh $marker), 'The mod loader BepInEx was installed together with this mod. Uninstall removes it too if no other mod uses it.') }
    if (-not $haveLoader) { Copy-Tree (Join-Path $here 'BepInEx\core') (Join-Path $loader 'core') 'Copying the mod loader' }
    foreach ($f in $loaderFiles) {
        $p = Join-Path $GameFolder $f
        if (-not $haveLoader -or -not (Test-Path -LiteralPath $p)) { [IO.File]::Copy((Join-Path $here $f), $p, $true) }
    }
    $start = Join-Path $GameFolder 'doorstop_config.ini'; $text = [IO.File]::ReadAllText($start)
    if ($text -match '(?m)^enabled\s*=\s*false') { [IO.File]::WriteAllText($start, ($text -replace '(?m)^enabled\s*=\s*false', 'enabled = true')) }      # mods had been switched off
    [void][IO.Directory]::CreateDirectory($plugins)
    if ($update) { Remove-Item -LiteralPath $mod -Recurse -Force }
    [IO.Directory]::Move($fresh, $mod)

    Write-Host ''
    Write-Line 'DONE! The new guns are in the game.' 'Green'
    Write-Host ''
    Write-Line 'Start Birds Hunting from Steam like always.'
    Write-Line 'The first start takes a little longer. The new guns are in the gun shop,'
    Write-Line 'their rounds are next to the shells at every ammo board. Rockets and'
    Write-Line 'grenades are at the stall with the dynamite crate: hold F to throw.'
    Write-Host ''
    Write-Line 'You can delete the downloaded zip and this folder now.'
    Stop-Here 0
}
catch {
    Stop-With 'Something went wrong:', $_.Exception.Message, 'Close the game and Steam, then run this again. If it keeps happening, send a photo of this window to the friend who gave you the mod.'
}
