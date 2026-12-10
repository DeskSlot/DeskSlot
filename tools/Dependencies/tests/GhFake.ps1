# A fake gh (GitHub CLI) for the tests of Submit-DependencySnapshot.ps1: records every call and imitates the answers of
# auth status, repo view and api. Dot-source this file; Reset-FakeDepGh sets an empty state. The tests pass
# -Gh Invoke-FakeDepGh, so the real gh is never called. No network. The "token" below is a fake value that the tests look
# for in the output of the script: it must never be shown.

function global:Reset-FakeDepGh {
    $global:FakeDepGh = [pscustomobject]@{
        LoggedIn = $true
        Calls = New-Object System.Collections.ArrayList
        Bodies = New-Object System.Collections.ArrayList
        Refuse = $false
    }
}

function global:Get-FakeDepGhToken { 'gho_NEPTOKEN0000000000000000000000000000' }

function global:Invoke-FakeDepGh {
    $a = @($args | ForEach-Object { "$_" })
    [void]$global:FakeDepGh.Calls.Add(($a -join ' '))
    $sub = (@($a | Select-Object -First 2)) -join ' '
    if ($sub -eq 'auth status') {
        if ($global:FakeDepGh.LoggedIn) { "github.com: Logged in to github.com account test (keyring)`n  - Token: $(Get-FakeDepGhToken)"; $global:LASTEXITCODE = 0 }
        else { 'You are not logged into any GitHub hosts. To log in, run: gh auth login'; $global:LASTEXITCODE = 1 }
        return
    }
    if ($sub -eq 'repo view') { '{"nameWithOwner":"voorbeeld/deskslot","url":"https://github.com/voorbeeld/deskslot"}'; $global:LASTEXITCODE = 0; return }
    if ($a[0] -eq 'api') {
        $i = [array]::IndexOf($a, '--input')
        if ($i -ge 0) { [void]$global:FakeDepGh.Bodies.Add([System.IO.File]::ReadAllText($a[$i + 1])) }
        if ($global:FakeDepGh.Refuse) { '{"message":"Validation Failed","status":"422"}'; $global:LASTEXITCODE = 1; return }
        '{"id":1234,"created_at":"2026-12-06T12:00:00Z","result":"SUCCESS","message":"Dependency results for the repo have been successfully updated."}'; $global:LASTEXITCODE = 0
        return
    }
    "nep-gh kent deze opdracht niet: $($a -join ' ')"; $global:LASTEXITCODE = 1
}

# Every gh call that changes something at GitHub (or touches a token).
function global:Get-FakeDepGhWrites { @($global:FakeDepGh.Calls | Where-Object { $_ -match '^(api |auth (login|logout|token|refresh)|repo (create|edit|delete)|secret )' }) }

Reset-FakeDepGh
