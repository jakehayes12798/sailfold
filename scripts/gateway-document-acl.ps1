# Sets the log, document and attachment folder permissions for the installed gateway. Needs set-private-folder-acl.ps1 dot-sourced first.

. (Join-Path $PSScriptRoot 'sailfold-console.ps1')

function Test-SailfoldDriveMissing {
    param([Parameter(Mandatory)][string]$Path)
    $drive = Split-Path -Qualifier $Path -ErrorAction SilentlyContinue
    [bool]($drive -and -not (Test-Path "$drive\"))
}

function Set-GatewayDocumentFolderAcl {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$DocumentRoot,
        [Parameter(Mandatory)][string]$InteractiveAccount,
        [Parameter(Mandatory)][string]$ServiceAccount
    )

    if (Test-SailfoldDriveMissing $DocumentRoot) {
        Write-SailfoldWarning "Document storage is unavailable: the drive of the document folder '$DocumentRoot' does not exist. Re-run with -DocumentRoot set to a folder on a drive this computer has."
        return
    }
    # A missing root is created below: the service cannot create it, and one made later would give it read access only.
    # The gateway changes these whether or not a health portal is configured: deleting a person's Health Lens data (ADR-0011) removes
    # stored originals from health and import copies from Pending and Processed, and a portal sign-in it finishes imports into all three.
    # Call recordings: the local Lens imports them and the gateway deletes them when asked from the phone.
    $writable = 'Pending', 'Processed', 'health', 'recordings'
    foreach ($sub in $writable) {
        New-Item -ItemType Directory -Force (Join-Path $DocumentRoot $sub) | Out-Null
    }
    Set-SailfoldPrivateFolderAcl -Path $DocumentRoot -InteractiveAccount $InteractiveAccount -InteractiveAccess M -ServiceAccount $ServiceAccount -ServiceAccess R
    foreach ($sub in $writable) {
        Set-SailfoldPrivateFolderAcl -Path (Join-Path $DocumentRoot $sub) -InteractiveAccount $InteractiveAccount -InteractiveAccess M -ServiceAccount $ServiceAccount -ServiceAccess M
    }
}

# The gateway writes only to its own folder under the log folder. The backup and Lens logs stay above it, out of its reach.
function Get-GatewayLogFolder {
    param([Parameter(Mandatory)][string]$LogDir)
    Join-Path $LogDir 'gateway'
}

function Set-GatewayLogFolderAcl {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$LogDir,
        [Parameter(Mandatory)][string]$InteractiveAccount,
        [Parameter(Mandatory)][string]$ServiceAccount
    )

    $gatewayLogs = Get-GatewayLogFolder -LogDir $LogDir
    New-Item -ItemType Directory -Force $gatewayLogs | Out-Null
    Set-SailfoldPrivateFolderAcl -Path $LogDir -InteractiveAccount $InteractiveAccount -InteractiveAccess M
    # Earlier installs granted the service the whole log folder.
    Invoke-SailfoldIcacls -Path $LogDir -Purpose 'remove the service account''s earlier access' -Arguments @('/remove:g', $ServiceAccount, '/T', '/C')
    Set-SailfoldPrivateFolderAcl -Path $gatewayLogs -InteractiveAccount $InteractiveAccount -InteractiveAccess M -ServiceAccount $ServiceAccount -ServiceAccess M
}

# Attached photos (ADR-0012). The gateway adds and removes them; the owner's backup task reads them.
function Set-GatewayAttachmentFolderAcl {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$AttachmentRoot,
        [Parameter(Mandatory)][string]$InteractiveAccount,
        [Parameter(Mandatory)][string]$ServiceAccount
    )

    if (Test-SailfoldDriveMissing $AttachmentRoot) {
        $drive = Split-Path -Qualifier $AttachmentRoot
        Write-SailfoldWarning "Attached photos are off: drive $drive of the attachment folder '$AttachmentRoot' does not exist. Re-run with -AttachmentRoot set to a folder on a drive this computer has."
        return
    }
    New-Item -ItemType Directory -Force (Join-Path $AttachmentRoot 'photos') | Out-Null
    Set-SailfoldPrivateFolderAcl -Path $AttachmentRoot -InteractiveAccount $InteractiveAccount -InteractiveAccess M -ServiceAccount $ServiceAccount -ServiceAccess M
}
