# A fake gh (GitHub CLI) for the tests of New-Release.ps1: records every call and imitates the answers of auth status,
# release view, release list, release create and release delete. Dot-source this file; Reset-FakeGh sets an empty state.
# The tests pass -Gh Invoke-FakeGh, so the real gh is never called, also not when it is installed. No network, no token.

function global:Reset-FakeGh {
    $global:FakeGh = [pscustomobject]@{
        LoggedIn = $true
        Releases = New-Object System.Collections.ArrayList
        Calls = New-Object System.Collections.ArrayList
    }
}

function global:Invoke-FakeGh {
    $a = @($args | ForEach-Object { "$_" })
    [void]$global:FakeGh.Calls.Add(($a -join ' '))
    $sub = (@($a | Select-Object -First 2)) -join ' '
    switch ($sub) {
        'auth status' {
            if ($global:FakeGh.LoggedIn) { 'github.com: Logged in (nep)'; $global:LASTEXITCODE = 0 }
            else { 'You are not logged into any GitHub hosts. To log in, run: gh auth login'; $global:LASTEXITCODE = 1 }
        }
        'release view' {
            if (@($global:FakeGh.Releases | Where-Object { $_.tagName -eq $a[2] }).Count -gt 0) { "tag: $($a[2])"; $global:LASTEXITCODE = 0 }
            else { 'release not found'; $global:LASTEXITCODE = 1 }
        }
        'release list' { ConvertTo-Json -InputObject @($global:FakeGh.Releases.ToArray()) -Compress; $global:LASTEXITCODE = 0 }
        'release create' {
            [void]$global:FakeGh.Releases.Add([pscustomobject]@{ tagName = $a[2]; name = $a[2]; createdAt = '2026-10-31T12:00:00Z' })
            "https://github.com/voorbeeld/deskslot/releases/tag/$($a[2])"; $global:LASTEXITCODE = 0
        }
        'release delete' {
            foreach ($r in @($global:FakeGh.Releases | Where-Object { $_.tagName -eq $a[2] })) { $global:FakeGh.Releases.Remove($r) }
            $global:LASTEXITCODE = 0
        }
        default { "nep-gh kent deze opdracht niet: $($a -join ' ')"; $global:LASTEXITCODE = 1 }
    }
}

# Every gh call that changes something at GitHub (or touches a token).
function global:Get-FakeGhWrites { @($global:FakeGh.Calls | Where-Object { $_ -match '^(release (create|delete|edit|upload)|auth (login|logout|token|refresh)|api |repo |secret )' }) }

function global:Add-FakeGhReleases([string[]]$Tags) {
    foreach ($t in $Tags) { [void]$global:FakeGh.Releases.Add([pscustomobject]@{ tagName = $t; name = $t; createdAt = '2026-10-01T12:00:00Z' }) }
}

Reset-FakeGh
