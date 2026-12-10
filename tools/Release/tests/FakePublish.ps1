<#
    A fake Publish-DeskSlot.ps1 for the tests of New-Release.ps1: no dotnet build or test, but the same output as the
    real one: deskslot-<version>-<commit>.zip (a small complete package with manifest.json), the .sha256 file and the
    two deployment scripts and the two ADFS scripts. Run in the (temporary) repository. $env:DESKSLOT_FAKE_PUBLISH: 'fail' = exit 1,
    'plant' = an app.db in the zip, 'commit' = another commit in the manifest, 'noadfs' = without the ADFS scripts.
#>
param([string]$OutputFolder)
$ErrorActionPreference = 'Stop'
$deploy = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\Deploy'))
Import-Module (Join-Path $deploy 'DeskSlot.Deploy.psm1') -Force
if ($env:DESKSLOT_FAKE_PUBLISH -eq 'fail') { Write-Host 'Niet alle tests zijn geslaagd (nep).'; exit 1 }

$version = Get-ProjectVersion -PropsText ([System.IO.File]::ReadAllText((Join-Path (Get-Location).Path 'Directory.Build.props')))
$commit = (& git rev-parse HEAD).Trim()
$short = (& git rev-parse --short HEAD).Trim()
if ($env:DESKSLOT_FAKE_PUBLISH -eq 'commit') { $commit = 'b' * 40 }
$name = Get-PackageName -Version $version -ShortCommit $short
New-Item -ItemType Directory -Force -Path $OutputFolder | Out-Null

$files = [ordered]@{}
foreach ($f in 'DeskSlot.Web.exe', 'DeskSlot.Web.dll', 'DeskSlot.Web.runtimeconfig.json', 'web.config', 'e_sqlite3.dll',
    'wwwroot\index.html', 'wwwroot\admin\index.html', 'wwwroot\lib\quill\quill.js', 'licenses\LICENSE-LiberationSans.txt') { $files[$f] = 'x' }
$files['appsettings.json'] = '{ "ConnectionStrings": { "Default": "Data Source=data/app.db" } }'
$files['manifest.json'] = (New-PackageManifest -Version $version -Commit $commit -CommitDate '2026-10-31T09:00:00+01:00' -Built (Get-Date) `
    -TargetRuntime '10.0.0' -TestedRuntime '10.0.12' -PdfLibrary 'PDFsharp-MigraDoc 6.2.4' -FileCount 11 -Package $name) | ConvertTo-Json -Depth 4
if ($env:DESKSLOT_FAKE_PUBLISH -eq 'plant') { $files['app.db'] = 'SQLite format 3' }

Add-Type -AssemblyName System.IO.Compression
$zip = Join-Path $OutputFolder "$name.zip"
$stream = [System.IO.File]::Create($zip)
$archive = New-Object System.IO.Compression.ZipArchive($stream, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($k in $files.Keys) {
        $w = New-Object System.IO.StreamWriter($archive.CreateEntry($k.Replace('\', '/')).Open())
        try { $w.Write($files[$k]) } finally { $w.Dispose() }
    }
}
finally { $archive.Dispose(); $stream.Dispose() }
$lines = @(Format-ChecksumLine (Get-Sha256 $zip) "$name.zip")
foreach ($s in 'Install-DeskSlot.ps1', 'DeskSlot.Deploy.psm1') {
    Copy-Item -LiteralPath (Join-Path $deploy $s) -Destination (Join-Path $OutputFolder $s) -Force
    $lines += Format-ChecksumLine (Get-Sha256 (Join-Path $OutputFolder $s)) $s
}
$adfs = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\Adfs'))
foreach ($s in 'Configure-AdfsDeskSlot.ps1', 'DeskSlot.Adfs.psm1') {
    if ($env:DESKSLOT_FAKE_PUBLISH -eq 'noadfs') { continue }
    Copy-Item -LiteralPath (Join-Path $adfs $s) -Destination (Join-Path $OutputFolder $s) -Force
    $lines += Format-ChecksumLine (Get-Sha256 (Join-Path $OutputFolder $s)) $s
}
Copy-Item -LiteralPath (Join-Path $deploy 'instellingen.voorbeeld.psd1') -Destination (Join-Path $OutputFolder 'instellingen.voorbeeld.psd1') -Force
$lines += Format-ChecksumLine (Get-Sha256 (Join-Path $OutputFolder 'instellingen.voorbeeld.psd1')) 'instellingen.voorbeeld.psd1'
[System.IO.File]::WriteAllLines("$zip.sha256", $lines, (New-Object System.Text.UTF8Encoding($false)))
Write-Host "Pakket (nep): $zip"
exit 0
