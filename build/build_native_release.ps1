$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$version = "2.0.0"
$privateDotnet = Join-Path $root "build\dotnet10\dotnet.exe"
if (Test-Path -LiteralPath $privateDotnet -PathType Leaf) {
    $dotnet = $privateDotnet
    $env:DOTNET_ROOT = Split-Path -Parent $privateDotnet
} else {
    $dotnetCommand = Get-Command dotnet.exe -ErrorAction SilentlyContinue
    if (-not $dotnetCommand) { throw "dotnet SDK 10 not found. Install .NET SDK or place a private SDK in build\dotnet10." }
    $dotnet = $dotnetCommand.Source
}
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
$stage = Join-Path $root "build\work\single-release\$version"
$cliDir = Join-Path $stage "cli"
$guiDir = Join-Path $stage "gui"
$outExe = Join-Path $root "dist\MusicUnlock-$version.exe"
if (-not (Test-Path -LiteralPath $dotnet -PathType Leaf)) { throw "dotnet SDK not found: $dotnet" }
if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
New-Item -ItemType Directory -Force -Path $cliDir, $guiDir | Out-Null
Write-Output "Publishing embedded Agent CLI as compressed single file..."
& $dotnet publish (Join-Path $root "native\MusicUnlock.Cli\MusicUnlock.Cli.csproj") -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -p:PublishReadyToRun=false -o $cliDir --nologo -v:minimal
if ($LASTEXITCODE -ne 0) { throw "CLI publish failed with exit $LASTEXITCODE" }
$agentCli = Join-Path $cliDir "MusicUnlock.Cli.exe"
if (-not (Test-Path -LiteralPath $agentCli -PathType Leaf)) { throw "Embedded Agent CLI was not produced" }
Write-Output "Publishing one-file GUI with embedded Agent companion..."
& $dotnet publish (Join-Path $root "native\MusicUnlock.App\MusicUnlock.App.csproj") -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true "-p:AgentCliPath=$agentCli" -p:DebugType=None -p:DebugSymbols=false -p:PublishReadyToRun=false -o $guiDir --nologo -v:minimal
if ($LASTEXITCODE -ne 0) { throw "GUI publish failed with exit $LASTEXITCODE" }
$guiFiles = @(Get-ChildItem -LiteralPath $guiDir -File)
if ($guiFiles.Count -ne 1 -or $guiFiles[0].Name -ne "MusicUnlock.exe" -or $guiFiles[0].Extension -ne ".exe") { throw "Final publish must be exactly one MusicUnlock.exe" }
New-Item -ItemType Directory -Force -Path (Join-Path $root "dist") | Out-Null
Copy-Item -LiteralPath $guiFiles[0].FullName -Destination $outExe -Force
$file = Get-Item -LiteralPath $outExe
$hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $outExe).Hash.ToLowerInvariant()
Write-Output ("SINGLE_EXE=" + $file.FullName)
Write-Output ("PRODUCT=" + $file.VersionInfo.ProductVersion + " FILE_VERSION=" + $file.VersionInfo.FileVersion + " COMPANY=" + $file.VersionInfo.CompanyName)
Write-Output ("BYTES=" + $file.Length + " MB=" + [math]::Round($file.Length / 1MB, 2))
Write-Output ("SHA256=" + $hash)
Set-Content -LiteralPath ($outExe + ".sha256") -Value ($hash + "  " + $file.Name) -Encoding ASCII
$desktop = [Environment]::GetFolderPath("Desktop")
$desktopExe = Join-Path $desktop $file.Name
Copy-Item -LiteralPath $outExe -Destination $desktopExe -Force
Write-Output ("DESKTOP_EXE=" + $desktopExe)