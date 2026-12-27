$ErrorActionPreference = 'Stop'
$scripts = Join-Path $PSScriptRoot '../scripts'
. (Join-Path $scripts 'gateway-document-acl.ps1')

# Records the grants instead of calling icacls, so this runs on every platform.
$grants = @{}
function Set-SailfoldPrivateFolderAcl {
    param([string]$Path, [string]$InteractiveAccount, [string]$InteractiveAccess, [string]$ServiceAccount, [string]$ServiceAccess)
    $grants[(Split-Path -Leaf $Path)] = $ServiceAccess
}

$root = Join-Path ([IO.Path]::GetTempPath()) ('ge-acl-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $root | Out-Null
try {
    # A host with no health portal configured.
    Set-GatewayDocumentFolderAcl -DocumentRoot $root -InteractiveAccount 'SYNTHETIC\owner' -ServiceAccount 'SYNTHETIC\service'

    # delete_health_data (ADR-0011) removes files from these folders, portal or not.
    foreach ($sub in 'health', 'Pending', 'Processed') {
        if ($grants[$sub] -ne 'M') { throw "The gateway service account needs Modify on '$sub' so Health data deletion can remove files; it was granted '$($grants[$sub])' (empty means inherited from the document root)." }
        if (-not (Test-Path (Join-Path $root $sub))) { throw "'$sub' was not created, so a later import would inherit the document root's read-only grant." }
    }
    if ($grants['recordings'] -ne 'M') { throw "Expected Modify on 'recordings', got '$($grants['recordings'])'." }
    $rootGrant = $grants[(Split-Path -Leaf $root)]
    if ($rootGrant -ne 'R') { throw "The document root must stay read-only for the service, got '$rootGrant'." }

    # Attached photos: the gateway adds and removes them.
    $attachments = Join-Path $root 'attachments'
    Set-GatewayAttachmentFolderAcl -AttachmentRoot $attachments -InteractiveAccount 'SYNTHETIC\owner' -ServiceAccount 'SYNTHETIC\service'
    if ($grants['attachments'] -ne 'M') { throw "The gateway service account needs Modify on the attachment folder, got '$($grants['attachments'])'." }
    if (-not (Test-Path (Join-Path $attachments 'photos'))) { throw "The attachment folder's 'photos' folder was not created." }
} finally {
    Remove-Item -LiteralPath $root -Recurse -Force
}

$installer = Get-Content -Raw (Join-Path $scripts 'install-gateway-service.ps1')
if ($installer -notmatch '(?m)^Set-GatewayDocumentFolderAcl ') { throw 'install-gateway-service.ps1 no longer calls Set-GatewayDocumentFolderAcl.' }
Write-Host 'Gateway document folder access: passed'
