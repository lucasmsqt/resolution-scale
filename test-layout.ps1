param([switch]$Inspect)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
New-Item -ItemType Directory -Path .research -Force | Out-Null
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /out:.research\LayoutTests.exe /reference:System.Web.Extensions.dll Native.cs Amd.cs Nvidia.cs DisplayLayout.cs Storage.cs ResolutionTrial.cs LayoutTests.cs
if ($LASTEXITCODE -ne 0) { throw 'Falha ao compilar o teste de posicionamento.' }
if ($Inspect) { & .\.research\LayoutTests.exe --inspect } else { & .\.research\LayoutTests.exe }
if ($LASTEXITCODE -ne 0) { throw 'Falha no teste de posicionamento.' }
