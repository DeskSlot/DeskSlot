# Fake ADFS cmdlets for the tests of Configure-AdfsDeskSlot.ps1: same names and the same parameter sets as the real
# ones (Microsoft Learn, module ADFS), record every call with its parameters and imitate an
# existing state. Dot-source this file; Reset-FakeAdfs sets an empty state. No real ADFS is touched.
# Strict on purpose: an unknown or missing parameter fails like the real cmdlet. The object parameters (InputObject,
# TargetApplication, ...) take fake types that the objects of this file are not, so piping an object into a fake fails
# with "The input object cannot be bound to any parameters", as the real Revoke-AdfsApplicationPermission does.
# The string parameters take no pipeline input here (some real ones do); the script never pipes into
# a changing ADFS cmdlet, so this is stricter than the real cmdlets, never looser.

if (-not ('FakeAdfs.OAuthPermission' -as [type])) {
    Add-Type -TypeDefinition @'
namespace FakeAdfs {
    public class OAuthPermission { public string Name { get; set; } }
    public class ServerApplication { public string Name { get; set; } }
    public class WebApiApplication { public string Name { get; set; } }
    public class ApplicationGroup { public string Name { get; set; } }
    public class ClaimDescription { public string Name { get; set; } }
}
'@
}

$global:FakeSecret = 'GEHEIM-NEP-7Q2W9E4R'
$global:FakeNewSecret = 'NIEUW-NEP-3K8L1M6N'

function global:Reset-FakeAdfs {
    $global:FakeAdfs = [pscustomobject]@{
        Groups = New-Object System.Collections.ArrayList
        ServerApps = New-Object System.Collections.ArrayList
        NativeApps = New-Object System.Collections.ArrayList
        WebApis = New-Object System.Collections.ArrayList
        Permissions = New-Object System.Collections.ArrayList
        Claims = New-Object System.Collections.ArrayList
        RelyingParties = New-Object System.Collections.ArrayList
        Calls = New-Object System.Collections.ArrayList
        FailOn = @{}
    }
}
function global:Add-FakeCall([string]$Name, $Bound) {
    $copy = @{}
    foreach ($k in $Bound.Keys) { $copy[$k] = $Bound[$k] }
    [void]$global:FakeAdfs.Calls.Add([pscustomobject]@{ Name = $Name; Params = $copy })
    # A test can let a cmdlet fail with a text of its own (for example an MSIS code).
    if ($global:FakeAdfs.FailOn.ContainsKey($Name)) { throw $global:FakeAdfs.FailOn[$Name] }
}
$global:FakeWriteCmdlets = @('Add-AdfsClaimDescription', 'Remove-AdfsClaimDescription', 'New-AdfsApplicationGroup', 'Remove-AdfsApplicationGroup',
    'Add-AdfsServerApplication', 'Set-AdfsServerApplication', 'Remove-AdfsServerApplication', 'Add-AdfsWebApiApplication', 'Set-AdfsWebApiApplication',
    'Remove-AdfsWebApiApplication', 'Grant-AdfsApplicationPermission', 'Revoke-AdfsApplicationPermission')
function global:Get-FakeWrites { @($global:FakeAdfs.Calls | Where-Object { $global:FakeWriteCmdlets -contains $_.Name }) }
function global:Test-FakeName($Items, $Names) { if (-not $Names) { return @($Items) }; return @($Items | Where-Object { @($Names) -contains $_.Name }) }

function global:Get-AdfsProperties {
    [CmdletBinding()] param()
    Add-FakeCall 'Get-AdfsProperties' $PSBoundParameters; [pscustomobject]@{ HostName = 'adfs.voorbeeld.nl' }
}

