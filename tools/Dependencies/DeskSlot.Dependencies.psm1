<#
    The logic of Submit-DependencySnapshot.ps1: turn the packages.lock.json files of the
    repository into a snapshot for the dependency submission API of GitHub, so the dependency graph and Dependabot also
    see the indirect packages and the versions that come from Directory.Build.props. Windows PowerShell 5.1, no network.
    Only names and versions of packages and the paths of the lock files; nothing of an organisation.
#>

Set-StrictMode -Version 2.0

# A fixed correlator and detector name: GitHub keeps only the latest snapshot per combination, so each new list
# replaces the previous one.
$script:Correlator = 'deskslot-lockfiles'
$script:DetectorName = 'deskslot-lockfiles'
$script:DetectorVersion = '1.0.0'

function Get-SnapshotCorrelator { $script:Correlator }
function Get-SnapshotDetectorName { $script:DetectorName }

function Get-DependencyScope {
    # src/ is the app (runtime); tests/ and tools/ are only for development.
    param([string]$Path)
    $p = $Path.Replace('\', '/')
    if ($p.StartsWith('src/')) { return 'runtime' }
    return 'development'
}

function ConvertTo-PackageUrl {
    # A purl: pkg:<type>/<name>@<version>, name and version percent-encoded.
    param([string]$Type, [string]$Name, [string]$Version)
    return 'pkg:{0}/{1}@{2}' -f $Type, [System.Uri]::EscapeDataString($Name), [System.Uri]::EscapeDataString($Version)
}

function Get-LockPackages {
    # The packages of one packages.lock.json, over all targets (net10.0 and net10.0/win-x64), without duplicates and
    # without projects. Direct in any target counts as direct. Returns objects with Name, Version and Direct.
    param([string]$Json)
    $lock = $Json | ConvertFrom-Json
    $found = @{}
    if ($null -eq $lock -or -not ($lock.PSObject.Properties.Name -contains 'dependencies')) { throw 'Dit is geen packages.lock.json: het onderdeel dependencies ontbreekt.' }
    foreach ($target in @($lock.dependencies.PSObject.Properties)) {
        foreach ($p in @($target.Value.PSObject.Properties)) {
            $d = $p.Value
            $type = "$($d.type)"
            if ($type -eq 'Project') { continue }
            if (-not ($d.PSObject.Properties.Name -contains 'resolved') -or -not "$($d.resolved)") { continue }
            $key = "$($p.Name)@$($d.resolved)"
            $direct = ($type -eq 'Direct')
            if ($found.ContainsKey($key)) { if ($direct) { $found[$key].Direct = $true } }
            else { $found[$key] = [pscustomobject]@{ Name = $p.Name; Version = "$($d.resolved)"; Direct = $direct } }
        }
    }
    return @($found.Values | Sort-Object Name, Version)
}

function Get-QuillVersion {
    # The version from the delivered file itself (Quill sets version="x.y.z"), so a new Quill is never forgotten.
    param([string]$Text)
    $versions = @([regex]::Matches($Text, '\bversion="(\d+\.\d+\.\d+)"') | ForEach-Object { $_.Groups[1].Value } | Select-Object -Unique)
    if ($versions.Count -ne 1) { throw "De versie van Quill is niet eenduidig te lezen uit quill.js (gevonden: $($versions.Count))." }
    return $versions[0]
}

function New-DependencySnapshot {
    # LockFiles: objects with Path (relative to the repository, with /) and Text. Quill: $null or an object with Path
    # and Version. Returns the body of the request as an ordered dictionary.
    param(
        [object[]]$LockFiles,
        [object]$Quill,
        [string]$Sha,
        [string]$Ref = 'refs/heads/main',
        [string]$Scanned,
        [string]$JobId,
        [string]$DetectorUrl
    )
    $manifests = [ordered]@{}
    foreach ($f in @($LockFiles)) {
        $path = $f.Path.Replace('\', '/')
        $scope = Get-DependencyScope $path
        $resolved = [ordered]@{}
        foreach ($p in @(Get-LockPackages $f.Text)) {
            $resolved["$($p.Name)@$($p.Version)"] = [ordered]@{
                package_url  = ConvertTo-PackageUrl 'nuget' $p.Name $p.Version
                relationship = $(if ($p.Direct) { 'direct' } else { 'indirect' })
                scope        = $scope
            }
        }
        $manifests[$path] = [ordered]@{ name = $path; file = [ordered]@{ source_location = $path }; resolved = $resolved }
    }
    if ($null -ne $Quill) {
        $qp = $Quill.Path.Replace('\', '/')
        $manifests[$qp] = [ordered]@{
            name = $qp; file = [ordered]@{ source_location = $qp }
            resolved = [ordered]@{ "quill@$($Quill.Version)" = [ordered]@{ package_url = ConvertTo-PackageUrl 'npm' 'quill' $Quill.Version; relationship = 'direct'; scope = (Get-DependencyScope $qp) } }
        }
    }
    return [ordered]@{
        version   = 0
        sha       = $Sha
        ref       = $Ref
        job       = [ordered]@{ correlator = $script:Correlator; id = $JobId }
        detector  = [ordered]@{ name = $script:DetectorName; version = $script:DetectorVersion; url = $DetectorUrl }
        scanned   = $Scanned
        manifests = $manifests
    }
}

function Get-SnapshotSummary {
    # Counts for the screen: manifests, entries (direct and indirect), distinct packages, and the versions of EF Core.
    param($Snapshot)
    $entries = New-Object System.Collections.Generic.List[object]
    foreach ($m in @($Snapshot.manifests.Values)) { foreach ($r in @($m.resolved.Values)) { $entries.Add($r) } }
    $purls = @($entries | ForEach-Object { $_.package_url })
    $ef = @($purls | Where-Object { $_ -like 'pkg:nuget/Microsoft.EntityFrameworkCore.Sqlite@*' } | ForEach-Object { $_.Substring($_.IndexOf('@') + 1) } | Select-Object -Unique)
    [pscustomobject]@{
        Manifests = @($Snapshot.manifests.Keys).Count
        Entries   = $entries.Count
        Direct    = @($entries | Where-Object { $_.relationship -eq 'direct' }).Count
        Indirect  = @($entries | Where-Object { $_.relationship -eq 'indirect' }).Count
        Distinct  = @($purls | Select-Object -Unique).Count
        EfCore    = $ef
        Quill     = @($purls | Where-Object { $_ -like 'pkg:npm/quill@*' })
    }
}

function Get-EfCoreVersion {
    # EfCoreVersion from Directory.Build.props (the place where the version of EF Core is set).
    param([string]$PropsText)
    $m = [regex]::Match($PropsText, '<EfCoreVersion>\s*([^<\s]+)\s*</EfCoreVersion>')
    if ($m.Success) { return $m.Groups[1].Value }
    return $null
}

function Test-InsideFolder {
    # True when Path lies in Folder (or is Folder); both made absolute first.
    param([string]$Path, [string]$Folder)
    $p = [System.IO.Path]::GetFullPath($Path).TrimEnd('\') + '\'
    $f = [System.IO.Path]::GetFullPath($Folder).TrimEnd('\') + '\'
    return $p.StartsWith($f, [System.StringComparison]::OrdinalIgnoreCase)
}

function Format-SubmitResult {
    # The answer of GitHub (201: id, created_at, result, message) in plain Dutch.
    param([string]$Json)
    try { $r = $Json | ConvertFrom-Json } catch { return "GitHub gaf een antwoord dat niet te lezen is: $Json" }
    $names = @($r.PSObject.Properties.Name)
    $get = { param($n) if ($names -contains $n) { "$($r.$n)" } else { '' } }
    return "GitHub heeft de lijst ontvangen (nummer $(& $get 'id'), op $(& $get 'created_at')). Uitkomst: $(& $get 'result'). Toelichting van GitHub: $(& $get 'message')"
}

Export-ModuleMember -Function Get-SnapshotCorrelator, Get-SnapshotDetectorName, Get-DependencyScope, ConvertTo-PackageUrl, Get-LockPackages, Get-QuillVersion, New-DependencySnapshot, Get-SnapshotSummary, Get-EfCoreVersion, Test-InsideFolder, Format-SubmitResult
