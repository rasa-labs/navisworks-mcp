<#
.SYNOPSIS
  Builds the Navisworks MCP bundle (plugin for Navisworks 2026 + 2027, MCP server) and optionally installs it.

.EXAMPLE
  .\build.ps1                 # build + test + assemble artifacts\NavisworksMcp.bundle and artifacts\release (installer)
  .\build.ps1 -Install        # ...and copy it to %APPDATA%\Autodesk\ApplicationPlugins
  .\build.ps1 -Versions 2027  # only one Navisworks version
#>
param(
    [string[]]$Versions = @('2026', '2027'),
    [string]$Configuration = 'Release',
    [switch]$Install,
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$bundle = Join-Path $root 'artifacts\NavisworksMcp.bundle'
$series = @{ '2026' = 'v23'; '2027' = 'v24' }

function Invoke-Step($title, [scriptblock]$block) {
    Write-Host "==> $title" -ForegroundColor Cyan
    & $block
    if ($LASTEXITCODE -ne 0) { throw "$title failed (exit $LASTEXITCODE)" }
}

if (Test-Path $bundle) { Remove-Item -Recurse -Force $bundle }
New-Item -ItemType Directory -Force $bundle | Out-Null
Copy-Item (Join-Path $root 'bundle\PackageContents.xml') $bundle
New-Item -ItemType Directory -Force (Join-Path $bundle 'Contents') | Out-Null
Copy-Item (Join-Path $root 'src\Setup\Manual.html') (Join-Path $bundle 'Contents')   # opened by AI / MCP > Help

# 1. Plugin, once per Navisworks version
$built = @()
foreach ($v in $Versions) {
    $api = "C:\Program Files\Autodesk\Navisworks Manage $v\Autodesk.Navisworks.Api.dll"
    if (-not (Test-Path $api)) { Write-Warning "Navisworks Manage $v not installed - skipping its plugin build."; continue }

    Invoke-Step "Plugin for Navisworks $v" {
        dotnet build (Join-Path $root 'src\Plugin\NavisworksMcp.Plugin.csproj') -c $Configuration -p:NwVersion=$v -nologo -v q
    }
    $out = Join-Path $bundle "Contents\$($series[$v])"
    New-Item -ItemType Directory -Force $out | Out-Null
    Copy-Item (Join-Path $root "src\Plugin\bin\$v\$Configuration\NavisworksMcp.Plugin.dll") $out
    Copy-Item (Join-Path $root "src\Plugin\bin\$v\$Configuration\NavisworksMcp.Plugin.pdb") $out -ErrorAction SilentlyContinue
    # Ribbon layout + icons: Navisworks looks in <plugin dir>\en-US
    Copy-Item -Recurse (Join-Path $root 'bundle\en-US') $out
    $built += $v
}
if ($built.Count -eq 0) { throw 'No Navisworks version available to build against.' }

# 2. MCP server: framework-dependent DLL, started as "dotnet NavisworksMcp.Server.dll".
#    (AppLocker on managed PCs often blocks unsigned .exe files under %APPDATA%; dotnet.exe in Program Files is allowed.)
#    Needs the ASP.NET Core Runtime 8 on the PC.
Invoke-Step 'MCP server' {
    dotnet publish (Join-Path $root 'src\Server\NavisworksMcp.Server.csproj') -c $Configuration --self-contained false `
        -p:UseAppHost=false -p:DebugType=none -o (Join-Path $bundle 'Contents\Server') -nologo -v q
}

# 3. Tests (server + protocol, using a fake plugin)
if (-not $SkipTests) {
    Invoke-Step 'Tests' { dotnet test (Join-Path $root 'tests\NavisworksMcp.Tests') -c $Configuration -nologo -v q }
}

Write-Host "Bundle: $bundle  (Navisworks $($built -join ', '))" -ForegroundColor Green

# 4. Release for other users: Install.cmd + setup (run with dotnet.exe, no .exe: Defender ASR rules can block new
#    unsigned .exe files) + the bundle zip + Manual.html, and all of it zipped into one file to share.
$release = Join-Path $root 'artifacts\release'
if (Test-Path $release) { Remove-Item -Recurse -Force $release }
New-Item -ItemType Directory -Force $release | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($bundle, (Join-Path $release 'NavisworksMcp.bundle.zip'))
Invoke-Step 'Setup' {
    dotnet publish (Join-Path $root 'src\Setup\NavisworksMcp.Setup.csproj') -c $Configuration -o (Join-Path $release 'setup') -nologo -v q
}
foreach ($f in 'Install.cmd', 'Uninstall.cmd', 'Manual.html') { Copy-Item (Join-Path $root "src\Setup\$f") $release }
$version = ([xml](Get-Content (Join-Path $root 'src\Setup\NavisworksMcp.Setup.csproj'))).Project.PropertyGroup.Version | Select-Object -First 1
$shareZip = Join-Path $root "artifacts\NavisworksMcp-$version.zip"
if (Test-Path $shareZip) { Remove-Item -Force $shareZip }
[IO.Compression.ZipFile]::CreateFromDirectory($release, $shareZip)
Write-Host "Release: $release  (to share: $shareZip)" -ForegroundColor Green

# 5. Install
if ($Install) {
    $running = Get-Process Roamer -ErrorAction SilentlyContinue
    if ($running) { throw 'Close Navisworks first (the plugin DLL is locked while Navisworks runs).' }
    $target = Join-Path $env:APPDATA 'Autodesk\ApplicationPlugins\NavisworksMcp.bundle'
    if (Test-Path $target) { Remove-Item -Recurse -Force $target }
    Copy-Item -Recurse $bundle $target
    Write-Host "Installed to $target" -ForegroundColor Green
    Write-Host "Claude Code:  claude mcp add navisworks -- dotnet `"$target\Contents\Server\NavisworksMcp.Server.dll`" --stdio"
}
