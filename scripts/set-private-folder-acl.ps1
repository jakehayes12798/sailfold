# Restricts a Sailfold folder (or file) to SYSTEM, Administrators and the accounts that need it.
#
# Order matters: the wanted grants are written first and inherited permissions are removed second, so the
# permissions are never empty and a failure part-way leaves access wider than intended, never locked out.
# Only the top folder is changed directly. Files and subfolders below it keep inheriting from it: icacls cannot write
# explicit entries onto plain files from a folder grant, so removing inheritance below the top (icacls /inheritance:r /T)
# would leave every file with an empty permission list. Broad groups are removed explicitly (also below the top) instead
# of resetting the tree, which would drop the entries that let the next step repair files owned by another account.

. (Join-Path $PSScriptRoot 'sailfold-console.ps1')

function Invoke-SailfoldIcacls {
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][string[]]$Arguments,
        [Parameter(Mandatory)][string]$Purpose
    )

    $icacls = (Get-Command icacls.exe -ErrorAction Stop).Source
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $output = ((& $icacls $Path @Arguments 2>&1 | ForEach-Object { "$_" }) -join ' ').Trim()
        $code = $LASTEXITCODE
    } finally { $ErrorActionPreference = $previous }

    if ($code -ne 0) {
        throw ("Could not $Purpose on '$Path': icacls exited with code $code and reported: $output " +
            "Permissions on this path may be partly changed (never emptied). Inspect them with: icacls '$Path'. " +
            "Run the script from an elevated PowerShell as the Windows user that owns Sailfold, check that every account named " +
            "in the call exists, then run it again. If access was lost, restore it with: icacls '$Path' /grant 'Administrators:(OI)(CI)F' /T")
    }
}

# Folders above a program or log folder matter too: whoever can rename or delete a parent can swap out everything below it.
# Folders made directly under a drive root inherit Modify for every signed-in account.

function Test-SailfoldBroadWriteRight {
    # Whether an allow entry lets a broad group (Everyone, Authenticated Users, INTERACTIVE, Users, Guests) change a folder or what is in it.
    param([Parameter(Mandatory)][string]$Sid, [Parameter(Mandatory)][int]$Rights)

    if ($Sid -notin 'S-1-1-0', 'S-1-5-11', 'S-1-5-4', 'S-1-5-32-545', 'S-1-5-32-546') { return $false }
    # Create files and folders, write attributes, delete, delete children, change permissions or owner, and the generic write and all bits.
    return [bool]($Rights -band 0x500D0156)
}

function Assert-SailfoldTrustedOwner {
    # An owner can always rewrite a folder's permissions, so only SYSTEM, Administrators, TrustedInstaller or the Sailfold owner may own it.
    param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][string]$InteractiveAccount)

    $owner = (Get-Acl -LiteralPath $Path).GetOwner([Security.Principal.SecurityIdentifier]).Value
    $interactive = (New-Object Security.Principal.NTAccount $InteractiveAccount).Translate([Security.Principal.SecurityIdentifier]).Value
    if ($owner -notin 'S-1-5-18', 'S-1-5-32-544', 'S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464', $interactive) {
        throw ("The folder '$Path' is owned by an account (SID $owner) that is not SYSTEM, Administrators or '$InteractiveAccount', so that account can change its permissions. " +
            "Check what is in it, then from an elevated prompt run: icacls '$Path' /setowner *S-1-5-32-544 and run this script again, or choose another folder.")
    }
}

