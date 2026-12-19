<#
.SYNOPSIS
    Publishes Melatonin++ (CLI + Tray) into one shared output folder and
    packages it as a versioned zip.

.DESCRIPTION
    Runs `dotnet publish` for the CLI and the tray app into the same
    folder (default: out\ next to this script) so both executables and
    their shared MelatoninPP.Core.dll end up side by side. The tray's
    content files (app.ico, paused.ico) are copied by the publish too.

    After publishing, the folder is zipped to
    <Output>\melatonin-v<version>.zip, where <version> is read from the
    published executable (from <Version> in Directory.Build.props).
    The archive contains a single top-level folder, melatonin-v<version>\.

.PARAMETER Configuration
    Build configuration. Default: Release.

.PARAMETER Output
    Destination folder. Default: <repo>\out.
#>
param(
    [string]$Configuration = 'Release',
    [string]$Output = (Join-Path $PSScriptRoot 'out')
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

$projects = @(
    'src\MelatoninPP.Cli\MelatoninPP.Cli.csproj',
    'src\MelatoninPP.Tray\MelatoninPP.Tray.csproj'
)

if (Test-Path $Output) {
    Remove-Item -Path $Output -Recurse -Force
}

foreach ($proj in $projects) {
    $path = Join-Path $root $proj
    Write-Host "==> publishing $proj"
    dotnet publish $path -c $Configuration -o $Output --nologo
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed for $proj (exit code $LASTEXITCODE)"
    }
}

# Version comes from the published executable (Directory.Build.props -> <Version>).
$cliExe = Join-Path $Output 'MelatoninPP.Cli.exe'
if (-not (Test-Path $cliExe)) {
    throw "publish output missing $cliExe"
}

$version = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($cliExe).ProductVersion
if ($version) { $version = $version.Split('+')[0] }   # strip any +metadata suffix

$zipName = "melatonin-v$version"
$zipPath = Join-Path $Output "$zipName.zip"

# Stage the archive in a temp folder with a single top-level directory so
# extracting does not scatter files into the current directory.
$stageRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("melatonin-zip-" + [guid]::NewGuid().ToString('N'))
$stageDir = Join-Path $stageRoot $zipName
New-Item -ItemType Directory -Path $stageDir -Force | Out-Null

try {
    Get-ChildItem -Path $Output -File | Where-Object { $_.Extension -ne '.zip' } |
        Copy-Item -Destination $stageDir -Force

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::CreateFromDirectory($stageRoot, $zipPath)

    Write-Host ''
    Write-Host "Published to $Output :"
    Get-ChildItem $Output -File | Sort-Object Name | Format-Table Name, Length -AutoSize
    Write-Host "Archive: $zipPath"
}
finally {
    Remove-Item -Path $stageRoot -Recurse -Force -ErrorAction SilentlyContinue
}
