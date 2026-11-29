param(
    [ValidatePattern('^\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?$')]
    [string]$Version = '1.0.0'
)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$outputDirectory = Join-Path $PSScriptRoot 'artifacts'
New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
& (Join-Path $PSScriptRoot 'build.ps1') -OutputPath 'artifacts\TelaUtil.exe' -Version $Version
$executable = Join-Path $outputDirectory 'TelaUtil.exe'
$archive = Join-Path $outputDirectory 'TelaUtil-Windows-x64.zip'
Compress-Archive -LiteralPath $executable, (Join-Path $PSScriptRoot 'README.md') -DestinationPath $archive -Force
$checksums = @($executable, $archive) | ForEach-Object {
    $hash = Get-FileHash -LiteralPath $_ -Algorithm SHA256
    '{0}  {1}' -f $hash.Hash.ToLowerInvariant(), [System.IO.Path]::GetFileName($_)
}
[System.IO.File]::WriteAllText((Join-Path $outputDirectory 'SHA256SUMS.txt'), ($checksums -join "`n") + "`n", (New-Object System.Text.UTF8Encoding($false)))
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '.github\RELEASE_NOTES.md') -Destination (Join-Path $outputDirectory 'RELEASE_NOTES.md') -Force
Write-Output "Pacote $Version gerado em $outputDirectory"
