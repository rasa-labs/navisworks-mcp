<#
.SYNOPSIS
  Builds Navisworks MCP from src\ into release\ (plugin for Navisworks 2026 + 2027, MCP server, installer).

.DESCRIPTION
  Output, all in release\ (not in git):
    installer\                    What end users get: NavisworksMcp-Setup.exe, Install.cmd, Uninstall.cmd, Manual.html, setup\
    server\                       The MCP server only (NavisworksMcp.Server.dll, run with dotnet.exe)
    NavisworksMcp-<version>.zip   installer\ zipped, to share

.EXAMPLE
  .\build.ps1                 # build release\
  .\build.ps1 -Install        # ...and install the plugin to %APPDATA%\Autodesk\ApplicationPlugins
  .\build.ps1 -Versions 2027  # only one Navisworks version
#>
param(
    [string[]]$Versions = @('2026', '2027'),
    [string]$Configuration = 'Release',
    [switch]$Install
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$src = Join-Path $root 'src'
$release = Join-Path $root 'release'
$staging = Join-Path ([IO.Path]::GetTempPath()) 'NavisworksMcp-build'   # temporary, deleted at the end
$bundle = Join-Path $staging 'NavisworksMcp.bundle'
$series = @{ '2026' = 'v23'; '2027' = 'v24' }

function Invoke-Step($title, [scriptblock]$block) {
    Write-Host "==> $title" -ForegroundColor Cyan
    & $block
    if ($LASTEXITCODE -ne 0) { throw "$title failed (exit $LASTEXITCODE)" }
}

if ($Install -and (Get-Process Roamer -ErrorAction SilentlyContinue)) {
    throw 'Close Navisworks first (the plugin DLL is locked while Navisworks runs).'
}

foreach ($dir in $staging, $release) { if (Test-Path $dir) { Remove-Item -Recurse -Force $dir } }
New-Item -ItemType Directory -Force (Join-Path $bundle 'Contents'), $release | Out-Null
Copy-Item (Join-Path $src 'Bundle\PackageContents.xml') $bundle
Copy-Item (Join-Path $src 'Setup\Manual.html') (Join-Path $bundle 'Contents')   # opened by AI / MCP > Help

# 1. Plugin, once per Navisworks version
$built = @()
foreach ($v in $Versions) {
    $api = "C:\Program Files\Autodesk\Navisworks Manage $v\Autodesk.Navisworks.Api.dll"
    if (-not (Test-Path $api)) { Write-Warning "Navisworks Manage $v not installed - skipping its plugin build."; continue }

    Invoke-Step "Plugin for Navisworks $v" {
        dotnet build (Join-Path $src 'Plugin\NavisworksMcp.Plugin.csproj') -c $Configuration -p:NwVersion=$v -nologo -v q
    }
    $out = Join-Path $bundle "Contents\$($series[$v])"
    New-Item -ItemType Directory -Force $out | Out-Null
    Copy-Item (Join-Path $src "Plugin\bin\$v\$Configuration\NavisworksMcp.Plugin.dll") $out
    Copy-Item (Join-Path $src "Plugin\bin\$v\$Configuration\NavisworksMcp.Plugin.pdb") $out -ErrorAction SilentlyContinue
    # Ribbon layout + icons: Navisworks looks in <plugin dir>\en-US
    Copy-Item -Recurse (Join-Path $src 'Bundle\en-US') $out
    $built += $v
}
if ($built.Count -eq 0) { throw 'No Navisworks version available to build against.' }

# 2. MCP server: framework-dependent DLL, started as "dotnet NavisworksMcp.Server.dll".
#    (Managed PCs often block new unsigned .exe files; dotnet.exe in Program Files is allowed.)
#    Needs the ASP.NET Core Runtime 8 on the PC.
$serverOut = Join-Path $bundle 'Contents\Server'
Invoke-Step 'MCP server' {
    dotnet publish (Join-Path $src 'Server\NavisworksMcp.Server.csproj') -c $Configuration --self-contained false `
        -p:UseAppHost=false -p:DebugType=none -o $serverOut -nologo -v q
}
Copy-Item -Recurse $serverOut (Join-Path $release 'server')

# 3. Installer, both variants with the plugin bundle embedded:
#    - NavisworksMcp-Setup.exe: self-contained, double-click to install.
#    - Install.cmd + setup\NavisworksMcp.Setup.dll run by dotnet.exe: for managed PCs where Defender ASR blocks new
#      unsigned .exe files.
$installer = Join-Path $release 'installer'
New-Item -ItemType Directory -Force $installer | Out-Null
$bundleZip = Join-Path $staging 'NavisworksMcp.bundle.zip'
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($bundle, $bundleZip)
$setupProj = Join-Path $src 'Setup\NavisworksMcp.Setup.csproj'
Invoke-Step 'Setup (dotnet)' {
    dotnet publish $setupProj -c $Configuration "-p:BundleZip=$bundleZip" -o (Join-Path $installer 'setup') -nologo -v q
}
$exeOut = Join-Path $staging 'setup-exe'
Invoke-Step 'Setup (exe)' {
    dotnet publish $setupProj -c $Configuration -p:SetupExe=true "-p:BundleZip=$bundleZip" -o $exeOut -nologo -v q
}
Copy-Item (Join-Path $exeOut 'NavisworksMcp.Setup.exe') (Join-Path $installer 'NavisworksMcp-Setup.exe')
foreach ($f in 'Install.cmd', 'Uninstall.cmd', 'Manual.html') { Copy-Item (Join-Path $src "Setup\$f") $installer }
$version = ([xml](Get-Content $setupProj)).Project.PropertyGroup.Version | Select-Object -First 1
$shareZip = Join-Path $release "NavisworksMcp-$version.zip"
[IO.Compression.ZipFile]::CreateFromDirectory($installer, $shareZip)

# 4. Install (development: copies the plugin directly, without the setup)
if ($Install) {
    $target = Join-Path $env:APPDATA 'Autodesk\ApplicationPlugins\NavisworksMcp.bundle'
    if (Test-Path $target) { Remove-Item -Recurse -Force $target }
    Copy-Item -Recurse $bundle $target
    Write-Host "Installed to $target" -ForegroundColor Green
    Write-Host "Claude Code:  claude mcp add navisworks -- dotnet `"$target\Contents\Server\NavisworksMcp.Server.dll`" --stdio"
}

Remove-Item -Recurse -Force $staging
Write-Host "Release: $release  (Navisworks $($built -join ', '); to share: $shareZip)" -ForegroundColor Green
