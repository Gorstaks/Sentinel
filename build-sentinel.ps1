# build-sentinel.ps1 - compile Sentinel (script shield + NanoAV) with csc.exe
# C# 5, .NET Framework 4.8 runtime, x64. Produces bin\Sentinel.exe
$ErrorActionPreference = 'Stop'
$root   = Split-Path -Parent $MyInvocation.MyCommand.Definition
$srcDir = Join-Path $root 'src'
$binDir = Join-Path $root 'bin'
New-Item -ItemType Directory -Path $binDir -Force | Out-Null

$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) { throw "csc.exe (64-bit, .NET Framework 4) not found" }
$fwDir = Split-Path $csc -Parent

$refs = @(
    'System.dll', 'System.Core.dll', 'System.Management.dll', 'System.Security.dll',
    'System.ServiceProcess.dll', 'System.Net.Http.dll', 'System.Windows.Forms.dll', 'System.Drawing.dll'
) | ForEach-Object { "/reference:`"$(Join-Path $fwDir $_)`"" }

$sources = Get-ChildItem -Path $srcDir -Filter *.cs -Recurse | ForEach-Object { "`"$($_.FullName)`"" }

# Two types define Main (the Sentinel entry in src\Shield\Program.cs and NanoAV's original installer); /main picks the former.
$args = @(
    '/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/debug-', '/langversion:5', '/warn:0',
    '/main:ScriptKiddieShield.Program',
    "/win32manifest:`"$srcDir\app.manifest`"",
    "/out:`"$binDir\Sentinel.exe`""
) + $refs + $sources

& $csc @args
if ($LASTEXITCODE -ne 0) { throw "Compilation failed (exit $LASTEXITCODE)" }
$size = [math]::Round((Get-Item "$binDir\Sentinel.exe").Length / 1KB, 1)
Write-Host "Built $binDir\Sentinel.exe ($size KB)" -ForegroundColor Green
