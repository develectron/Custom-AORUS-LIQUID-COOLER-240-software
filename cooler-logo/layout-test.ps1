# Shows layouts 1, 2 and 3 (or one of them, with -Layout 3) on the cooler with a white filter, waiting for Enter after each. No upload, and nothing is
# saved: only the temperature (E0) and layout (E4) messages are sent, never the commit (B6).
param([ValidateSet(1,2,3)][int[]]$Layout = @(1, 2, 3))
$ErrorActionPreference = 'Stop'
$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole('Administrators')
if (-not $admin) { throw 'Run this in an administrator terminal.' }
Add-Type -TypeDefinition @'
using System; using System.Runtime.InteropServices; using Microsoft.Win32.SafeHandles;
public static class L {
  [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] public static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr sec, uint c, uint f, IntPtr t);
  [DllImport("hid.dll", SetLastError=true)] public static extern bool HidD_SetFeature(SafeFileHandle h, byte[] b, int len);
}
'@
$id = @(Get-PnpDevice -PresentOnly | Where-Object InstanceId -like 'HID\VID_1044&PID_7A46&MI_01*')
if ($id.Count -ne 1) { "expected 1 cooler, found $($id.Count)"; exit 1 }
$path = '\\?\' + ($id[0].InstanceId -replace '\\', '#') + '#{4d1e55b2-f16f-11cf-88cb-001111000030}'
$h = [L]::CreateFile($path, [uint32]3221225472, 3, [IntPtr]::Zero, 3, 0, [IntPtr]::Zero)
if ($h.IsInvalid) { "open failed $([Runtime.InteropServices.Marshal]::GetLastWin32Error())"; exit 1 }
$task = Get-ScheduledTask -TaskName 'AORUS Cooler Temperature'
$task | Stop-ScheduledTask
Start-Sleep 1
try {
    foreach ($mode in $Layout) {
        # Fixed 60 degrees, on the safe side in case the cooler uses it for its fans.
        [byte[]]$temp = 0x00, 0xE0, 0x01, 60, 12, 4, 5, 24, 0
        [byte[]]$look = 0x00, 0xE4, $mode, 0, 0, 0xFF, 0xFF, 0xFF, 0xFF
        $a = [L]::HidD_SetFeature($h, $temp, 9); Start-Sleep -Milliseconds 200
        $b = [L]::HidD_SetFeature($h, $look, 9); Start-Sleep -Milliseconds 200
        $c = [L]::HidD_SetFeature($h, $temp, 9)
        "Layout $mode sent (accepted: $($a -and $b -and $c))"
        Read-Host "Wait 5 seconds, take a photo of layout $mode, then press Enter" | Out-Null
    }
} finally { $h.Close(); $task | Start-ScheduledTask }
'Done. The normal temperature display is back.'
