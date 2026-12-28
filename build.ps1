param([Parameter(Mandatory)][string]$GamePath)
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
$refs = 'mscorlib','System','System.Core','netstandard','IPA.Loader','UnityEngine','UnityEngine.CoreModule','System.Runtime' |
    ForEach-Object { "/r:$managed/$_.dll" }
$refs += "/r:$managed/UnityEngine.AnimationModule.dll", "/r:$GamePath/Plugins/CustomAvatar.dll"
$sdk = dotnet --list-sdks | Select-Object -Last 1
if ($sdk -notmatch '^([^ ]+) \[(.+)\]') { throw 'Install the .NET SDK first.' }
$csc = Join-Path $Matches[2] "$($Matches[1])/Roslyn/bincore/csc.dll"
$dist = "$PSScriptRoot/dist"
New-Item -ItemType Directory "$dist/Plugins" -Force | Out-Null
$dll = "$dist/Plugins/$id.dll"
& dotnet $csc /nologo /target:library /nostdlib /optimize /deterministic "/out:$dll" "/resource:$PSScriptRoot/manifest.json,Rycia.HeadChop.manifest.json" @refs "$PSScriptRoot/src/HeadView.cs" "$PSScriptRoot/src/Plugin.cs"
if ($LASTEXITCODE) { throw 'Compilation failed' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = "$dist/$id-$releaseVersion-bs$($manifest.gameVersion).zip"
$stream = [IO.File]::Create($zip)
try {
    $archive = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create)
    try {
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$dll,"Plugins/$id.dll") | Out-Null
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,"$PSScriptRoot/LICENSE","Docs/$id/LICENSE.txt") | Out-Null
    } finally { $archive.Dispose() }
} finally { $stream.Dispose() }
Get-FileHash $zip
