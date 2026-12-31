# Installs CoolerTemp and starts it with Windows. Run as administrator.
# .\install.ps1                          CPU 10 s, GPU 10 s
# .\install.ps1 -CpuSeconds 20 -GpuSeconds 0
# .\install.ps1 -Ring                     blue ring for CPU, red for GPU
# .\install.ps1 -Layouts                  full-colour CPU and GPU screens (upload them first with logo.ps1)
# .\install.ps1 -Uninstall
param([int]$CpuSeconds = 10, [int]$GpuSeconds = 10, [switch]$Ring, [switch]$Layouts, [switch]$Uninstall)
$ErrorActionPreference = 'Stop'
$task = 'AORUS Cooler Temperature'
# Program Files, because this runs with administrator rights and must not be replaceable by normal programs.
$target = Join-Path $env:ProgramFiles 'CoolerTemp'
$me = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $me.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { Write-Host 'Run this as administrator.' -ForegroundColor Red; exit 1 }

if (Get-ScheduledTask -TaskName $task -ErrorAction SilentlyContinue) {
    Stop-ScheduledTask -TaskName $task
    Unregister-ScheduledTask -TaskName $task -Confirm:$false
    Start-Sleep 2
}
if ($Uninstall) {
    if (Test-Path "$target\CoolerTemp.exe") { Remove-Item $target -Recurse -Force }
    Write-Host 'Removed.'; exit 0
}

New-Item -ItemType Directory -Force "$target\lib" | Out-Null
Copy-Item "$PSScriptRoot\CoolerTemp.exe" $target -Force
Copy-Item "$PSScriptRoot\lib\*.dll" "$target\lib" -Force

$check = Start-Process "$target\CoolerTemp.exe" -ArgumentList '--sensor' -Wait -PassThru
Get-Content "$target\CoolerTemp.log" -Tail 1
if ($check.ExitCode -ne 0) { Write-Host 'CPU temperature not readable, so nothing was set to start.' -ForegroundColor Red; exit 1 }

$action = New-ScheduledTaskAction -Execute "$target\CoolerTemp.exe" -Argument "--cpu $CpuSeconds --gpu $GpuSeconds --ring $(if ($Layouts) { 2 } else { [int][bool]$Ring })"
$user = [Security.Principal.WindowsIdentity]::GetCurrent().Name
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $user
$principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Highest
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -RestartCount 10 -RestartInterval (New-TimeSpan -Minutes 1)
Register-ScheduledTask -TaskName $task -Action $action -Trigger $trigger -Principal $principal -Settings $settings | Out-Null
Start-ScheduledTask -TaskName $task
Start-Sleep 6
Get-Content "$target\CoolerTemp.log" -Tail 2
Write-Host "Task state: $((Get-ScheduledTask -TaskName $task).State)"
