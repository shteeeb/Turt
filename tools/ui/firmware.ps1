<#
.SYNOPSIS
Checks the Firmware page on the published app in pretend mode: the
transmitter's edits alone are offered, one applied reads as installed, stays
so with the headset off, and comes off again; a write that is lost is put
back; Apply is refused while Swarm II runs; and a Swarm II recovery is seen.

.DESCRIPTION
Run through run.ps1. The writer is the pretend one, which writes the pretend
transmitter's flash. Nothing real is written. Pictures in dark, light and high
contrast are saved for a person to look over.

.PARAMETER Parts
A: apply and remove. B: a lost write, in light. C: Swarm II, in high contrast.
#>
param([string]$Parts = 'ABC')

. "$PSScriptRoot\Ui.ps1"

$light = 'Transmitter: Dark when disconnected'
$apply = 'Apply transmitter edits'
$remove = 'Remove transmitter edits'
$done = 'Done. The transmitter is ready to use.'
$plug = "Unplug the transmitter's USB cable, then plug it back in."
$putBack = "Turt couldn't confirm the change, so it put back what was there. Try again once the transmitter is back."
$swarm = 'Swarm II could interrupt the change. Quit it, then try again.'

function Find-Tick([string]$Name) { Find-Anywhere $Name ([System.Windows.Automation.ControlType]::CheckBox) }
function Get-StateCount([string]$State) { @(Get-Texts | Where-Object { $_ -eq $State }).Count }
function Test-States([int]$On, [int]$Off) { (Get-StateCount 'Installed') -eq $On -and (Get-StateCount 'Not installed') -eq $Off }

# Presses a card's button, then the button that confirms it in the dialog.
function Confirm-Press([string]$ButtonName, [string]$DialogButton) {
    Press (Find-Anywhere $ButtonName)
    Check (Wait-Until { $null -ne (Find-Anywhere $DialogButton) } 8) "$ButtonName asks first"
    Press (Find-Anywhere $DialogButton)
}
function Close-Run {
    Press (Find-Id 'TakeoverCloseButton')
    Wait-Until { -not (Test-Present (Find-Id 'TakeoverCloseButton')) } 6 | Out-Null
}
function Save-Picture([string]$Name) { Save-Shot $Name -Whole | ForEach-Object { $_.Dispose() } }

if ($Parts -match 'A') {
    Section 'the dark edit is applied, stays on with the headset off, and comes off'
    Start-NeapPretend -Page firmware -Flags @()
    try {
        Check (Wait-Until { Test-States 0 2 } 15) "the transmitter's two edits read as not installed"
        Check ($null -eq (Find-Anywhere 'Apply headset edits')) 'no edit to the headset itself is offered'
        Save-Picture 'firmware-before'
        Press (Find-Tick $light)
        Confirm-Press $apply 'Apply'
        Check (Wait-Until { Find-Text $plug } 10) 'the run asks for the transmitter to be plugged in again'
        Check (-not (Test-Present (Find-Id 'TakeoverCloseButton'))) 'while it waits, it offers no Close'
        Save-Picture 'firmware-plug'
        Check (Wait-Until { Find-Text $done } 60) 'applying ends done'
        Close-Run
        Check (Wait-Until { Test-States 1 1 } 10) 'the edit reads as installed'
        Save-Picture 'firmware-installed'

        Send-Pretend 'off' | Out-Null
        Check (Wait-Until { (Get-Texts) -notcontains 'Headset connected' } 30) 'the headset switches off'
        Check (Test-States 1 1) 'the edit still reads as installed'
        Confirm-Press $remove 'Remove edits'
        Check (Wait-Until { Find-Text $done } 60) 'with the headset off, removing ends done'
        Close-Run
        Check (Wait-Until { Test-States 0 2 } 10) 'both edits read as not installed'
    }
    finally { Stop-NeapPretend }
}

if ($Parts -match 'B') {
    Section 'a write that is lost is put back (light)'
    Start-NeapPretend -Page firmware -Theme light -Flags @('--firmware-reverts')
    try {
        Check (Wait-Until { Test-States 0 2 } 15) 'both edits start as not installed'
        Press (Find-Tick $light)
        Confirm-Press $apply 'Apply'
        Check (Wait-Until { Find-Text $putBack } 60) 'the run says what was there is back'
        Save-Picture 'firmware-put-back-light'
        Close-Run
        Check (Wait-Until { Test-States 0 2 } 10) 'both edits read as not installed'
        Save-Picture 'firmware-light'
    }
    finally { Stop-NeapPretend }
}

if ($Parts -match 'C') {
    Section 'Swarm II running stops Apply, and its recovery is seen (high contrast)'
    Start-NeapPretend -Page firmware -Flags @('--highcontrast')
    try {
        Check (Wait-Until { Test-States 0 2 } 15) 'both edits start as not installed'
        Send-Pretend 'start Turtle Beach Swarm II' | Out-Null
        Press (Find-Tick $light)
        Press (Find-Anywhere $apply)
        Check (Wait-Until { Find-Text $swarm } 8) 'Apply says to quit Swarm II'
        Press (Find-Anywhere 'OK')
        Check (Wait-Until { -not (Find-Text $swarm) } 6) 'OK closes it'
        Check (-not (Find-Text $plug)) 'and no run started'
        Send-Pretend 'stop Turtle Beach Swarm II' | Out-Null
        Confirm-Press $apply 'Apply'
        Check (Wait-Until { Find-Text $done } 60) 'with Swarm II closed, applying ends done'
        Save-Picture 'firmware-done-highcontrast'
        Close-Run
        Check (Wait-Until { Test-States 1 1 } 10) 'the edit reads as installed'
        Save-Picture 'firmware-highcontrast'
        Send-Pretend 'off' | Out-Null
        Check (Wait-Until { (Get-Texts) -notcontains 'Headset connected' } 30) 'the headset switches off'
        Send-Pretend 'recover' | Out-Null
        Send-Pretend 'on' | Out-Null
        Check (Wait-Until { Test-States 0 2 } 30) 'after a recovery, both read as not installed once the headset connects'
    }
    finally { Stop-NeapPretend }
}

Write-Host "$script:Fails failures"
exit ([int]($script:Fails -gt 0))
