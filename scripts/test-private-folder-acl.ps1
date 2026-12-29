# Self-test for set-private-folder-acl.ps1. Needs no elevation; works in a temporary folder and cleans up after itself.
# Run: powershell -NoProfile -File scripts\test-private-folder-acl.ps1   (and again with pwsh)
param([string]$Helper = (Join-Path $PSScriptRoot 'set-private-folder-acl.ps1'), [string]$Base = $env:TEMP)

. (Join-Path $PSScriptRoot 'sailfold-console.ps1')
$ErrorActionPreference = 'Stop'
. $Helper
$meSid = [Security.Principal.WindowsIdentity]::GetCurrent().User
$me = [Security.Principal.WindowsIdentity]::GetCurrent().Name
$sys = New-Object Security.Principal.SecurityIdentifier 'S-1-5-18'
$adm = New-Object Security.Principal.SecurityIdentifier 'S-1-5-32-544'
$broad = 'S-1-1-0','S-1-5-11','S-1-5-32-545'
$root = Join-Path $Base ("t" + [guid]::NewGuid().ToString('N').Substring(0,6))
New-Item -ItemType Directory -Force (Join-Path $root 'sub') | Out-Null
Set-Content (Join-Path $root 'a.txt') 'x'; Set-Content (Join-Path $root 'sub\b.txt') 'y'
icacls $root /grant '*S-1-5-11:(OI)(CI)M' | Out-Null                       # broad, inherited by children
icacls (Join-Path $root 'sub\b.txt') /grant '*S-1-5-32-545:R' | Out-Null    # stale explicit broad grant on a child
$bad = $false
function Fail($m) { Write-SailfoldHost "FAIL: $m" -Depth 1; $script:bad = $true }
function Sids($p) { (Get-Acl -LiteralPath $p).Access | ForEach-Object { $_.IdentityReference.Translate([Security.Principal.SecurityIdentifier]).Value } | Sort-Object -Unique }
function Check($p, $label) {
    $s = Sids $p
    if (-not $s) { Fail "$label has an EMPTY permission list" ; return }
    foreach ($b in $broad) { if ($s -contains $b) { Fail "$label still grants $b" } }
    foreach ($need in $sys.Value, $adm.Value, $meSid.Value) { if ($s -notcontains $need) { Fail "$label is missing $need" } }
}
function Snap($p) { (icacls $p) -join "`n" }
Set-SailfoldPrivateFolderAcl -Path $root -InteractiveAccount $me -InteractiveAccess M
Check $root 'root'; Check (Join-Path $root 'a.txt') 'a.txt'; Check (Join-Path $root 'sub') 'sub'; Check (Join-Path $root 'sub\b.txt') 'sub\b.txt'
Write-SailfoldHost "applied (real entries checked): ok=$(-not $bad)"
$before = Snap $root; Set-SailfoldPrivateFolderAcl -Path $root -InteractiveAccount $me -InteractiveAccess M
if ((Snap $root) -ne $before) { Fail 'second run changed the root ACL' } else { Write-SailfoldHost 'idempotent: ok' }
Set-Content (Join-Path $root 'new.txt') 'z'; Check (Join-Path $root 'new.txt') 'new.txt (created after)'
# a subfolder restricted further, like the documents Pending folder
Set-SailfoldPrivateFolderAcl -Path (Join-Path $root 'sub') -InteractiveAccount $me -InteractiveAccess R
Check (Join-Path $root 'sub') 'sub (second call)'; Check (Join-Path $root 'sub\b.txt') 'sub\b.txt (second call)'
# failure: an unresolvable account must change nothing and explain itself
$before = Snap $root; $beforeFile = Snap (Join-Path $root 'a.txt')
try { Set-SailfoldPrivateFolderAcl -Path $root -InteractiveAccount $me -ServiceAccount 'NT SERVICE\NoSuchSvcXyz' -ServiceAccess R; Fail 'bad account did not throw' }
catch { $m = $_.Exception.Message; Write-SailfoldHost ("threw (first 330 chars): " + $m.Substring(0, [Math]::Min(330, $m.Length))); if ($m -notmatch '1332' -or $m -notmatch 'icacls') { Fail 'error lacks the exit code or command' } }
if ((Snap $root) -ne $before -or (Snap (Join-Path $root 'a.txt')) -ne $beforeFile) { Fail 'failed call changed permissions' } else { Write-SailfoldHost 'failed call left permissions untouched: ok' }
try { Set-SailfoldPrivateFolderAcl -Path (Join-Path $root 'nope') -InteractiveAccount $me; Fail 'missing folder did not throw' } catch { Write-SailfoldHost ("missing folder: ok (" + $_.Exception.Message.Length + " chars)") }
$f = Join-Path $root 'log.txt'; Set-Content $f 'l'
Set-SailfoldPrivateFileAcl -Path $f -InteractiveAccount $me -InteractiveAccess M; Check $f 'file helper'
# a parent that a broad group can write to is closed to it, keeping the owner's access and read access for Users
$parent = Join-Path $root 'parent'; $leaf = Join-Path $parent 'mid\leaf'
New-Item -ItemType Directory -Force $leaf | Out-Null
icacls $parent /grant '*S-1-5-11:(OI)(CI)M' | Out-Null
function OpenTo($p) { @((Get-Acl -LiteralPath $p).GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier]) | Where-Object { $_.AccessControlType -eq 'Allow' -and (Test-SailfoldBroadWriteRight -Sid $_.IdentityReference.Value -Rights ([int]$_.FileSystemRights)) }).Count }
Protect-SailfoldFolderPath -Path $leaf -InteractiveAccount $me 3>$null
foreach ($p in $parent, (Join-Path $parent 'mid'), $leaf) { if (OpenTo $p) { Fail "$p is still writable by a broad group" }; if ((Sids $p) -notcontains $meSid.Value) { Fail "$p lost the owner" } }
if ((Sids $parent) -notcontains 'S-1-5-32-545') { Fail 'Users lost read access to the parent' }
$before = Snap $parent; Protect-SailfoldFolderPath -Path $leaf -InteractiveAccount $me 3>$null
if ((Snap $parent) -ne $before) { Fail 'second run changed the parent ACL' } else { Write-SailfoldHost 'parent folders: checked' }
# a folder owned by someone else is refused
try { Assert-SailfoldTrustedOwner -Path $env:SystemRoot -InteractiveAccount $me } catch { Fail "TrustedInstaller ownership refused: $($_.Exception.Message)" }
function Get-Acl { $acl = New-Object Security.AccessControl.DirectorySecurity; $acl.SetOwner((New-Object Security.Principal.SecurityIdentifier 'S-1-5-21-1-2-3-1001')); $acl }
try { Protect-SailfoldFolderPath -Path $leaf -InteractiveAccount $me; Fail 'a folder owned by another account was accepted' }
catch { if ($_.Exception.Message -notmatch 'owned by' -or $_.Exception.Message -notmatch 'setowner') { Fail 'owner error lacks the cause or next step' } else { Write-SailfoldHost 'foreign owner refused: ok' } }
Remove-Item Function:Get-Acl
icacls $root /reset /T /C | Out-Null; Remove-Item -Recurse -Force $root
Write-SailfoldHost ("RESULT " + $(if ($bad) { 'FAILED' } else { 'PASSED' }) + " under PS " + $PSVersionTable.PSVersion)
if ($bad) { exit 1 }
