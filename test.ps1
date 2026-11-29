param([switch]$Driver, [switch]$HighRefresh)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
New-Item -ItemType Directory -Path .research -Force | Out-Null
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe /platform:x64 /out:.research\Tests.exe /reference:System.Web.Extensions.dll Native.cs Amd.cs AmdScaling.cs Nvidia.cs ScalingService.cs DisplayLayout.cs Storage.cs ResolutionTrial.cs Tests.cs
if ($LASTEXITCODE -ne 0) { throw 'Falha ao compilar os testes.' }
if ($HighRefresh) { & .\.research\Tests.exe --driver-high } elseif ($Driver) { & .\.research\Tests.exe --driver } else { & .\.research\Tests.exe }
if ($LASTEXITCODE -ne 0) { throw 'Falha nos testes.' }
