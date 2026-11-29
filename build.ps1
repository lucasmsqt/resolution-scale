param(
    [string]$OutputPath = 'TelaUtil.exe',
    [ValidatePattern('^\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?$')]
    [string]$Version = '1.0.0'
)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw 'O compilador do .NET Framework x64 não foi encontrado.' }
$versionCore = ($Version -split '-', 2)[0]
$assemblyVersion = [version]($versionCore + '.0')
if (@($assemblyVersion.Major, $assemblyVersion.Minor, $assemblyVersion.Build) | Where-Object { $_ -gt 65534 }) { throw 'Os componentes da versão devem ser menores que 65535.' }
$researchDirectory = Join-Path $PSScriptRoot '.research'
New-Item -ItemType Directory -Path $researchDirectory -Force | Out-Null
$metadataPath = Join-Path $researchDirectory ('AssemblyInfo-' + [guid]::NewGuid().ToString('N') + '.cs')
$metadata = @"
using System.Reflection;
[assembly: AssemblyTitle("Tela \u00DAtil")]
[assembly: AssemblyProduct("Tela \u00DAtil")]
[assembly: AssemblyDescription("Resolu\u00E7\u00E3o e posicionamento de imagem no Windows")]
[assembly: AssemblyVersion("$assemblyVersion")]
[assembly: AssemblyFileVersion("$assemblyVersion")]
[assembly: AssemblyInformationalVersion("$Version")]
"@
[System.IO.File]::WriteAllText($metadataPath, $metadata, (New-Object System.Text.UTF8Encoding($false)))
$references = @('System.dll', 'System.Core.dll', 'System.Web.Extensions.dll', (Join-Path $framework 'WPF\WindowsBase.dll'), (Join-Path $framework 'WPF\PresentationCore.dll'), (Join-Path $framework 'WPF\PresentationFramework.dll'), (Join-Path $framework 'System.Xaml.dll'))
$arguments = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', ('/out:' + $OutputPath), '/win32manifest:app.manifest', '/resource:MainWindow.xaml,TelaUtil.MainWindow.xaml')
$arguments += $references | ForEach-Object { '/reference:' + $_ }
$arguments += @('Native.cs', 'Amd.cs', 'AmdScaling.cs', 'Nvidia.cs', 'ScalingService.cs', 'DisplayLayout.cs', 'Storage.cs', 'ResolutionTrial.cs', 'GameWindow.cs', 'GameMode.cs', 'ResolutionPreview.cs', 'MainWindow.cs', 'Program.cs')
$arguments += $metadataPath
try {
    & $compiler $arguments
    if ($LASTEXITCODE -ne 0) { throw 'Falha ao compilar o TelaUtil.exe.' }
} finally { Remove-Item -LiteralPath $metadataPath -ErrorAction SilentlyContinue }
Write-Output ([System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot $OutputPath)))
