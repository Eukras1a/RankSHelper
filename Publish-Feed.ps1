#requires -Version 5.1
[CmdletBinding()]
param(
    [string] $BaseUrl = 'https://eukrasia.top/main/',
    [string] $PackagePath,
    [string] $OutputDirectory,
    [string] $ExtraPackagePath,
    [string] $ExtraProjectDirectory,
    [switch] $Build
)

$ErrorActionPreference = 'Stop'
if (!$ExtraProjectDirectory) { $ExtraProjectDirectory = Join-Path (Split-Path -Parent $PSScriptRoot) 'RankSHelperExtra' }
if ([string]::IsNullOrWhiteSpace($BaseUrl)) { $BaseUrl = Read-Host '请输入自己的 HTTPS 发布目录地址' }
$site = $null
if (![Uri]::TryCreate($BaseUrl.Trim(), [UriKind]::Absolute, [ref]$site) -or
    $site.Scheme -ne 'https' -or $site.UserInfo -or $site.Query -or $site.Fragment) {
    throw '请输入 HTTPS 目录或 pluginmaster.json 的完整地址，不包含查询参数。'
}
$base = $site.AbsoluteUri.TrimEnd('/') -replace '(?i)/pluginmaster\.json$', ''
if (!$OutputDirectory) { $OutputDirectory = Join-Path (Split-Path -Parent $PSScriptRoot) 'Publish' }
$directory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$feed = Join-Path $directory 'pluginmaster.json'
if ($Build -and !$env:DALAMUD_HOME) { $env:DALAMUD_HOME = Join-Path $env:APPDATA 'XIVLauncherCN/addon/Hooks/dev' }

function Get-PackagePath($name, $projectDirectory, $archive) {
    if ($archive) { return (Resolve-Path -LiteralPath $archive -ErrorAction Stop).Path }

    $project = Join-Path $projectDirectory "$name.csproj"
    $release = Join-Path $projectDirectory 'bin/Release'
    $latest = Join-Path $release "$name/latest.zip"
    if ($Build -and (Test-Path -LiteralPath $project -PathType Leaf)) {
        $started = [DateTime]::UtcNow
        Push-Location -LiteralPath $projectDirectory
        try {
            foreach ($platform in 'AnyCPU', 'x64') {
                $makeZip = $platform -eq 'AnyCPU'
                dotnet build "$name.csproj" -c Release --no-incremental --nologo "-p:Platform=$platform" "-p:MakePluginZip=$makeZip" | Out-Host
                if ($LASTEXITCODE -ne 0) { throw "$name Release ($platform) 构建失败。" }
            }
        } finally { Pop-Location }
        if ([IO.File]::GetLastWriteTimeUtc($latest) -lt $started) { throw "$name 本次构建未生成新的安装包 $latest。" }
        return $latest
    }

    # A maintainer can republish using the version already in the shared feed.
    if (Test-Path -LiteralPath $feed -PathType Leaf) {
        $published = [IO.File]::ReadAllText($feed) | ConvertFrom-Json
        $previous = $published | Where-Object { $_.InternalName -ceq $name } | Select-Object -First 1
        if ($previous) {
            $version = [Version]::Parse($previous.AssemblyVersion)
            $cached = Join-Path $directory "$name/$name-$version.zip"
            if (Test-Path -LiteralPath $cached -PathType Leaf) { return $cached }
        }
    }
    $option = if ($name -ceq 'RankSHelper') { '-PackagePath' } else { '-ExtraPackagePath' }
    throw "找不到 $name 安装包。可用 $option 指定版本 ZIP，或在同级目录准备项目后使用 -Build。"
}

function New-FeedEntry($name, $archive, $license) {
    $assetDir = Join-Path $directory $name
    $null = [IO.Directory]::CreateDirectory($assetDir)
    $tempZip = Join-Path $assetDir "$runId.zip.tmp"
    $files[$tempZip] = $null
    Copy-Item -LiteralPath $archive -Destination $tempZip
    $zip = [IO.Compression.ZipFile]::OpenRead($tempZip)
    try {
        $entry = $zip.GetEntry("$name.json")
        if (!$entry -or !$zip.GetEntry("$name.dll") -or !$zip.GetEntry($license)) {
            throw "$name 安装包缺少插件 DLL、清单或许可证。"
        }
        $reader = [IO.StreamReader]::new($entry.Open())
        try { $manifest = $reader.ReadToEnd() | ConvertFrom-Json }
        finally { $reader.Dispose() }
        if ($manifest.InternalName -cne $name -or !$manifest.DalamudApiLevel) { throw "$name 包内的插件标识或 API 版本无效。" }
        $version = [Version]::Parse($manifest.AssemblyVersion)
        $fileName = "$name-$version.zip"
        $files[$tempZip] = Join-Path $assetDir $fileName
        $icon = $zip.GetEntry('icon.png')
        if (!$icon) { throw "$name 安装包缺少 icon.png。" }
        $tempIcon = Join-Path $assetDir "$runId.png.tmp"
        $files[$tempIcon] = Join-Path $assetDir 'icon.png'
        [IO.Compression.ZipFileExtensions]::ExtractToFile($icon, $tempIcon)
        $manifest | Add-Member -Force -NotePropertyName IconUrl -NotePropertyValue "$base/$name/icon.png"
    } finally { $zip.Dispose() }

    $download = "$base/$name/$fileName"
    $manifest | Add-Member -Force -NotePropertyMembers @{
        IsHide              = $false
        IsTestingExclusive  = $false
        DownloadLinkInstall = $download
        DownloadLinkUpdate  = $download
        LastUpdate          = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    }
    return $manifest
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
$extraDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ExtraProjectDirectory)
$null = [IO.Directory]::CreateDirectory($directory)
$runId = [Guid]::NewGuid().ToString('N')
$files = [ordered]@{}
$lock = [IO.FileStream]::new((Join-Path $directory '.publish.lock'), [IO.FileMode]::OpenOrCreate,
    [IO.FileAccess]::ReadWrite, [IO.FileShare]::None, 4096, [IO.FileOptions]::DeleteOnClose)
try {
    $mainZip = Get-PackagePath 'RankSHelper' $PSScriptRoot $PackagePath
    $extraZip = Get-PackagePath 'RankSHelperExtra' $extraDir $ExtraPackagePath
    $entries = @(
        New-FeedEntry 'RankSHelper' $mainZip 'LICENSE.txt'
        New-FeedEntry 'RankSHelperExtra' $extraZip 'LICENSE'
    )
    $tempFeed = Join-Path $directory "$runId.json.tmp"
    $files[$tempFeed] = $feed
    $json = ConvertTo-Json -InputObject $entries -Depth 8
    [IO.File]::WriteAllText($tempFeed, $json, [Text.UTF8Encoding]::new($false))

    # Both archives and their assets are ready before the feed changes.
    foreach ($file in $files.GetEnumerator()) { Move-Item -LiteralPath $file.Key -Destination $file.Value -Force }
} finally {
    try {
        foreach ($temp in $files.Keys) { [IO.File]::Delete($temp) }
    } finally { $lock.Dispose() }
}
Write-Output "请先上传 $directory 下的 RankSHelper 和 RankSHelperExtra 两个目录，再上传 pluginmaster.json。"
Write-Output "卫月共用仓库地址为 $base/pluginmaster.json"
