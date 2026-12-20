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

    A second publish with PublishSingleFile=true goes to
    <Output>\single-file\ and is zipped to
    <Output>\melatonin-v<version>-singlefile.zip. Each app is one exe
    there (still framework-dependent: .NET 8 runtime required); the two
    .ico files stay loose next to the exe because the tray loads them
    from disk. The archive contains a single top-level folder,
    melatonin-v<version>-singlefile\.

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

function Write-StageZip {
    param(
        [Parameter(Mandatory)] [string]$SourceDir,
        [Parameter(Mandatory)] [string]$ZipPath,
        [Parameter(Mandatory)] [string]$TopFolder,
        [switch]$ExcludePdb
    )

    # Stage the archive in a temp folder with a single top-level directory so
    # extracting does not scatter files into the current directory.
    $stageRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("melatonin-zip-" + [guid]::NewGuid().ToString('N'))
    $stageDir = Join-Path $stageRoot $TopFolder
    New-Item -ItemType Directory -Path $stageDir -Force | Out-Null

    try {
        Get-ChildItem -Path $SourceDir -File |
            Where-Object { $_.Extension -ne '.zip' -and -not ($ExcludePdb -and $_.Extension -eq '.pdb') } |
            Copy-Item -Destination $stageDir -Force

        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [System.IO.Compression.ZipFile]::CreateFromDirectory($stageRoot, $ZipPath)
    }
    finally {
        Remove-Item -Path $stageRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}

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
Write-StageZip -SourceDir $Output -ZipPath $zipPath -TopFolder $zipName

# --- single-file publish (one exe per app; easier to sign) -------------

$singleDir = Join-Path $Output 'single-file'
foreach ($proj in $projects) {
    $path = Join-Path $root $proj
    Write-Host "==> publishing $proj (single-file)"
    dotnet publish $path -c $Configuration -o $singleDir --nologo `
        -r win-x64 --self-contained false -p:PublishSingleFile=true
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish (single-file) failed for $proj (exit code $LASTEXITCODE)"
    }
}

$singleZipName = "melatonin-v$version-singlefile"
$singleZipPath = Join-Path $Output "$singleZipName.zip"
Write-StageZip -SourceDir $singleDir -ZipPath $singleZipPath -TopFolder $singleZipName -ExcludePdb

Write-Host ''
Write-Host "Published to $Output :"
Get-ChildItem $Output -File | Sort-Object Name | Format-Table Name, Length -AutoSize
Write-Host "Folder archive:      $zipPath"
Write-Host "Single-file archive: $singleZipPath"
