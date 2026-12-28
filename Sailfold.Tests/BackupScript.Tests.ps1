# Runs the whole backup script with stand-ins for pg_dump, pg_restore and rclone. The stand-ins are shell
# scripts, so it runs on Linux only.
$ErrorActionPreference = 'Stop'
$scripts = (Resolve-Path (Join-Path $PSScriptRoot '../scripts')).Path

function Assert-True($Condition, [string]$Message) { if (-not $Condition) { throw "Assertion failed: $Message" } }

if (-not $IsLinux) {
    Write-Output 'Backup script checks skipped: they need Linux. CI runs them.'
    exit 0
}

$temp = Join-Path ([IO.Path]::GetTempPath()) ('ge-backup-' + [guid]::NewGuid().ToString('N'))
$savedPassword = $env:PGPASSWORD
$savedPath = $env:PATH
$savedMonthlyExit = $env:STUB_MONTHLY_EXIT
$savedRemoteType = $env:STUB_REMOTE_TYPE
try {
    $bin = Join-Path $temp 'bin'
    New-Item -ItemType Directory -Force $bin | Out-Null
    $calls = Join-Path $temp 'rclone.calls'
    $stubs = @{
        'pg_dump'    = 'for last; do :; done; echo synthetic > "$last"'
        'pg_restore' = 'exit 0'
        'rclone'     = "if [ `"`$1`" = listremotes ]; then echo `"synthetic: `${STUB_REMOTE_TYPE:-crypt}`"; elif [ `"`$1`" = about ]; then echo '{`"free`":100000000000}'; else echo `"`$*`" >> '$calls'; case `"`$*`" in `"copy `"*db-monthly*) exit `${STUB_MONTHLY_EXIT:-0};; esac; fi"
    }
    foreach ($name in $stubs.Keys) {
        $path = Join-Path $bin $name
        Set-Content -LiteralPath $path -Value "#!/bin/sh`n$($stubs[$name])"
        & chmod +x $path
    }
    $env:PATH = "$bin$([IO.Path]::PathSeparator)$savedPath"
    $env:PGPASSWORD = 'synthetic-backup-password'
    $attachments = Join-Path $temp 'attachments'
    New-Item -ItemType Directory -Force (Join-Path $attachments 'photos') | Out-Null
    New-Item -ItemType Directory -Force (Join-Path $attachments 'videos') | Out-Null
    Set-Content -LiteralPath (Join-Path $attachments 'videos/synthetic.bin') -Value 'synthetic'
    $documents = Join-Path $temp 'documents'
    New-Item -ItemType Directory -Force $documents | Out-Null
    function Invoke-Backup([string[]]$Extra) {
        Remove-Item -LiteralPath $calls -Force -ErrorAction SilentlyContinue
        $text = & pwsh -NoProfile -File (Join-Path $scripts 'backup-sailfold.ps1') -Remote 'synthetic:backups' -PgBin $bin `
            -LocalDir (Join-Path $temp 'dumps') -LogDir (Join-Path $temp 'logs') -DocumentRoot $documents -AttachmentRoot $attachments @Extra 2>&1 | Out-String
        [pscustomobject]@{ Code = $LASTEXITCODE; Text = $text; Calls = "$(Get-Content -LiteralPath $calls -Raw -ErrorAction SilentlyContinue)" }
    }

    $good = Invoke-Backup
    Assert-True ($good.Code -eq 0 -and $good.Text -like '*Off-site OK*') "a good run: $($good.Text)"
    Assert-True ($good.Calls -match 'synthetic:backups/db ' -and $good.Calls -match 'synthetic:backups/attachments/videos ') "uploads: $($good.Calls)"
    Assert-True ($good.Calls -match 'copy \S+\.dump synthetic:backups/db-monthly ' -and $good.Text -like '*Monthly copy kept*') "the monthly copy: $($good.Calls)"

    Assert-True ($good.Calls -match 'synthetic:backups/documents ') "the documents are uploaded: $($good.Calls)"

    $env:STUB_REMOTE_TYPE = 'drive'
    $plain = Invoke-Backup
    $env:STUB_REMOTE_TYPE = $savedRemoteType
    Assert-True ($plain.Code -eq 1 -and $plain.Text -like "*FAILED:*not 'crypt'*" -and $plain.Calls -eq '') "nothing goes to a remote that does not encrypt: $($plain.Text) $($plain.Calls)"

    $presentDocuments = $documents
    $documents = Join-Path $temp 'none'
    $noDocuments = Invoke-Backup
    $documents = $presentDocuments
    Assert-True ($noDocuments.Code -eq 1 -and $noDocuments.Text -like '*FAILED: No documents were copied*-DocumentRoot*' -and $noDocuments.Text -notlike '*Off-site OK*') "a missing document folder fails the run: $($noDocuments.Text)"
    Assert-True ($noDocuments.Calls -match 'synthetic:backups/db ' -and $noDocuments.Calls -match 'synthetic:backups/attachments/videos ') "everything else is still copied: $($noDocuments.Calls)"

    $env:STUB_MONTHLY_EXIT = '1'
    $failed = Invoke-Backup
    $env:STUB_MONTHLY_EXIT = $savedMonthlyExit
    Assert-True ($failed.Code -eq 1 -and $failed.Text -like '*FAILED:*monthly copy*' -and $failed.Text -notlike '*Off-site OK*') "a failed monthly upload fails the run: $($failed.Text)"
    Assert-True ($failed.Calls -notmatch 'delete synthetic:backups/db-monthly') "nothing monthly is pruned after a failed upload: $($failed.Calls)"

    # The default attachment folder is on D:, which a host may not have (no Linux host does).
    $attachments = 'Q:\Sailfold\attachments'
    $noDrive = Invoke-Backup
    Assert-True ($noDrive.Code -eq 0 -and $noDrive.Text -like '*Off-site OK*') "a missing attachment drive does not fail the run: $($noDrive.Text)"
    Assert-True ($noDrive.Text -like '*WARNING: no attached photos folder at*-AttachmentRoot*') "the missing photos folder is reported: $($noDrive.Text)"
    Assert-True ($noDrive.Calls -match 'delete synthetic:backups/db ') "old dumps are still pruned: $($noDrive.Calls)"
    Assert-True ($noDrive.Calls -notmatch 'synthetic:backups/attachments') "nothing is copied from a missing drive: $($noDrive.Calls)"
    Write-Output 'Backup script checks passed.'
} finally {
    $env:PGPASSWORD = $savedPassword
    $env:PATH = $savedPath
    $env:STUB_MONTHLY_EXIT = $savedMonthlyExit
    $env:STUB_REMOTE_TYPE = $savedRemoteType
    Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
}
exit 0
