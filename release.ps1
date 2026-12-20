# Makes the download of a release and writes repo.json, the file that the plugin installer reads.
# First change Version (and Changelog) in NYarPit\NYarPit.csproj. Then see notes\release.md.
# -Testing: only offered to who asked for testing versions of this plugin. Everybody else keeps the version that is in repo.json now.
# -Tested: the testing version in repo.json becomes the one for everybody. The same download, nothing is built or uploaded.
param([switch]$Testing, [switch]$Tested)
$ErrorActionPreference = 'Stop'
if ($Tested) {
    Add-Type -AssemblyName System.Net.Http
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $list = [IO.File]::ReadAllText("$PSScriptRoot\repo.json") | ConvertFrom-Json
    $entry = @($list)[0]
    if (-not $entry.TestingAssemblyVersion) { throw 'There is no testing version in repo.json.' }
    $link = $entry.DownloadLinkTesting
    # It must be there, and be the version that repo.json says.
    $bytes = (New-Object Net.Http.HttpClient).GetByteArrayAsync($link).Result
    Add-Type -AssemblyName System.IO.Compression
    $zip = New-Object IO.Compression.ZipArchive((New-Object IO.MemoryStream(,$bytes)))
    $inside = (New-Object IO.StreamReader($zip.GetEntry('NYarPit.json').Open())).ReadToEnd() | ConvertFrom-Json
    if ($inside.AssemblyVersion -ne $entry.TestingAssemblyVersion) { throw "The download is $($inside.AssemblyVersion), not $($entry.TestingAssemblyVersion)." }
    $new = $inside
    foreach ($name in 'DownloadLinkInstall', 'DownloadLinkUpdate', 'DownloadLinkTesting') { $new | Add-Member $name $link -Force }
    $new | Add-Member LastUpdate ([string][DateTimeOffset]::UtcNow.ToUnixTimeSeconds()) -Force
    [IO.File]::WriteAllText("$PSScriptRoot\repo.json", (ConvertTo-Json @($new) -Depth 5) + "`n")
    "Version $($new.AssemblyVersion) is now the one for everybody: $link"
    return
}
dotnet build "$PSScriptRoot\NYarPit\NYarPit.csproj" -c Release -p:Platform=x64 --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }

$out = "$PSScriptRoot\NYarPit\bin\x64\Release\NYarPit"
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead("$out\latest.zip")
$names = $zip.Entries | ForEach-Object { $_.FullName }
$zip.Dispose()
if ($names -match 'Expressway') { throw 'Expressway is in the download. It may not be distributed.' }

$entry = [IO.File]::ReadAllText("$out\NYarPit.json") | ConvertFrom-Json
$link = "https://github.com/Nyarshog/NYarPit/releases/download/v$($entry.AssemblyVersion)/latest.zip"
if ($Testing) {
    $new = $entry
    # First into a variable: Windows PowerShell gives the whole list as one thing.
    $list = [IO.File]::ReadAllText("$PSScriptRoot\repo.json") | ConvertFrom-Json
    $entry = @($list)[0]
    if ([version]$new.AssemblyVersion -le [version]$entry.AssemblyVersion) { throw "$($new.AssemblyVersion) is not newer than $($entry.AssemblyVersion), the version for everybody." }
    $entry | Add-Member TestingAssemblyVersion $new.AssemblyVersion -Force
    $entry | Add-Member TestingDalamudApiLevel $new.DalamudApiLevel -Force
    $entry | Add-Member TestingChangelog $new.Changelog -Force
    $entry | Add-Member DownloadLinkTesting $link -Force
}
else {
    foreach ($name in 'DownloadLinkInstall', 'DownloadLinkUpdate', 'DownloadLinkTesting') { $entry | Add-Member $name $link -Force }
}
$entry | Add-Member LastUpdate ([string][DateTimeOffset]::UtcNow.ToUnixTimeSeconds()) -Force
[IO.File]::WriteAllText("$PSScriptRoot\repo.json", (ConvertTo-Json @($entry) -Depth 5) + "`n")

"Version $($entry.AssemblyVersion). The download: $out\latest.zip"
$names
