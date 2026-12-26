#requires -Version 7.2
[CmdletBinding()]
param([switch]$Sign)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$app=Get-Item -LiteralPath (Join-Path $root 'Windows/CodexMonitor.exe')
$release=Join-Path $root 'release'
[void][IO.Directory]::CreateDirectory($release)
$v=$app.VersionInfo
$version="$($v.FileMajorPart).$($v.FileMinorPart).$($v.FileBuildPart)"
$setup=Get-Item -LiteralPath (Join-Path $release "CodexMonitor-Setup-$version-win-x64.exe")
if($setup.VersionInfo.FileVersion.Trim() -ne $app.VersionInfo.FileVersion.Trim()){throw "Rebuild the installer for $version"}
$zipPath=Join-Path $release "CodexMonitor-$version-win-x64.zip"
$pending=$zipPath+".pending"
$stream=[IO.File]::Open($pending,[IO.FileMode]::Create)
try {
    $writer=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create)
    try {
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($writer,$app.FullName,"CodexMonitor.exe",[IO.Compression.CompressionLevel]::Optimal)
    } finally { $writer.Dispose() }
} finally { $stream.Dispose() }
$archive=[IO.Compression.ZipFile]::OpenRead($pending)
try {
    $exe=$archive.GetEntry("CodexMonitor.exe")
    if($archive.Entries.Count -ne 1 -or $exe.Length -ne $app.Length){throw 'ZIP content error'}
    $inputStream=$exe.Open()
    try {
        if([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($inputStream)) -ne (Get-FileHash -LiteralPath $app.FullName).Hash){throw "Corrupt Zip"}
    } finally { $inputStream.Dispose() }
} finally { $archive.Dispose() }
[IO.File]::Move($pending,$zipPath,$true)
$zip=Get-Item -LiteralPath $zipPath
$sums=Join-Path $release 'SHA256SUMS.txt'
@($zip,$setup,$app) | ForEach-Object {
    $digest=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    "$digest  $($_.Name)"
} | Set-Content -LiteralPath $sums -Encoding ascii
if($Sign){& (Join-Path $PSScriptRoot 'Sign-Release.ps1') -Checksums $sums}
Get-Content -LiteralPath $sums
