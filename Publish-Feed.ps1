#requires -Version 5.1
[CmdletBinding()]
param(
    [string] $BaseUrl = 'https://eukrasia.top/main/',
    [string] $PackagePath,
    [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
$pluginName = 'RankSHelper'
if (!$PackagePath) { $PackagePath = Join-Path $PSScriptRoot "bin/Release/$pluginName/latest.zip" }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $PSScriptRoot 'publish' }
if ([string]::IsNullOrWhiteSpace($BaseUrl)) {
    $BaseUrl = Read-Host '请输入自己的 HTTPS 发布目录地址'
}
$site = $null
if (![Uri]::TryCreate($BaseUrl.Trim(), [UriKind]::Absolute, [ref]$site) -or
    $site.Scheme -ne 'https' -or $site.UserInfo -or $site.Query -or $site.Fragment) {
    throw '请输入 HTTPS 目录或 pluginmaster.json 的完整地址，不包含查询参数。'
}
$base = $site.AbsoluteUri.TrimEnd('/')
if ($base.EndsWith('/pluginmaster.json', [StringComparison]::OrdinalIgnoreCase)) {
    $base = $base.Substring(0, $base.Length - '/pluginmaster.json'.Length)
}
if (!(Test-Path -LiteralPath $PackagePath -PathType Leaf)) {
    throw "找不到已编译的安装包 $PackagePath"
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$package = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $PackagePath).Path)
try {
    $entry = $package.GetEntry("$pluginName.json")
    if (!$entry -or !$package.GetEntry("$pluginName.dll") -or !$package.GetEntry('LICENSE.txt')) {
        throw '安装包缺少插件 DLL、清单或许可证。'
    }
    $reader = [IO.StreamReader]::new($entry.Open())
    try { $manifest = $reader.ReadToEnd() | ConvertFrom-Json }
    finally { $reader.Dispose() }
    if ($manifest.InternalName -cne $pluginName -or !$manifest.DalamudApiLevel) {
        throw '安装包内的插件标识或卫月 API 版本无效。'
    }
    $version = [Version]::Parse($manifest.AssemblyVersion)
    $directory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
    $null = [IO.Directory]::CreateDirectory($directory)
    $iconEntry = $package.GetEntry('icon.png')
    if ($iconEntry) {
        [IO.Compression.ZipFileExtensions]::ExtractToFile($iconEntry, (Join-Path $directory 'icon.png'), $true)
    }
} finally { $package.Dispose() }
$fileName = "$pluginName-$version.zip"
$download = "$base/$fileName"
$repoEntry = [ordered]@{
    Author = $manifest.Author
    Name = $manifest.Name
    Punchline = $manifest.Punchline
    Description = $manifest.Description
    InternalName = $manifest.InternalName
    AssemblyVersion = $version.ToString()
    ApplicableVersion = $manifest.ApplicableVersion
    DalamudApiLevel = $manifest.DalamudApiLevel
    Tags = @($manifest.Tags)
    IsHide = $false
    IsTestingExclusive = $false
    DownloadLinkInstall = $download
    DownloadLinkUpdate = $download
    LastUpdate = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
}
$assets = @($fileName)
if ($iconEntry) {
    $repoEntry['IconUrl'] = "$base/icon.png"
    $assets += 'icon.png'
} elseif ($manifest.IconUrl) {
    $repoEntry['IconUrl'] = $manifest.IconUrl
}
Copy-Item -LiteralPath $PackagePath -Destination (Join-Path $directory $fileName) -Force
$json = ConvertTo-Json -InputObject @($repoEntry) -Depth 5
$feed = Join-Path $directory 'pluginmaster.json'
$tempFeed = Join-Path $directory ([Guid]::NewGuid().ToString('N') + '.tmp')
try {
    [IO.File]::WriteAllText($tempFeed, $json, [Text.UTF8Encoding]::new($false))
    Move-Item -LiteralPath $tempFeed -Destination $feed -Force
} finally {
    if (Test-Path -LiteralPath $tempFeed) { Remove-Item -LiteralPath $tempFeed -Force }
}
Write-Output ("先上传 {0}，再上传 pluginmaster.json。文件目录为 {1}" -f ($assets -join ' 和 '), $directory)
Write-Output "卫月自定义插件仓库地址为 $base/pluginmaster.json"
