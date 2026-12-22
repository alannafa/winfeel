<#
  Builds WinFeelRecorder.exe with the C# compiler that comes with Windows (no SDK, no admin).
  One file, AnyCPU: it runs natively on x64 and on ARM64 Windows.

    powershell -ExecutionPolicy Bypass -File build.ps1            build, then run the self-test
    powershell -ExecutionPolicy Bypass -File build.ps1 -NoTest    build only

  Output: bin\WinFeelRecorder.exe
#>
[CmdletBinding()]
param([switch]$NoTest)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src  = @(Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object FullName)
$bin  = Join-Path $root 'bin'

$csc = @(
  "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
  "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $csc) { throw "No C# compiler found under $env:WINDIR\Microsoft.NET. Turn on .NET Framework 4.x in Windows Features." }

New-Item -ItemType Directory -Force $bin | Out-Null
$out = Join-Path $bin 'WinFeelRecorder.exe'
$tmp = Join-Path $bin 'WinFeelRecorder.new.exe'

& $csc /nologo /target:winexe /platform:anycpu /optimize+ /warn:4 /out:$tmp `
  "/win32manifest:$(Join-Path $root 'app.manifest')" `
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll $src
if ($LASTEXITCODE -ne 0) { Remove-Item $tmp -ErrorAction SilentlyContinue; throw "Build failed." }

if (-not $NoTest) {
  # A winexe has no console of its own, so its output goes to a file here and is shown afterwards.
  $log = Join-Path $bin 'selftest.txt'
  $p = Start-Process -FilePath $tmp -ArgumentList '--selftest' -Wait -PassThru -WindowStyle Hidden -RedirectStandardOutput $log
  Get-Content $log | ForEach-Object { Write-Host $_ }
  if ($p.ExitCode -ne 0) { Remove-Item $tmp; throw "Self-test failed; bin\WinFeelRecorder.exe is unchanged." }
}
Move-Item -Force $tmp $out
Write-Host "Built $out"
