# Makes the download of a release and writes repo.json, the file that the plugin installer reads.
# First change Version (and Changelog) in SamplePlugin\NYarPit.csproj. Then see notes\release.md.
$ErrorActionPreference = 'Stop'
dotnet build "$PSScriptRoot\SamplePlugin\NYarPit.csproj" -c Release -p:Platform=x64 --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }

$out = "$PSScriptRoot\SamplePlugin\bin\x64\Release\NYarPit"
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead("$out\latest.zip")
$names = $zip.Entries | ForEach-Object { $_.FullName }
$zip.Dispose()
if ($names -match 'Expressway') { throw 'Expressway is in the download. It may not be distributed.' }

$entry = [IO.File]::ReadAllText("$out\NYarPit.json") | ConvertFrom-Json
$link = "https://github.com/Nyarshog/NYarPit/releases/download/v$($entry.AssemblyVersion)/latest.zip"
foreach ($name in 'DownloadLinkInstall', 'DownloadLinkUpdate', 'DownloadLinkTesting') { $entry | Add-Member $name $link -Force }
$entry | Add-Member LastUpdate ([string][DateTimeOffset]::UtcNow.ToUnixTimeSeconds()) -Force
[IO.File]::WriteAllText("$PSScriptRoot\repo.json", (ConvertTo-Json @($entry) -Depth 5) + "`n")

"Version $($entry.AssemblyVersion). The download: $out\latest.zip"
$names