# ---------------------------------------------------------------- application groups
function global:Get-AdfsApplicationGroup {
    [CmdletBinding(DefaultParameterSetName = 'Name')]
    param([Parameter(ParameterSetName = 'Name', Position = 0)][string[]]$Name,
        [Parameter(ParameterSetName = 'ApplicationGroupIdentifier', Mandatory = $true)][string[]]$ApplicationGroupIdentifier)
    Add-FakeCall 'Get-AdfsApplicationGroup' $PSBoundParameters
    $all = $global:FakeAdfs.Groups.ToArray()
    if ($ApplicationGroupIdentifier) { return @($all | Where-Object { @($ApplicationGroupIdentifier) -contains $_.ApplicationGroupIdentifier }) }
    Test-FakeName $all $Name
}
function global:New-AdfsApplicationGroup {
    [CmdletBinding()]
    param([Parameter(Mandatory = $true, Position = 0)][string]$Name, [Parameter(Position = 1)][string]$ApplicationGroupIdentifier,
        [string]$Description, [switch]$Disabled, [switch]$PassThru)
    Add-FakeCall 'New-AdfsApplicationGroup' $PSBoundParameters
    [void]$global:FakeAdfs.Groups.Add([pscustomobject]@{ Name = $Name; ApplicationGroupIdentifier = $ApplicationGroupIdentifier })
}
function global:Remove-AdfsApplicationGroup {
    [CmdletBinding(DefaultParameterSetName = 'ApplicationGroupIdentifier')]
    param([Parameter(ParameterSetName = 'ApplicationGroupIdentifier', Mandatory = $true, Position = 0)][string]$TargetApplicationGroupIdentifier,
        [Parameter(ParameterSetName = 'Name', Mandatory = $true, Position = 0)][string]$TargetName,
        [Parameter(ParameterSetName = 'ApplicationGroupObject', Mandatory = $true, Position = 0, ValueFromPipeline = $true)][FakeAdfs.ApplicationGroup]$TargetApplicationGroup,
        [switch]$PassThru)
    process {
        Add-FakeCall 'Remove-AdfsApplicationGroup' $PSBoundParameters
        foreach ($g in @($global:FakeAdfs.Groups | Where-Object { $_.ApplicationGroupIdentifier -eq $TargetApplicationGroupIdentifier })) { $global:FakeAdfs.Groups.Remove($g) }
    }
}

