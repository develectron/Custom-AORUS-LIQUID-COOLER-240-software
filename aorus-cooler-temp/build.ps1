# Builds CoolerTemp.exe with the compiler that is part of Windows.
Set-Location $PSScriptRoot
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /target:winexe /optimize+ /r:lib\LibreHardwareMonitorLib.dll /out:CoolerTemp.exe CoolerTemp.cs
exit $LASTEXITCODE
