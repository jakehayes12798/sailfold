# Restricts a Sailfold folder (or file) to SYSTEM, Administrators and the accounts that need it.
#
# Order matters: the wanted grants are written first and inherited permissions are removed second, so the
# permissions are never empty and a failure part-way leaves access wider than intended, never locked out.
# Only the top folder is changed directly. Files and subfolders below it keep inheriting from it: icacls cannot write
# explicit entries onto plain files from a folder grant, so removing inheritance below the top (icacls /inheritance:r /T)
# would leave every file with an empty permission list. Entries of every account that is not wanted are removed one by one
# (also below the top) instead of resetting the tree, which would drop the entries that let the next step repair files
# owned by another account. Links below the folder are not followed.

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

function Get-SailfoldSid {
    param([Parameter(Mandatory)][string]$Account)
    (New-Object Security.Principal.NTAccount $Account).Translate([Security.Principal.SecurityIdentifier]).Value
}

function Test-SailfoldKnownSid {
    # icacls cannot grant to a SID that no longer has an account, such as one left by a removed service.
    param([Parameter(Mandatory)][string]$Sid)
    try { $null = (New-Object Security.Principal.SecurityIdentifier $Sid).Translate([Security.Principal.NTAccount]); return $true }
    catch [Security.Principal.IdentityNotMappedException] { return $false }
}

function Get-SailfoldTrustedSids {
    # SYSTEM, Administrators, TrustedInstaller and the accounts named.
    param([string[]]$Account)
    'S-1-5-18', 'S-1-5-32-544', 'S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464'
    foreach ($name in $Account) { if ($name) { Get-SailfoldSid $name } }
}

function Test-SailfoldUntrustedWriteRight {
    # Whether an allow entry lets an account outside the trusted list change a folder or what is in it.
    param([Parameter(Mandatory)][string]$Sid, [Parameter(Mandatory)][int]$Rights, [string[]]$TrustedSid = @(Get-SailfoldTrustedSids))

    if ($Sid -in $TrustedSid) { return $false }
    # Create files and folders, write attributes, delete, delete children, change permissions or owner, and the generic write and all bits.
    return [bool]($Rights -band 0x500D0156)
}

function Get-SailfoldTreeItem {
    # Everything below a folder, hidden items included. A link is listed but not followed.
    param([Parameter(Mandatory)][string]$Path)

    $pending = New-Object Collections.Generic.Stack[string]
    $pending.Push($Path)
    while ($pending.Count) {
        foreach ($item in Get-ChildItem -LiteralPath $pending.Pop() -Force -ErrorAction Stop) {
            $item
            if ($item.PSIsContainer -and -not ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { $pending.Push($item.FullName) }
        }
    }
}

function Remove-SailfoldGrant {
    # Removes the allow entries written directly on a file or folder for the accounts given. This goes through .NET because
    # icacls /remove cannot remove a SID that no longer has an account.
    param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][string[]]$Sid)

    try {
        $item = Get-Item -LiteralPath $Path -Force -ErrorAction Stop
        $extensions = 'System.IO.FileSystemAclExtensions' -as [type]
        $security = if ($extensions) { $extensions::GetAccessControl($item, [Security.AccessControl.AccessControlSections]::Access) }
            else { $item.GetAccessControl([Security.AccessControl.AccessControlSections]::Access) }
        $denied = @($security.GetAccessRules($true, $false, [Security.Principal.SecurityIdentifier]) |
            Where-Object { $_.AccessControlType -eq 'Deny' -and $_.IdentityReference.Value -in $Sid })
        foreach ($value in $Sid) { $security.PurgeAccessRules((New-Object Security.Principal.SecurityIdentifier $value)) }
        foreach ($rule in $denied) { $security.AddAccessRule($rule) }
        if ($extensions) { $extensions::SetAccessControl($item, $security) } else { $item.SetAccessControl($security) }
    } catch {
        throw ("Could not remove other accounts' permissions on '$Path' (SIDs $($Sid -join ', ')): $($_.Exception.GetBaseException().Message) " +
            "Permissions on this path may be partly changed (never emptied). Inspect them with: icacls '$Path'. " +
            "Run the script from an elevated PowerShell as the Windows user that owns Sailfold, then run it again.")
    }
}