# ---------------------------------------------------------------- server applications (and native clients, only read)
function global:Get-AdfsServerApplication {
    [CmdletBinding(DefaultParameterSetName = 'Name')]
    param([Parameter(ParameterSetName = 'Name', Position = 0)][string[]]$Name,
        [Parameter(ParameterSetName = 'Identifier', Mandatory = $true)][string[]]$Identifier,
        [Parameter(ParameterSetName = 'ApplicationGroupIdentifier', Mandatory = $true)][string]$ApplicationGroupIdentifier)
    Add-FakeCall 'Get-AdfsServerApplication' $PSBoundParameters
    $all = $global:FakeAdfs.ServerApps.ToArray()
    if ($Identifier) { return @($all | Where-Object { @($Identifier) -contains $_.Identifier }) }
    if ($ApplicationGroupIdentifier) { return @($all | Where-Object { $_.ApplicationGroupIdentifier -eq $ApplicationGroupIdentifier }) }
    Test-FakeName $all $Name
}
function global:Get-AdfsNativeClientApplication {
    [CmdletBinding(DefaultParameterSetName = 'Name')]
    param([Parameter(ParameterSetName = 'Name', Position = 0)][string[]]$Name,
        [Parameter(ParameterSetName = 'Identifier', Mandatory = $true)][string[]]$Identifier,
        [Parameter(ParameterSetName = 'ApplicationGroupIdentifier', Mandatory = $true)][string]$ApplicationGroupIdentifier)
    Add-FakeCall 'Get-AdfsNativeClientApplication' $PSBoundParameters
    Test-FakeName $global:FakeAdfs.NativeApps.ToArray() $Name
}
function global:Add-AdfsServerApplication {
    [CmdletBinding(DefaultParameterSetName = 'ApplicationGroupIdentifier')]
    param([Parameter(ParameterSetName = 'ApplicationGroupIdentifier', Mandatory = $true, Position = 0)][string]$ApplicationGroupIdentifier,
        [Parameter(ParameterSetName = 'ApplicationGroupObject', Mandatory = $true, Position = 0, ValueFromPipeline = $true)][FakeAdfs.ApplicationGroup]$ApplicationGroup,
        [Parameter(Mandatory = $true, Position = 1)][string]$Name, [Parameter(Mandatory = $true, Position = 2)][string]$Identifier,
        [Parameter(Position = 3)][string[]]$RedirectUri, [string]$Description, [string]$ADUserPrincipalName, [string]$LogoutUri,
        [switch]$GenerateClientSecret, [switch]$PassThru)
    Add-FakeCall 'Add-AdfsServerApplication' $PSBoundParameters
    $app = [pscustomobject]@{ Name = $Name; ApplicationGroupIdentifier = $ApplicationGroupIdentifier; Identifier = $Identifier; RedirectUri = @($RedirectUri); ClientSecret = $null }
    [void]$global:FakeAdfs.ServerApps.Add($app)
    if ($GenerateClientSecret) { return [pscustomobject]@{ Name = $Name; Identifier = $Identifier; ClientSecret = $global:FakeSecret } }
}
function global:Set-AdfsServerApplication {
    [CmdletBinding(DefaultParameterSetName = 'Identifier')]
    param([Parameter(ParameterSetName = 'Identifier', Mandatory = $true, Position = 0)][string]$TargetIdentifier,
        [Parameter(ParameterSetName = 'Name', Mandatory = $true, Position = 0)][string]$TargetName,
        [Parameter(ParameterSetName = 'ApplicationObject', Mandatory = $true, Position = 0, ValueFromPipeline = $true)][FakeAdfs.ServerApplication]$TargetApplication,
        [string]$Identifier, [string]$Name, [string[]]$RedirectUri, [string]$Description, [string]$ADUserPrincipalName, [string]$LogoutUri,
        [switch]$ChangeClientSecret, [switch]$ResetClientSecret, [switch]$PassThru)
    process {
        Add-FakeCall 'Set-AdfsServerApplication' $PSBoundParameters
        $app = @($global:FakeAdfs.ServerApps | Where-Object { $_.Identifier -eq $TargetIdentifier })[0]
        if ($PSBoundParameters.ContainsKey('RedirectUri')) { $app.RedirectUri = @($RedirectUri) }
        if ($ResetClientSecret) { return [pscustomobject]@{ Identifier = $TargetIdentifier; ClientSecret = $global:FakeNewSecret } }
    }
}
function global:Remove-AdfsServerApplication {
    [CmdletBinding(DefaultParameterSetName = 'Identifier')]
    param([Parameter(ParameterSetName = 'Identifier', Mandatory = $true, Position = 0)][string]$TargetIdentifier,
        [Parameter(ParameterSetName = 'Name', Mandatory = $true, Position = 0)][string]$TargetName,
        [Parameter(ParameterSetName = 'ApplicationObject', Mandatory = $true, Position = 0, ValueFromPipeline = $true)][FakeAdfs.ServerApplication]$TargetApplication,
        [switch]$PassThru)
    process {
        Add-FakeCall 'Remove-AdfsServerApplication' $PSBoundParameters
        foreach ($a in @($global:FakeAdfs.ServerApps | Where-Object { $_.Identifier -eq $TargetIdentifier })) { $global:FakeAdfs.ServerApps.Remove($a) }
    }
}

