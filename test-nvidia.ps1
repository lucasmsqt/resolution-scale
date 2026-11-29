$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
New-Item -ItemType Directory -Path .research -Force | Out-Null
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /out:.research\NvidiaTests.exe Native.cs Nvidia.cs NvidiaTests.cs
if ($LASTEXITCODE -ne 0) { throw 'Falha ao compilar os testes de protocolo NVIDIA.' }
& .\.research\NvidiaTests.exe
if ($LASTEXITCODE -ne 0) { throw 'Falha nos testes de protocolo NVIDIA.' }