function Remove-SailfoldOtherGrants {
    # Removes the allow entries written directly on a file or folder for any account that is not allowed.
    param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][string[]]$AllowedSid, [switch]$Link)

    $acl = Get-Acl -LiteralPath $Path
    $rules = @($acl.GetAccessRules($true, $false, [Security.Principal.SecurityIdentifier]))
    $others = @($rules | Where-Object { $_.AccessControlType -eq 'Allow' -and $_.IdentityReference.Value -notin $AllowedSid } |
        ForEach-Object { $_.IdentityReference.Value } | Sort-Object -Unique)
    if (-not $others) { return }
    # .NET would follow a link to its target, so a link's own entries are removed with icacls /L.
    if ($Link) {
        Invoke-SailfoldIcacls -Path $Path -Purpose 'remove other accounts'' permissions' -Arguments (@('/remove:g') + @($others | ForEach-Object { "*$_" }) + '/L')
        return
    }
    # An item below the folder that stopped inheriting would be left without the wanted accounts.
    if ($acl.AreAccessRulesProtected -and -not ($rules | Where-Object { $_.IdentityReference.Value -in $AllowedSid })) {
        Invoke-SailfoldIcacls -Path $Path -Purpose 'restore inherited permissions' -Arguments @('/inheritance:e')
    }
    Remove-SailfoldGrant -Path $Path -Sid $others
}

function Assert-SailfoldTrustedOwner {
    # An owner can always rewrite a folder's permissions, so only SYSTEM, Administrators, TrustedInstaller or the Sailfold owner may own it.
    param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][string]$InteractiveAccount)

    $owner = (Get-Acl -LiteralPath $Path).GetOwner([Security.Principal.SecurityIdentifier]).Value
    if ($owner -notin @(Get-SailfoldTrustedSids $InteractiveAccount)) {
        throw ("'$Path' is owned by an account (SID $owner) that is not SYSTEM, Administrators or '$InteractiveAccount', so that account can change its permissions. " +
            "Check what is in it, then from an elevated prompt run: icacls '$Path' /setowner *S-1-5-32-544 and run this script again, or choose another folder.")
    }
}

function Assert-SailfoldTrustedTreeOwner {
    <#
    .SYNOPSIS
      Checks the owner of a folder and of everything already in it, before anything is changed.
    .PARAMETER Path
      The program folder. It must exist.
    .PARAMETER InteractiveAccount
      The Windows account that owns Sailfold.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][string]$InteractiveAccount)

    $trusted = @(Get-SailfoldTrustedSids $InteractiveAccount)
    foreach ($item in @(Get-Item -LiteralPath $Path -Force) + @(Get-SailfoldTreeItem -Path $Path)) {
        $owner = (Get-Acl -LiteralPath $item.FullName).GetOwner([Security.Principal.SecurityIdentifier]).Value
        if ($owner -notin $trusted) {
            throw ("'$($item.FullName)' is owned by an account (SID $owner) that is not SYSTEM, Administrators or '$InteractiveAccount', so that account can change it. " +
                "Check or delete the files in '$Path', then from an elevated prompt run: icacls '$Path' /setowner *S-1-5-32-544 /T and run this script again.")
        }
    }
}