# ---------------------------------------------------------------- Web API applications
function global:Get-AdfsWebApiApplication {
    [CmdletBinding(DefaultParameterSetName = 'Name')]
    param([Parameter(ParameterSetName = 'Name', Position = 0)][string[]]$Name,
        [Parameter(ParameterSetName = 'Identifier', Mandatory = $true)][string[]]$Identifier,
        [Parameter(ParameterSetName = 'PrefixIdentifier', Mandatory = $true)][string]$PrefixIdentifier,
        [Parameter(ParameterSetName = 'ApplicationGroupIdentifier', Mandatory = $true)][string]$ApplicationGroupIdentifier)
    Add-FakeCall 'Get-AdfsWebApiApplication' $PSBoundParameters
    $all = $global:FakeAdfs.WebApis.ToArray()
    if ($Identifier) { return @($all | Where-Object { $i = @($_.Identifier); @($Identifier | Where-Object { $i -contains $_ }).Count -gt 0 }) }
    if ($ApplicationGroupIdentifier) { return @($all | Where-Object { $_.ApplicationGroupIdentifier -eq $ApplicationGroupIdentifier }) }
    Test-FakeName $all $Name
}
function global:Add-AdfsWebApiApplication {
    [CmdletBinding(DefaultParameterSetName = 'ApplicationGroupIdentifier')]
    param([Parameter(ParameterSetName = 'ApplicationGroupIdentifier', Mandatory = $true, Position = 0)][string]$ApplicationGroupIdentifier,
        [Parameter(ParameterSetName = 'ApplicationGroupObject', Mandatory = $true, Position = 0, ValueFromPipeline = $true)][FakeAdfs.ApplicationGroup]$ApplicationGroup,
        [Parameter(Mandatory = $true)][string]$Name, [Parameter(Mandatory = $true)][string[]]$Identifier,
        [string]$AccessControlPolicyName, [object]$AccessControlPolicyParameters, [string]$IssuanceTransformRules, [string]$IssuanceTransformRulesFile,
        [string]$IssuanceAuthorizationRules, [string]$Description, [switch]$PassThru)
    Add-FakeCall 'Add-AdfsWebApiApplication' $PSBoundParameters
    [void]$global:FakeAdfs.WebApis.Add([pscustomobject]@{ Name = $Name; ApplicationGroupIdentifier = $ApplicationGroupIdentifier; Identifier = @($Identifier); AccessControlPolicyName = $AccessControlPolicyName; IssuanceTransformRules = $IssuanceTransformRules })
}
function global:Set-AdfsWebApiApplication {
    [CmdletBinding(DefaultParameterSetName = 'Identifier')]
    param([Parameter(ParameterSetName = 'Identifier', Mandatory = $true, Position = 0)][string]$TargetIdentifier,
        [Parameter(ParameterSetName = 'Name', Mandatory = $true, Position = 0)][string]$TargetName,
        [Parameter(ParameterSetName = 'ApplicationObject', Mandatory = $true, Position = 0, ValueFromPipeline = $true)][FakeAdfs.WebApiApplication]$TargetApplication,
        [string]$Name, [string[]]$Identifier, [string]$AccessControlPolicyName, [string]$IssuanceTransformRules, [string]$IssuanceTransformRulesFile,
        [string]$Description, [switch]$PassThru)
    process {
        Add-FakeCall 'Set-AdfsWebApiApplication' $PSBoundParameters
        $api = @($global:FakeAdfs.WebApis | Where-Object { @($_.Identifier) -contains $TargetIdentifier })[0]
        if ($PSBoundParameters.ContainsKey('IssuanceTransformRules')) { $api.IssuanceTransformRules = $IssuanceTransformRules }
    }
}
function global:Remove-AdfsWebApiApplication {
    [CmdletBinding(DefaultParameterSetName = 'Identifier')]
    param([Parameter(ParameterSetName = 'Identifier', Mandatory = $true, Position = 0)][string]$TargetIdentifier,
        [Parameter(ParameterSetName = 'Name', Mandatory = $true, Position = 0)][string]$TargetName,
        [Parameter(ParameterSetName = 'ApplicationObject', Mandatory = $true, Position = 0, ValueFromPipeline = $true)][FakeAdfs.WebApiApplication]$TargetApplication,
        [switch]$PassThru)
    process {
        Add-FakeCall 'Remove-AdfsWebApiApplication' $PSBoundParameters
        foreach ($a in @($global:FakeAdfs.WebApis | Where-Object { @($_.Identifier) -contains $TargetIdentifier })) { $global:FakeAdfs.WebApis.Remove($a) }
    }
}

