param([switch]$Session)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
New-Item -ItemType Directory -Path .research -Force | Out-Null
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /out:.research\GameTests.exe /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Core.dll /reference:System.Web.Extensions.dll Native.cs Nvidia.cs Storage.cs DisplayLayout.cs GameWindow.cs GameMode.cs GameTests.cs
if ($LASTEXITCODE -ne 0) { throw 'Falha ao compilar os testes de janela de jogo.' }
if ($Session) { & .\.research\GameTests.exe --session } else { & .\.research\GameTests.exe }
if ($LASTEXITCODE -ne 0) { throw 'Falha nos testes de janela de jogo.' }