function Protect-SailfoldFolderPath {
    <#
    .SYNOPSIS
      Checks who owns a folder and every folder above it, and takes away other accounts' write access to the folders above it.
    .DESCRIPTION
      Leaves the drive root and Windows' own folders (Windows, Program Files, ProgramData, Users) as they are. A parent that
      only SYSTEM, Administrators, TrustedInstaller and the owner can write to is not changed. Otherwise the owner keeps Modify,
      and the accounts that could write keep read access (Users in place of the broad groups; a removed account gets nothing).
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

    $trusted = @(Get-SailfoldTrustedSids $InteractiveAccount)
    foreach ($parent in $chain) {
        if ($parent -eq $folder.FullName) { continue }
        $rules = (Get-Acl -LiteralPath $parent).GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier])
        $open = @($rules | Where-Object { $_.AccessControlType -eq 'Allow' -and (Test-SailfoldUntrustedWriteRight -Sid $_.IdentityReference.Value -Rights ([int]$_.FileSystemRights) -TrustedSid $trusted) } |
            ForEach-Object { $_.IdentityReference.Value } | Sort-Object -Unique)
        if (-not $open) { continue }

        # Those removed keep read access: Users stand in for the broad groups. CREATOR OWNER and the other S-1-3 placeholders get nothing back.
        $broad = 'S-1-1-0', 'S-1-5-11', 'S-1-5-4', 'S-1-5-32-545', 'S-1-5-32-546'
        $readers = @(if ($open | Where-Object { $_ -in $broad }) { '*S-1-5-32-545' }) +
            @($open | Where-Object { $_ -notlike 'S-1-3-*' -and $_ -notin $broad -and (Test-SailfoldKnownSid $_) } | ForEach-Object { "*$_" })

        Invoke-SailfoldIcacls -Path $parent -Purpose 'keep the owner''s access' -Arguments @('/grant', '*S-1-5-18:(OI)(CI)F', '*S-1-5-32-544:(OI)(CI)F', "${InteractiveAccount}:(OI)(CI)M")
        Invoke-SailfoldIcacls -Path $parent -Purpose 'copy inherited permissions' -Arguments @('/inheritance:d')
        Remove-SailfoldGrant -Path $parent -Sid $open
        if ($readers) { Invoke-SailfoldIcacls -Path $parent -Purpose 'keep read access' -Arguments (@('/grant') + @($readers | ForEach-Object { "${_}:(OI)(CI)RX" })) }
        Write-SailfoldWarning "Accounts other than SYSTEM, Administrators and '$InteractiveAccount' can no longer change '$parent' or the folders in it that inherit its permissions, because a Sailfold folder is inside it. Removed write access of: $($open -join ', ')."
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

    if ($fullPath.TrimEnd('\') -eq [IO.Path]::GetPathRoot($fullPath).TrimEnd('\')) {
        throw "'$fullPath' is a drive root, and restricting it would take away access to the whole drive. Choose a folder on the drive instead."
    }

    $rules = @('*S-1-5-18:(OI)(CI)F', '*S-1-5-32-544:(OI)(CI)F')
    if ($InteractiveAccount) { $rules += "${InteractiveAccount}:(OI)(CI)$InteractiveAccess" }
    if ($ServiceAccount) { $rules += "${ServiceAccount}:(OI)(CI)$ServiceAccess" }

    Invoke-SailfoldIcacls -Path $fullPath -Purpose 'set the allowed permissions' -Arguments (@('/grant:r') + $rules)
    Invoke-SailfoldIcacls -Path $fullPath -Purpose 'disable inherited permissions' -Arguments @('/inheritance:r')
    # Every other account's entries go, on the folder and on anything below it that has its own.
    $allowed = @('S-1-5-18', 'S-1-5-32-544') + @(foreach ($name in $InteractiveAccount, $ServiceAccount) { if ($name) { Get-SailfoldSid $name } })
    Remove-SailfoldOtherGrants -Path $fullPath -AllowedSid $allowed
    foreach ($item in Get-SailfoldTreeItem -Path $fullPath) {
        Remove-SailfoldOtherGrants -Path $item.FullName -AllowedSid $allowed -Link:([bool]($item.Attributes -band [IO.FileAttributes]::ReparsePoint))
    }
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
    Remove-SailfoldOtherGrants -Path $fullPath -AllowedSid @('S-1-5-18', 'S-1-5-32-544', (Get-SailfoldSid $InteractiveAccount))
}