# ---------------------------------------------------------------- permissions
function global:Get-AdfsApplicationPermission {
    # The real parameters are plural: -Identifiers, -ClientRoleIdentifiers, -ServerRoleIdentifiers.
    [CmdletBinding(DefaultParameterSetName = 'Identifier')]
    param([Parameter(ParameterSetName = 'Identifier', Position = 0)][string[]]$Identifiers,
        [Parameter(ParameterSetName = 'ClientRoleIdentifier', Position = 0)][string[]]$ClientRoleIdentifiers,
        [Parameter(ParameterSetName = 'ServerRoleIdentifier', Position = 0)][string[]]$ServerRoleIdentifiers)
    Add-FakeCall 'Get-AdfsApplicationPermission' $PSBoundParameters
    $all = $global:FakeAdfs.Permissions.ToArray()
    if ($ClientRoleIdentifiers) { return @($all | Where-Object { @($ClientRoleIdentifiers) -contains $_.ClientRoleIdentifier }) }
    if ($ServerRoleIdentifiers) { return @($all | Where-Object { @($ServerRoleIdentifiers) -contains $_.ServerRoleIdentifier }) }
    $all
}
function global:Grant-AdfsApplicationPermission {
    [CmdletBinding(DefaultParameterSetName = 'ClientRoleIdentifier')]
    param([Parameter(ParameterSetName = 'ClientRoleIdentifier', Mandatory = $true, Position = 0)][string]$ClientRoleIdentifier,
        [Parameter(ParameterSetName = 'PermitAllRegisteredClients', Mandatory = $true)][switch]$AllowAllRegisteredClients,
        [Parameter(Mandatory = $true, Position = 1)][string]$ServerRoleIdentifier, [Parameter(Position = 2)][string[]]$ScopeNames,
        [string]$Description, [switch]$PassThru)
    Add-FakeCall 'Grant-AdfsApplicationPermission' $PSBoundParameters
    [void]$global:FakeAdfs.Permissions.Add([pscustomobject]@{ ClientRoleIdentifier = $ClientRoleIdentifier; ServerRoleIdentifier = $ServerRoleIdentifier; ScopeNames = @($ScopeNames) })
}
function global:Revoke-AdfsApplicationPermission {
    [CmdletBinding(DefaultParameterSetName = 'Identifier')]
    param([Parameter(ParameterSetName = 'Identifier', Mandatory = $true, Position = 0)][string]$TargetIdentifier,
        [Parameter(ParameterSetName = 'RoleIdentifier', Position = 0)][string]$TargetClientRoleIdentifier,
        [Parameter(ParameterSetName = 'RoleIdentifier', Position = 1)][string]$TargetServerRoleIdentifier,
        [Parameter(ParameterSetName = 'InputObject', Mandatory = $true, Position = 0, ValueFromPipeline = $true)][FakeAdfs.OAuthPermission]$InputObject)
    process {
        Add-FakeCall 'Revoke-AdfsApplicationPermission' $PSBoundParameters
        if ($PSCmdlet.ParameterSetName -eq 'RoleIdentifier') {
            # With only one of the two, the real ADFS might revoke more than intended: the tests demand both.
            if (-not $TargetClientRoleIdentifier -or -not $TargetServerRoleIdentifier) { throw 'Nep-ADFS: geef zowel -TargetClientRoleIdentifier als -TargetServerRoleIdentifier.' }
            foreach ($p in @($global:FakeAdfs.Permissions | Where-Object { $_.ClientRoleIdentifier -eq $TargetClientRoleIdentifier -and $_.ServerRoleIdentifier -eq $TargetServerRoleIdentifier })) { $global:FakeAdfs.Permissions.Remove($p) }
        }
    }
}

