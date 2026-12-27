# Sets the document store permissions for the installed gateway. Needs set-private-folder-acl.ps1 dot-sourced first.

. (Join-Path $PSScriptRoot 'sailfold-console.ps1')

function Set-GatewayDocumentFolderAcl {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$DocumentRoot,
        [Parameter(Mandatory)][string]$InteractiveAccount,
        [Parameter(Mandatory)][string]$ServiceAccount
    )

    if (-not (Test-Path $DocumentRoot)) { return }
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

# Attached photos (ADR-0012). The gateway adds and removes them; the owner's backup task reads them.
function Set-GatewayAttachmentFolderAcl {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$AttachmentRoot,
        [Parameter(Mandatory)][string]$InteractiveAccount,
        [Parameter(Mandatory)][string]$ServiceAccount
    )

    $drive = Split-Path -Qualifier $AttachmentRoot -ErrorAction SilentlyContinue
    if ($drive -and -not (Test-Path "$drive\")) {
        Write-SailfoldWarning "Attached photos are off: drive $drive of the attachment folder '$AttachmentRoot' does not exist. Re-run with -AttachmentRoot set to a folder on a drive this computer has."
        return
    }
    New-Item -ItemType Directory -Force (Join-Path $AttachmentRoot 'photos') | Out-Null
    Set-SailfoldPrivateFolderAcl -Path $AttachmentRoot -InteractiveAccount $InteractiveAccount -InteractiveAccess M -ServiceAccount $ServiceAccount -ServiceAccess M
}
