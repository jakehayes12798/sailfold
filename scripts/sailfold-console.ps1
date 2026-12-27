<#
.SYNOPSIS
  Shared helpers that show which script and function printed each message, such as
  [backup-guardianeye.ps1:120 Invoke-Dump].

.DESCRIPTION
  Dot-source this file from any script under scripts/ and write human-facing messages with these functions instead of
  Write-Host, Write-Warning, Write-Error or Write-Verbose. The file, line and function come from Get-PSCallStack, so no
  line number is ever written by hand. Sailfold.Tests/ScriptSourceTags.Tests.ps1 fails when a script skips them.

  Only messages for a person are tagged. Pipeline output (values, JSON, SQL) and native tool output are never changed.

  The tag's colour is chosen from the script and function name, so it is the same on every run. There is no colour when
  the NO_COLOR environment variable is set or standard output is redirected.

  In log files the tag starts the line, as on screen. Code that reads a log uses Read-SailfoldLogLine, which drops it.

.EXAMPLE
  . (Join-Path $PSScriptRoot 'sailfold-console.ps1')
  Write-SailfoldHost 'Dump OK' -ForegroundColor Green

.EXAMPLE
  # In a function that only prints for its caller, -Depth 1 names the caller instead.
  function Write-Step($text) { Write-SailfoldHost "==> $text" -Depth 1 }
#>

function Get-SailfoldSource {
    <#
    .SYNOPSIS
      Returns the File, Line and Function a message comes from.
    .PARAMETER Depth
      How many callers to step past, for functions that print on behalf of their caller.
    .PARAMETER ErrorRecord
      A caught error. The source is then the place that threw it, not the place that printed it.
    #>
    [CmdletBinding()]
    param([int]$Depth = 0, [Management.Automation.ErrorRecord]$ErrorRecord)

    $file = $null; $line = 0; $function = $null
    if ($ErrorRecord) {
        if ("$($ErrorRecord.ScriptStackTrace)" -match '^at (?<function>.+?), (?<file>.+?): line (?<line>\d+)') {
            $file = $Matches.file; $line = [int]$Matches.line; $function = $Matches.function
        } else {
            $file = $ErrorRecord.InvocationInfo.ScriptName; $line = $ErrorRecord.InvocationInfo.ScriptLineNumber
        }
    }
    if (-not $file -or $file -eq '<No file>') {
        $frames = @(Get-PSCallStack | Where-Object { "$($_.ScriptName)" -notlike '*sailfold-console.ps1' })
        $frame = if ($frames.Count) { $frames[[Math]::Min($Depth, $frames.Count - 1)] }
        $file = $frame.ScriptName; $line = $frame.ScriptLineNumber; $function = $frame.FunctionName
    }

    # Top-level code and script blocks have no function name of their own.
    $function = "$function" -replace '<(Begin|Process|End)>$', ''
    if ($function -like '<*') { $function = '' }
    $name = if ($file) { Split-Path -Leaf $file } else { 'interactive' }
    [pscustomobject]@{ File = $name; Line = $line; Function = $function }
}

function Format-SailfoldSourceTag($Source) {
    <#
    .SYNOPSIS
      Formats a source from Get-SailfoldSource as [file:line function].
    #>
    $suffix = if ($Source.Function) { " $($Source.Function)" }
    "[$($Source.File):$($Source.Line)$suffix]"
}

function Get-SailfoldSourceTag {
    <#
    .SYNOPSIS
      Returns the tag for the calling line, for messages written to a log file.
    .PARAMETER Depth
      How many callers to step past.
    .PARAMETER ErrorRecord
      A caught error, to tag the place that threw it.
    #>
    [CmdletBinding()]
    param([int]$Depth = 0, [Management.Automation.ErrorRecord]$ErrorRecord)

    Format-SailfoldSourceTag (Get-SailfoldSource -Depth $Depth -ErrorRecord $ErrorRecord)
}

function Add-SailfoldSourceTag {
    <#
    .SYNOPSIS
      Returns the message with the tag in front, for prompts: Read-Host (Add-SailfoldSourceTag 'Password').
    .PARAMETER Message
      The text to tag.
    .PARAMETER Depth
      How many callers to step past.
    .PARAMETER ErrorRecord
      A caught error, to tag the place that threw it.
    #>
    [CmdletBinding()]
    param([Parameter(Position = 0)][string]$Message, [int]$Depth = 0, [Management.Automation.ErrorRecord]$ErrorRecord)

    "$(Get-SailfoldSourceTag -Depth $Depth -ErrorRecord $ErrorRecord) $Message"
}

