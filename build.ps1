$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
$compiler = "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $compiler /nologo /codepage:65001 /target:winexe /optimize+ /out:MonitorBrightness-Reconnect.exe Hardware.cs Tray.cs Panel.cs
if ($LASTEXITCODE) { throw "Build failed" }
