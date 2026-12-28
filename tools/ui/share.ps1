<#
.SYNOPSIS
Checks, on the published app in pretend mode, that with the dock shared and
the window closed the headset going and coming back is seen within seconds.

.DESCRIPTION
Run through run.ps1. The times are read from the practice run's own log, from
the moment the pretend headset switches to the moment Turt says so. The
headset is switched at different points between two checks, so that a lucky
moment does not pass for a fast one.
#>
. "$PSScriptRoot\Ui.ps1"

$folder = Join-Path $env:LOCALAPPDATA 'Neap\Pretend'
$log = Join-Path $folder 'app.log'

function Get-PretendLog {
    $stream = [IO.File]::Open($log, 'Open', 'Read', 'ReadWrite')
    try { (New-Object IO.StreamReader($stream)).ReadToEnd() -split "`r?`n" } finally { $stream.Dispose() }
}

# Switches the headset and returns how many seconds pass before the log says so.
function Measure-Switch([string]$To, [string]$Says) {
    $before = @(Get-PretendLog).Count
    $clock = [Diagnostics.Stopwatch]::StartNew()
    Send-Pretend $To | Out-Null
    $seen = Wait-Until { @(Get-PretendLog | Select-Object -Skip ($before - 1)) -match $Says } 20
    if ($seen) { [Math]::Round($clock.Elapsed.TotalSeconds, 1) } else { 99 }
}

Section 'the headset going and coming back while the dock is shared'
Remove-Item $folder -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $folder | Out-Null
Set-Content (Join-Path $folder 'app-settings.json') '{"share_dock_while_closed":true}' -Encoding ASCII
Start-NeapPretend -KeepSettings -Flags @()
try {
    Check (Wait-Until { (Get-Texts) -contains 'Headset connected' } 15) 'the headset is connected'
    Press (Find-Named 'Close')
    Check (Wait-Until { @(Get-PretendLog) -match 'lets go of the dock' } 10) 'with the window closed, the dock is let go'
    foreach ($pause in 1.5, 3, 4.2) {
        Start-Sleep -Seconds $pause
        $off = Measure-Switch 'off' 'headset: Quiet'
        Check ($off -le 3) "switched off, it is seen after $off s (3 at most)"
        Start-Sleep -Seconds $pause
        $on = Measure-Switch 'on' 'headset: Connected'
        Check ($on -le 2) "switched on, it is seen after $on s (2 at most)"
    }
    Check (-not (@(Get-PretendLog) -match 'refused a frame')) 'the pretend headset refused nothing'
}
finally { Stop-NeapPretend }

Write-Host "$script:Fails failures"
exit ([int]($script:Fails -gt 0))