function Protect-SailfoldFolderPath {
    <#
    .SYNOPSIS
      Checks who owns a folder and every folder above it, and takes away broad groups' write access to the folders above it.
    .DESCRIPTION
      Leaves the drive root and Windows' own folders (Windows, Program Files, ProgramData, Users) as they are. A parent that
      broad groups cannot write to is not changed. Otherwise the owner keeps Modify, and Users keep read access.
      The folder itself is left to Set-SailfoldPrivateFolderAcl. All owners are checked before anything is changed.
    .PARAMETER Path
      The program or log folder. It must exist.
    .PARAMETER InteractiveAccount
      The Windows account that owns Sailfold.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][string]$InteractiveAccount)

    $folder = [IO.DirectoryInfo]::new([IO.Path]::GetFullPath($Path))
    if (-not $folder.Exists) { throw "Folder does not exist: '$($folder.FullName)'. Create it first, then run this again." }
    $system = @($env:SystemRoot, $env:ProgramData, $env:ProgramFiles, ${env:ProgramFiles(x86)})
    if ($env:PUBLIC) { $system += Split-Path -Parent $env:PUBLIC }

    # Top down, without the drive root.
    $chain = @()
    for ($current = $folder; $current.Parent; $current = $current.Parent) {
        if ($system -notcontains $current.FullName.TrimEnd('\')) { $chain = @($current.FullName) + $chain }
    }
    foreach ($item in $chain) { Assert-SailfoldTrustedOwner -Path $item -InteractiveAccount $InteractiveAccount }

    foreach ($parent in $chain) {
        if ($parent -eq $folder.FullName) { continue }
        $rules = (Get-Acl -LiteralPath $parent).GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier])
        $open = $rules | Where-Object { $_.AccessControlType -eq 'Allow' -and (Test-SailfoldBroadWriteRight -Sid $_.IdentityReference.Value -Rights ([int]$_.FileSystemRights)) }
        if (-not $open) { continue }

        Invoke-SailfoldIcacls -Path $parent -Purpose 'keep the owner''s access' -Arguments @('/grant', '*S-1-5-18:(OI)(CI)F', '*S-1-5-32-544:(OI)(CI)F', "${InteractiveAccount}:(OI)(CI)M")
        Invoke-SailfoldIcacls -Path $parent -Purpose 'copy inherited permissions' -Arguments @('/inheritance:d')
        Invoke-SailfoldIcacls -Path $parent -Purpose 'remove broad group write permissions' -Arguments @('/remove:g', '*S-1-1-0', '*S-1-5-11', '*S-1-5-4', '*S-1-5-32-545', '*S-1-5-32-546')
        Invoke-SailfoldIcacls -Path $parent -Purpose 'keep read access for local users' -Arguments @('/grant', '*S-1-5-32-545:(OI)(CI)RX')
        Write-SailfoldWarning "Other local accounts can no longer change '$parent' or the folders in it that inherit its permissions, because a Sailfold folder is inside it. '$InteractiveAccount' keeps Modify."
    }
}

function Set-SailfoldPrivateFolderAcl {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Path,
        [string]$InteractiveAccount,
        [ValidateSet('R', 'RX', 'M')][string]$InteractiveAccess = 'M',
        [string]$ServiceAccount,
        [ValidateSet('R', 'RX', 'M')][string]$ServiceAccess = 'R'
    )

    $fullPath = [IO.Path]::GetFullPath($Path)
    if (-not (Test-Path -LiteralPath $fullPath -PathType Container)) {
        throw "Folder does not exist: '$fullPath'. Create it, or run the step that creates it first (for example the publish or install script), then run this again."
    }

    $rules = @('*S-1-5-18:(OI)(CI)F', '*S-1-5-32-544:(OI)(CI)F')
    if ($InteractiveAccount) { $rules += "${InteractiveAccount}:(OI)(CI)$InteractiveAccess" }
    if ($ServiceAccount) { $rules += "${ServiceAccount}:(OI)(CI)$ServiceAccess" }

    Invoke-SailfoldIcacls -Path $fullPath -Purpose 'set the allowed permissions' -Arguments (@('/grant:r') + $rules)
    Invoke-SailfoldIcacls -Path $fullPath -Purpose 'disable inherited permissions' -Arguments @('/inheritance:r')
    # Everyone, Authenticated Users and Users: drop any explicit grant left over from earlier setups.
    Invoke-SailfoldIcacls -Path $fullPath -Purpose 'remove broad group permissions' -Arguments @('/remove:g', '*S-1-1-0', '*S-1-5-11', '*S-1-5-32-545', '/T', '/C')
}

function Set-SailfoldPrivateFileAcl {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][string]$InteractiveAccount,
        [ValidateSet('R', 'M')][string]$InteractiveAccess = 'M'
    )

    $fullPath = [IO.Path]::GetFullPath($Path)
    if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) {
        throw "File does not exist: '$fullPath'. Create it first, then run this again."
    }

    Invoke-SailfoldIcacls -Path $fullPath -Purpose 'set the allowed permissions' -Arguments @('/grant:r', '*S-1-5-18:F', '*S-1-5-32-544:F', "${InteractiveAccount}:$InteractiveAccess", '/C')
    Invoke-SailfoldIcacls -Path $fullPath -Purpose 'disable inherited permissions' -Arguments @('/inheritance:r', '/C')
    Invoke-SailfoldIcacls -Path $fullPath -Purpose 'remove broad group permissions' -Arguments @('/remove:g', '*S-1-1-0', '*S-1-5-11', '*S-1-5-32-545', '/C')
}
