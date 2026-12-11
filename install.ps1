<#
.SYNOPSIS
  Installs, updates or removes the Vehicle Tracking add-in for Revit 2021-2027.

.EXAMPLE
  .\install.ps1                                   # current user, every Revit version found
  .\install.ps1 -Versions 2024,2025               # current user, chosen versions
  .\install.ps1 -AllUsers                         # whole PC (run as administrator) - for IT / Intune / SCCM
  .\install.ps1 -SharedLibrary "\\server\BIM\VehicleTracking\Vehicles.xml"
  .\install.ps1 -Uninstall                        # remove (add -AllUsers to remove a machine-wide install)
  .\install.ps1 -AllUsers -NoUpdateCheck          # IT: no update prompts (users cannot update a machine-wide install anyway)

.NOTES
  - Installs into a versioned folder (VehicleTracking-<version>) so a new version can be installed while Revit is
    open; it takes effect the next time Revit starts. Older VehicleTracking* folders are removed when not in use.
  - Files are unblocked (downloaded DLLs are otherwise refused by Revit).
  - Exit code 0 = success, 1 = failure (for deployment tools).
#>
[CmdletBinding()]
param(
    [string[]]$Versions,
    [switch]$AllUsers,
    [switch]$Uninstall,
    [string]$SharedLibrary,
    [string]$UpdateRepo,        # GitHub "owner/name" to check for updates (default is built into the add-in)
    [switch]$NoUpdateCheck      # turn off the automatic update check at Revit start (e.g. IT-managed installs)
)

$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$appVersion = (Get-Content (Join-Path $here 'VERSION') -ErrorAction SilentlyContinue | Select-Object -First 1)
if (-not $appVersion) { $appVersion = '0.0.0' }
$appVersion = $appVersion.Trim()
$folderName = "VehicleTracking-$appVersion"

function Test-Admin {
    $id = [Security.Principal.WindowsIdentity]::GetCurrent()
    (New-Object Security.Principal.WindowsPrincipal $id).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

try {
    if ($AllUsers -and -not (Test-Admin)) { throw "-AllUsers needs an elevated (Run as administrator) PowerShell." }

    $userRoot    = Join-Path $env:APPDATA      'Autodesk\Revit\Addins'
    $machineRoot = Join-Path $env:ProgramData  'Autodesk\Revit\Addins'
    $root = if ($AllUsers) { $machineRoot } else { $userRoot }

    if (-not $Versions) {
        # Revit versions installed on this PC, plus any add-in folders that already exist
        $found = @()
        foreach ($pf in @($env:ProgramFiles, ${env:ProgramFiles(x86)}) | Where-Object { $_ }) {
            $found += Get-ChildItem (Join-Path $pf 'Autodesk') -Directory -Filter 'Revit 20*' -ErrorAction SilentlyContinue |
                ForEach-Object { if ($_.Name -match '^Revit (20\d\d)$') { $Matches[1] } }
        }
        $found += Get-ChildItem $root -Directory -ErrorAction SilentlyContinue | Where-Object { $_.Name -match '^20\d\d$' } | ForEach-Object Name
        $Versions = $found | Where-Object { [int]$_ -ge 2021 -and [int]$_ -le 2027 } | Sort-Object -Unique
    }
    if (-not $Versions) { throw "No Revit 2021-2027 found. Pass the version(s), e.g. -Versions 2025" }

    foreach ($v in $Versions) {
        $target   = Join-Path $root $v
        $manifest = Join-Path $target 'VehicleTracking.addin'

        if ($Uninstall) {
            Remove-Item $manifest -ErrorAction SilentlyContinue
            Get-ChildItem $target -Directory -Filter 'VehicleTracking*' -ErrorAction SilentlyContinue |
                ForEach-Object { Remove-Item $_.FullName -Recurse -Force -ErrorAction SilentlyContinue }
            Write-Host "Removed Vehicle Tracking from Revit $v ($root)"
            continue
        }

        $tfm = if ([int]$v -ge 2025) { 'net8.0-windows' } else { 'net48' }
        $src = Join-Path $here "bin\$tfm"
        if (-not (Test-Path (Join-Path $src 'VehicleTracking.Revit.dll'))) { throw "Missing $src - is the package complete?" }

        # a machine-wide and a per-user copy together make Revit report a duplicate add-in
        $otherRoot = if ($AllUsers) { $userRoot } else { $machineRoot }
        $other = Join-Path $otherRoot "$v\VehicleTracking.addin"
        if (Test-Path $other) { Write-Warning "Revit $v also has Vehicle Tracking installed in $(Split-Path $other). Remove one copy (install.ps1 -Uninstall$(if (-not $AllUsers) {' -AllUsers'}))." }

        $dest = Join-Path $target $folderName
        New-Item -ItemType Directory -Force -Path $dest | Out-Null
        Copy-Item (Join-Path $src '*') $dest -Recurse -Force -Exclude 'VehicleTracking.addin', '*.pdb'
        # downloaded files carry a "blocked" mark that stops Revit loading them
        try { Get-ChildItem $dest -Recurse -File | Unblock-File -ErrorAction Stop } catch { Write-Verbose "Unblock-File: $_" }

        # settings (office library, update repository, ...) carry over from the previous version
        $settingsFile = Join-Path $dest 'VehicleTracking.settings.xml'
        $prev = Get-ChildItem $target -Directory -Filter 'VehicleTracking*' -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -ne $folderName -and (Test-Path (Join-Path $_.FullName 'VehicleTracking.settings.xml')) } |
            Sort-Object LastWriteTime -Descending | Select-Object -First 1
        if ($prev) { Copy-Item (Join-Path $prev.FullName 'VehicleTracking.settings.xml') $settingsFile -Force }
        if ($SharedLibrary -or $UpdateRepo -or $NoUpdateCheck) {
            [xml]$doc = if (Test-Path $settingsFile) { Get-Content $settingsFile -Raw } else { '<?xml version="1.0" encoding="utf-8"?><Settings />' }
            function Set-Setting([string]$name, [string]$value) {
                $node = $doc.DocumentElement.SelectSingleNode($name)
                if (-not $node) { $node = $doc.DocumentElement.AppendChild($doc.CreateElement($name)) }
                $node.InnerText = $value
            }
            if ($SharedLibrary) { Set-Setting 'SharedLibrary' $SharedLibrary }
            if ($UpdateRepo)    { Set-Setting 'UpdateRepo' $UpdateRepo }
            if ($NoUpdateCheck) { Set-Setting 'CheckForUpdates' 'false' }
            $doc.Save($settingsFile)
        }

        # manifest last, so Revit never sees it pointing at a half-copied folder
        $addin = Get-Content (Join-Path $src 'VehicleTracking.addin') -Raw
        $addin = $addin -replace '<Assembly>[^<]*</Assembly>', "<Assembly>$folderName\VehicleTracking.Revit.dll</Assembly>"
        Set-Content -Path $manifest -Value $addin -Encoding UTF8

        # tidy older versions (skipped silently if Revit still has them open)
        Get-ChildItem $target -Directory -Filter 'VehicleTracking*' -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -ne $folderName } |
            ForEach-Object { Remove-Item $_.FullName -Recurse -Force -ErrorAction SilentlyContinue }

        Write-Host "Installed Vehicle Tracking $appVersion for Revit $v ($tfm) -> $dest"
    }

    if (-not $Uninstall) { Write-Host "`nDone. Start (or restart) Revit and look for the 'Vehicle Tracking' tab. Choose 'Always Load' if Revit asks." }
    exit 0
}
catch {
    Write-Error $_
    exit 1
}
