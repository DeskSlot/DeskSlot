# DeskSlot.Release: the pure logic of New-Release.ps1, without Git, gh or files,
# so it can be tested on the development PC (tools/Release/tests/Release.Tests.ps1, run by dotnet test).
# Windows PowerShell 5.1 compatible. Texts for the user are Dutch.

Set-StrictMode -Version 2.0

# The retention rule: the newest releases that always stay, besides the version in production.
$script:KeepNewest = 5

function Get-ReleaseKeepCount { return $script:KeepNewest }

function Get-ReleaseTag {
    # The tag of a version: v<MAJOR.MINOR.PATCH>.
    param([Parameter(Mandatory)][string]$Version)
    return "v$Version"
}

function ConvertFrom-ReleaseTag {
    # The version of a tag v<MAJOR.MINOR.PATCH>, or $null for any other tag (those are never touched).
    param([string]$Tag)
    $m = [regex]::Match("$Tag", '^v((0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*))\z')
    if (-not $m.Success) { return $null }
    return $m.Groups[1].Value
}

function Test-NewerThanTags {
    # A new release must be higher than every existing version tag. Returns a problem (Dutch) or $null.
    param([Parameter(Mandatory)][string]$Version, [string[]]$Tags = @())
    $highest = $null
    foreach ($t in @($Tags)) {
        $v = ConvertFrom-ReleaseTag $t
        if ($v -and ($null -eq $highest -or [version]$v -gt [version]$highest)) { $highest = $v }
    }
    if ($null -ne $highest -and [version]$Version -le [version]$highest) {
        return "Versie $Version is niet hoger dan de hoogste bestaande tag v$highest. Verhoog de versie in Directory.Build.props."
    }
    return $null
}

function Test-ReleaseNotes {
    # The release notes (no separate CHANGELOG): what is new, where tested, what not.
    # Returns the problems (Dutch); empty = usable.
    param([AllowEmptyString()][string]$Text)
    $problems = New-Object System.Collections.Generic.List[string]
    if ("$Text".Trim().Length -eq 0) { $problems.Add('Het bestand met de notities is leeg.'); return @($problems) }
    if ($Text -notmatch '(?im)^#+\s*Nieuw') { $problems.Add('In de notities ontbreekt het kopje "## Nieuw" (wat is nieuw).') }
    if ($Text -notmatch '(?im)^#+\s*Getest') { $problems.Add('In de notities ontbreekt het kopje "## Getest" (waar en op welke server getest).') }
    if ($Text -notmatch '(?im)^#+\s*Niet getest') { $problems.Add('In de notities ontbreekt het kopje "## Niet getest".') }
    if ($Text -match '\b(ghp|gho|ghu|ghs|ghr)_[A-Za-z0-9]{20,}|\bgithub_pat_[A-Za-z0-9_]{20,}|-----BEGIN [A-Z ]*PRIVATE KEY-----') {
        $problems.Add('In de notities staat iets dat op een token of sleutel lijkt; dat hoort nooit in een release.')
    }
    return @($problems)
}

function Select-ReleasesToRemove {
    # Per release: Bewaren or Verwijderen, with the reason. Always kept: the newest $script:KeepNewest version releases,
    # the version in production, and every release whose tag is not v<MAJOR.MINOR.PATCH> (not judged).
    param([object[]]$Releases = @(), [Parameter(Mandatory)][string]$InProduction)
    $versioned = @(@($Releases) | Where-Object { ConvertFrom-ReleaseTag $_.tagName } | Sort-Object -Descending -Property { [version](ConvertFrom-ReleaseTag $_.tagName) })
    $out = New-Object System.Collections.Generic.List[object]
    for ($i = 0; $i -lt $versioned.Count; $i++) {
        $v = ConvertFrom-ReleaseTag $versioned[$i].tagName
        if ($v -eq $InProduction) { $out.Add([pscustomobject]@{ Tag = $versioned[$i].tagName; Version = $v; Action = 'Bewaren'; Reason = 'in productie' }) }
        elseif ($i -lt $script:KeepNewest) { $out.Add([pscustomobject]@{ Tag = $versioned[$i].tagName; Version = $v; Action = 'Bewaren'; Reason = "een van de nieuwste $($script:KeepNewest)" }) }
        else { $out.Add([pscustomobject]@{ Tag = $versioned[$i].tagName; Version = $v; Action = 'Verwijderen'; Reason = "ouder dan de nieuwste $($script:KeepNewest) en niet in productie" }) }
    }
    foreach ($r in @($Releases)) {
        if (-not (ConvertFrom-ReleaseTag $r.tagName)) { $out.Add([pscustomobject]@{ Tag = $r.tagName; Version = ''; Action = 'Bewaren'; Reason = 'geen versietag (niet beoordeeld)' }) }
    }
    return $out.ToArray()
}

# The files that must be next to the zip and in its .sha256 file: the deployment scripts for the IIS server and the
# ADFS scripts for the ADFS server (since 0.1.0 the ADFS scripts are a separate file of the release too).
$script:RequiredFiles = @('Install-DeskSlot.ps1', 'DeskSlot.Deploy.psm1', 'Configure-AdfsDeskSlot.ps1', 'DeskSlot.Adfs.psm1', 'instellingen.voorbeeld.psd1')

function Get-ReleaseFileNames {
    # The files of a release, from the .sha256 file of the package: the zip, the .sha256 file itself and every other file
    # named in it, so the release and its checksum file always name the same files. Missing: one of the
    # required files is not in the .sha256 file; Extra: names other than the zip and the required files.
    param([Parameter(Mandatory)][string]$ZipName, [string[]]$ChecksumLines = @())
    $named = New-Object System.Collections.Generic.List[string]
    foreach ($line in $ChecksumLines) {
        $m = [regex]::Match("$line".Trim(), '^[0-9A-Fa-f]{64}\s+\*?(?<name>.+)$')
        if ($m.Success) { $named.Add($m.Groups['name'].Value.Trim()) }
    }
    $others = @($named | Where-Object { $_ -ine $ZipName })
    [pscustomobject]@{
        Files   = @(@($ZipName, "$ZipName.sha256") + $others)
        Missing = @($script:RequiredFiles | Where-Object { $others -notcontains $_ })
        Extra   = @($others | Where-Object { $script:RequiredFiles -notcontains $_ })
        HasZip  = ($named -contains $ZipName)
    }
}

function Get-ZipManifest {
    # manifest.json from a package, or $null.
    param([Parameter(Mandatory)][string]$ZipPath)
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [System.IO.Compression.ZipFile]::OpenRead([System.IO.Path]::GetFullPath($ZipPath))
    try {
        $entry = $archive.GetEntry('manifest.json')
        if (-not $entry) { return $null }
        $reader = New-Object System.IO.StreamReader($entry.Open())
        try { return ($reader.ReadToEnd() | ConvertFrom-Json) } finally { $reader.Dispose() }
    }
    finally { $archive.Dispose() }
}

Export-ModuleMember -Function *-*