# ---------------------------------------------------------------- claim descriptions and trusts (read)
function global:Get-AdfsClaimDescription {
    [CmdletBinding(DefaultParameterSetName = 'Name')]
    param([Parameter(ParameterSetName = 'Name', Position = 0)][string[]]$Name,
        [Parameter(ParameterSetName = 'Identifier', Mandatory = $true)][string[]]$ClaimType,
        [Parameter(ParameterSetName = 'ShortName', Mandatory = $true)][string[]]$ShortName)
    Add-FakeCall 'Get-AdfsClaimDescription' $PSBoundParameters
    $all = $global:FakeAdfs.Claims.ToArray()
    if ($ClaimType) { return @($all | Where-Object { @($ClaimType) -contains $_.ClaimType }) }
    Test-FakeName $all $Name
}
function global:Add-AdfsClaimDescription {
    [CmdletBinding()]
    param([Parameter(Mandatory = $true)][string]$Name, [Parameter(Mandatory = $true)][string]$ClaimType, [string]$ShortName,
        [bool]$IsAccepted, [bool]$IsOffered, [bool]$IsRequired, [string]$Notes, [switch]$PassThru)
    Add-FakeCall 'Add-AdfsClaimDescription' $PSBoundParameters
    [void]$global:FakeAdfs.Claims.Add([pscustomobject]@{ Name = $Name; ClaimType = $ClaimType })
}
function global:Remove-AdfsClaimDescription {
    [CmdletBinding(DefaultParameterSetName = 'Name')]
    param([Parameter(ParameterSetName = 'Name', Mandatory = $true, Position = 0)][string]$TargetName,
        [Parameter(ParameterSetName = 'ShortName', Mandatory = $true, Position = 0)][string]$TargetShortName,
        [Parameter(ParameterSetName = 'Identifier', Mandatory = $true, Position = 0)][string]$TargetClaimType,
        [Parameter(ParameterSetName = 'InputObject', Mandatory = $true, Position = 0, ValueFromPipeline = $true)][FakeAdfs.ClaimDescription]$TargetClaimDescription,
        [switch]$PassThru)
    process {
        Add-FakeCall 'Remove-AdfsClaimDescription' $PSBoundParameters
        foreach ($c in @($global:FakeAdfs.Claims | Where-Object { $_.ClaimType -eq $TargetClaimType })) { $global:FakeAdfs.Claims.Remove($c) }
    }
}
function global:Get-AdfsRelyingPartyTrust {
    [CmdletBinding(DefaultParameterSetName = 'Name')]
    param([Parameter(ParameterSetName = 'Name', Position = 0)][string[]]$Name,
        [Parameter(ParameterSetName = 'Identifier', Mandatory = $true)][string[]]$Identifier,
        [Parameter(ParameterSetName = 'PrefixIdentifier', Mandatory = $true)][string]$PrefixIdentifier)
    Add-FakeCall 'Get-AdfsRelyingPartyTrust' $PSBoundParameters
    Test-FakeName $global:FakeAdfs.RelyingParties.ToArray() $Name
}
function global:Get-AdfsClaimsProviderTrust {
    [CmdletBinding(DefaultParameterSetName = 'Name')]
    param([Parameter(ParameterSetName = 'Name', Position = 0)][string[]]$Name,
        [Parameter(ParameterSetName = 'Identifier', Mandatory = $true)][string[]]$Identifier)
    Add-FakeCall 'Get-AdfsClaimsProviderTrust' $PSBoundParameters; @()
}

Reset-FakeAdfs