function Read-SailfoldLogLine {
    <#
    .SYNOPSIS
      Returns a log file's lines without their leading source tag. Lines that have none are returned as they are.
    .PARAMETER Path
      The log file.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path)

    # Only a script name and line number count as a tag, so a leading [timestamp] is kept.
    Get-Content -LiteralPath $Path | ForEach-Object { $_ -replace '^\[(?:[^\]\\/]+\.ps1|interactive):\d+(?: [^\]]*)?\] ', '' }
}

function Get-SailfoldSourceColor($Source) {
    <#
    .SYNOPSIS
      Picks the colour for a source: per function, or per script for top-level code. The same on every run.
    #>
    $palette = 'Cyan', 'Green', 'Yellow', 'Magenta', 'DarkCyan', 'DarkGreen', 'DarkYellow', 'Gray'
    $hash = 0
    foreach ($character in "$($Source.File)|$($Source.Function)".ToCharArray()) { $hash = ($hash * 31 + [int]$character) % 1000003 }
    $palette[$hash % $palette.Count]
}

function Test-SailfoldColor {
    <#
    .SYNOPSIS
      Returns whether colour may be used: NO_COLOR is unset or empty and standard output is not redirected.
    .PARAMETER NoColor
      The NO_COLOR value.
    .PARAMETER Redirected
      Whether standard output is redirected.
    #>
    param([string]$NoColor = $env:NO_COLOR, [bool]$Redirected = [Console]::IsOutputRedirected)

    -not $NoColor -and -not $Redirected
}

function Write-SailfoldHost {
    <#
    .SYNOPSIS
      Write-Host with a coloured source tag in front. A blank message stays blank.
    .PARAMETER Message
      The text to show.
    .PARAMETER ForegroundColor
      The colour of the message itself. Ignored when colour is off.
    .PARAMETER Depth
      How many callers to step past.
    .PARAMETER ErrorRecord
      A caught error, to tag the place that threw it.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Position = 0)][AllowEmptyString()][string]$Message,
        [string]$ForegroundColor,
        [int]$Depth = 0,
        [Management.Automation.ErrorRecord]$ErrorRecord
    )

    if ([string]::IsNullOrWhiteSpace($Message)) { Write-Host $Message; return }
    $source = Get-SailfoldSource -Depth $Depth -ErrorRecord $ErrorRecord
    $tag = Format-SailfoldSourceTag $source
    if (-not (Test-SailfoldColor)) { Write-Host "$tag $Message"; return }
    Write-Host "$tag " -ForegroundColor (Get-SailfoldSourceColor $source) -NoNewline
    $color = @{}
    if ($ForegroundColor) { $color.ForegroundColor = $ForegroundColor }
    Write-Host $Message @color
}

function Write-SailfoldWarning {
    <#
    .SYNOPSIS
      Write-Warning with the source tag. It stays on the warning stream.
    .PARAMETER Message
      The warning text.
    .PARAMETER Depth
      How many callers to step past.
    .PARAMETER ErrorRecord
      A caught error, to tag the place that threw it.
    #>
    [CmdletBinding()]
    param([Parameter(Position = 0)][string]$Message, [int]$Depth = 0, [Management.Automation.ErrorRecord]$ErrorRecord)

    Write-Warning (Add-SailfoldSourceTag $Message -Depth $Depth -ErrorRecord $ErrorRecord)
}

function Write-SailfoldError {
    <#
    .SYNOPSIS
      Write-Error with the source tag. It stays on the error stream.
    .PARAMETER Message
      The error text.
    .PARAMETER Depth
      How many callers to step past.
    .PARAMETER ErrorRecord
      A caught error, to tag the place that threw it.
    #>
    [CmdletBinding()]
    param([Parameter(Position = 0)][string]$Message, [int]$Depth = 0, [Management.Automation.ErrorRecord]$ErrorRecord)

    Write-Error (Add-SailfoldSourceTag $Message -Depth $Depth -ErrorRecord $ErrorRecord)
}

function Write-SailfoldVerbose {
    <#
    .SYNOPSIS
      Write-Verbose with the source tag. It stays on the verbose stream.
    .PARAMETER Message
      The text to show.
    .PARAMETER Depth
      How many callers to step past.
    #>
    [CmdletBinding()]
    param([Parameter(Position = 0)][string]$Message, [int]$Depth = 0)

    Write-Verbose (Add-SailfoldSourceTag $Message -Depth $Depth)
}
