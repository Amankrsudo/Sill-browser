param([switch]$NoShortcuts)   # used by the GitHub build
$ErrorActionPreference = "Stop"
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue) -or -not (dotnet --list-sdks)) {
  throw "The .NET SDK is missing. Install it with: winget install Microsoft.DotNet.SDK.10"
}
# A running Sill locks its own files, so close it first.
Get-Process Sill -ErrorAction SilentlyContinue | ForEach-Object { $_.CloseMainWindow() | Out-Null; if (-not $_.WaitForExit(5000)) { $_.Kill() } }
# Sill.csproj says what is built and how. NuGet brings the WebView2 library and .NET itself.
Remove-Item app -Recurse -Force -ErrorAction SilentlyContinue   # no files left from an older build
dotnet publish Sill.csproj -c Release -o app --nologo
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
$libs = "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.WinForms.dll", "WebView2Loader.dll"
# Stop if a WebView2 library is not the one Microsoft signed.
foreach ($dll in $libs) {
  $sign = Get-AuthenticodeSignature "app\$dll"
  if ($sign.Status -ne "Valid" -or $sign.SignerCertificate.Subject -notmatch "O=Microsoft Corporation") { throw "$dll is not signed by Microsoft. Delete it from your NuGet cache and build again." }
}
if ($NoShortcuts) { Write-Host "Built app\Sill.exe"; return }
$shell = New-Object -ComObject WScript.Shell
foreach ($where in "Desktop", "Programs") {
  $link = $shell.CreateShortcut((Join-Path ([Environment]::GetFolderPath($where)) "Sill.lnk"))
  $link.TargetPath = "$PSScriptRoot\app\Sill.exe"
  $link.WorkingDirectory = "$PSScriptRoot\app"
  $link.Save()
}
Write-Host "Done. Open Sill from the Desktop or Start menu."
