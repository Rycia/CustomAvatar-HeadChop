param([Parameter(Mandatory)][string]$GamePath, [switch]$BeatMods, [switch]$Legacy)
$ErrorActionPreference = 'Stop'
$manifest = Get-Content "$PSScriptRoot/manifest.json" -Raw | ConvertFrom-Json
# BSIPA uses numeric components, so January 5 is 105, not 0105.
if ($manifest.version -notmatch '^([1-9][0-9]{3})\.([1-9][0-9]{2,3})\.([1-9][0-9]*)$') {
    throw 'Expected BSIPA version YYYY.MDD.build or YYYY.MMDD.build'
}
$date = [datetime]::ParseExact($Matches[1] + $Matches[2].PadLeft(4, '0'), 'yyyyMMdd', [cultureinfo]::InvariantCulture)
$releaseVersion = $date.ToString('yyyy.MM.dd', [cultureinfo]::InvariantCulture) + '.' + $Matches[3]
$id = $manifest.id
$managed = Join-Path $GamePath 'Beat Saber_Data/Managed'
$refs = 'mscorlib','System','System.Core','IPA.Loader','UnityEngine','UnityEngine.CoreModule','System.Runtime' |
    ForEach-Object { "/r:$managed/$_.dll" }
$refs += "/r:$managed/UnityEngine.AnimationModule.dll", "/r:$GamePath/Plugins/CustomAvatar.dll"
if ($Legacy) {
    $refs += "/r:$GamePath/Libs/netstandard.dll", '/define:LEGACY_129'
} else {
    $refs += "/r:$managed/netstandard.dll"
}
$sdk = dotnet --list-sdks | Select-Object -Last 1
if ($sdk -notmatch '^([^ ]+) \[(.+)\]') { throw 'Install the .NET SDK first.' }
$csc = Join-Path $Matches[2] "$($Matches[1])/Roslyn/bincore/csc.dll"
$dist = "$PSScriptRoot/dist"
if ($BeatMods) {
    $dist = "$dist/BeatMods"
    $releaseVersion = $manifest.version
}
$target = '1.37.1-1.43.0'
if ($Legacy) {
    $target = '1.29.1'
    $dist = "$dist/legacy"
    $manifest.gameVersion = $target
    $manifest.dependsOn.CustomAvatar = '=5.3.2'
    $manifest.dependsOn.BSIPA = '^4.2.1'
}
$gameVersion = (Get-Content "$GamePath/BeatSaberVersion.txt" -Raw).Trim().Split('_')[0]
if ($gameVersion -ne $manifest.gameVersion) { throw "Build against Beat Saber $($manifest.gameVersion) to preserve compatibility." }
New-Item -ItemType Directory "$dist/Plugins" -Force | Out-Null
$dll = "$dist/Plugins/$id.dll"
$manifestPath = "$PSScriptRoot/manifest.json"
if ($Legacy) {
    $manifestPath = "$dist/manifest.json"
    $manifest | ConvertTo-Json -Depth 8 | Set-Content $manifestPath -Encoding utf8NoBOM
}
$attributes = "$dist/AssemblyInfo.cs"
@"
using System.Reflection;
[assembly: AssemblyTitle("$($manifest.name)")]
[assembly: AssemblyProduct("$($manifest.name)")]
[assembly: AssemblyCompany("$($manifest.author)")]
[assembly: AssemblyVersion("$($manifest.version).0")]
[assembly: AssemblyFileVersion("$($manifest.version).0")]
[assembly: AssemblyInformationalVersion("$($manifest.version)")]
"@ | Set-Content -LiteralPath $attributes -Encoding utf8
& dotnet $csc /nologo /target:library /nostdlib /optimize /deterministic "/out:$dll" "/resource:$manifestPath,Rycia.HeadChop.manifest.json" @refs $attributes "$PSScriptRoot/src/HeadView.cs" "$PSScriptRoot/src/Plugin.cs"
if ($LASTEXITCODE) { throw 'Compilation failed' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = "$dist/$id-$releaseVersion-bs$target.zip"
$stream = [IO.File]::Create($zip)
try {
    $archive = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create)
    try {
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$dll,"Plugins/$id.dll") | Out-Null
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,"$PSScriptRoot/LICENSE","Docs/$id/LICENSE.txt") | Out-Null
    } finally { $archive.Dispose() }
} finally { $stream.Dispose() }
Get-FileHash $zip
