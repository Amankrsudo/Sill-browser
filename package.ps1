param([switch]$NoBuild)   # used by the GitHub build, which has already built app\
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
if (-not $NoBuild) { & .\build.ps1 -NoShortcuts }
if (-not (Test-Path app\Sill.exe)) { throw "app\Sill.exe is missing. Run build.bat first." }
# one place to change the version: Sill.cs
$version = [regex]::Match((Get-Content Sill.cs -Raw), 'const string Version = "([\d.]+)"').Groups[1].Value
if (-not $version) { throw "No version found in Sill.cs" }
$found = Get-Command makensis -ErrorAction SilentlyContinue
$makensis = if ($found) { $found.Source } else { "${env:ProgramFiles(x86)}\NSIS\makensis.exe" }
if (-not (Test-Path $makensis)) { throw "The installer tool (NSIS) is missing. Install it with: winget install NSIS.NSIS" }
# the setup file's own details need four numbers: 1 becomes 1.0.0.0
$full = (@($version.Split('.')) + 0, 0, 0)[0..3] -join '.'
New-Item -ItemType Directory -Force dist | Out-Null
# the list of files to remove on uninstall, so nothing else in the folder is touched
$root = (Resolve-Path app).Path
$lines = @(Get-ChildItem app -Recurse -File | ForEach-Object { 'Delete "$INSTDIR' + $_.FullName.Substring($root.Length) + '"' })
$lines += @(Get-ChildItem app -Recurse -Directory | Sort-Object { $_.FullName.Length } -Descending | ForEach-Object { 'RMDir "$INSTDIR' + $_.FullName.Substring($root.Length) + '"' })
Set-Content dist\uninstall-files.nsh $lines -Encoding ASCII
& $makensis /V2 "/DVERSION=$version" "/DFULLVERSION=$full" installer.nsi
if ($LASTEXITCODE -ne 0) { throw "The installer did not build" }
Write-Host "Done. The installer is dist\Sill-Setup.exe"
