$ErrorActionPreference = 'Stop'
$scripts = Join-Path $PSScriptRoot '../scripts'
. (Join-Path $scripts 'set-private-folder-acl.ps1')
. (Join-Path $scripts 'gateway-document-acl.ps1')

# Records the grants instead of calling icacls, so this runs on every platform.
$grants = @{}
function Set-SailfoldPrivateFolderAcl {
    param([string]$Path, [string]$InteractiveAccount, [string]$InteractiveAccess, [string]$ServiceAccount, [string]$ServiceAccess)
    $grants[(Split-Path -Leaf $Path)] = $ServiceAccess
}
$removals = @{}
function Invoke-SailfoldIcacls {
    param([string]$Path, [string[]]$Arguments, [string]$Purpose)
    $removals[(Split-Path -Leaf $Path)] = $Arguments -join ' '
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

    # A host where nothing has created the document folder yet: the service could not create it itself.
    $fresh = Join-Path $root 'fresh-documents'
    Set-GatewayDocumentFolderAcl -DocumentRoot $fresh -InteractiveAccount 'SYNTHETIC\owner' -ServiceAccount 'SYNTHETIC\service'
    foreach ($sub in 'Pending', 'Processed', 'health', 'recordings') {
        if (-not (Test-Path (Join-Path $fresh $sub))) { throw "A missing document root must be created with '$sub'." }
    }
    if ($grants['fresh-documents'] -ne 'R') { throw "A new document root must be granted to the service read-only, got '$($grants['fresh-documents'])'." }

    # The service writes only its own log folder; the folder above holds the backup and Lens logs.
    $logs = Join-Path $root 'logs'
    Set-GatewayLogFolderAcl -LogDir $logs -InteractiveAccount 'SYNTHETIC\owner' -ServiceAccount 'SYNTHETIC\service'
    if ($grants['logs']) { throw "The gateway service account must get nothing on the shared log folder, got '$($grants['logs'])'." }
    if ($removals['logs'] -ne '/remove:g SYNTHETIC\service /T /C') { throw "An earlier install's grant on the log folder must be removed, got '$($removals['logs'])'." }
    if ($grants['gateway'] -ne 'M') { throw "The gateway service account needs Modify on its log folder, got '$($grants['gateway'])'." }
    if (-not (Test-Path (Join-Path $logs 'gateway'))) { throw "The gateway's log folder was not created." }

    # Which entries on a parent folder count as letting other accounts change it.
    foreach ($case in @(
        @{ Sid = 'S-1-5-11'; Rights = 0x1301BF; Open = $true },      # Authenticated Users, Modify
        @{ Sid = 'S-1-5-11'; Rights = -536805376; Open = $true },    # the same as an inherit-only generic entry
        @{ Sid = 'S-1-5-32-545'; Rights = 0x4; Open = $true },       # Users, create folders
        @{ Sid = 'S-1-5-19'; Rights = 0x1301BF; Open = $true },      # LOCAL SERVICE, Modify
        @{ Sid = 'S-1-5-80-1-2-3-4-5'; Rights = 0x1301BF; Open = $true }, # a service that is not granted here
        @{ Sid = 'S-1-5-32-545'; Rights = 0x1200A9; Open = $false }, # Users, read and execute
        @{ Sid = 'S-1-5-32-544'; Rights = 0x1F01FF; Open = $false }  # Administrators, full control
    )) {
        if ((Test-SailfoldUntrustedWriteRight -Sid $case.Sid -Rights $case.Rights) -ne $case.Open) { throw "Wrong answer for $($case.Sid) with rights $($case.Rights); expected $($case.Open)." }
    }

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
if ($installer -notmatch '(?m)^Set-GatewayLogFolderAcl ') { throw 'install-gateway-service.ps1 no longer calls Set-GatewayLogFolderAcl.' }
if ($installer -notmatch 'Protect-SailfoldFolderPath ') { throw 'install-gateway-service.ps1 no longer protects the folders above the program and log folders.' }
if ($installer -notmatch '(?m)^Assert-SailfoldTrustedTreeOwner -Path \$InstallDir ') { throw 'install-gateway-service.ps1 no longer checks who owns the files in the program folder.' }
if ($installer -match 'Set-SailfoldPrivateFolderAcl -Path \$LogDir') { throw 'install-gateway-service.ps1 grants access on the shared log folder directly.' }
Write-Host 'Gateway folder access: passed'
