[CmdletBinding()]
param([string]$ExpectedTag = '')

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'release-info.ps1')
$info = Get-KtReleaseInfo -ExpectedTag $ExpectedTag
$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$dist = Join-Path $repoRoot 'dist'
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$msbuild = & $vswhere -latest -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
if (-not $msbuild) { throw 'MSBuild não encontrado para os testes do atualizador.' }
& $msbuild (Join-Path $repoRoot 'tests\updater\UpdaterChecks.csproj') /nologo /verbosity:minimal
if ($LASTEXITCODE -ne 0) { throw "Build dos testes falhou: $LASTEXITCODE." }
& (Join-Path $repoRoot 'tests\updater\bin\UpdaterChecks.exe') $dist
if ($LASTEXITCODE -ne 0) { throw "Validação do atualizador e do motor falhou: $LASTEXITCODE." }

$zip = 'KTGameBooster-v1.0-win-x64.zip'
$exe = 'KTGameBooster-v1.0-win-x64.exe'
$installer = 'KTGameBooster-v1.0-Setup.exe'
foreach ($name in @($zip, $exe, $installer)) {
    $file = Join-Path $dist $name
    $text = (Get-Content -Raw -LiteralPath "$file.sha256").Trim()
    $match = [regex]::Match($text, '\A([a-fA-F0-9]{64})[ \t]+' + [regex]::Escape($name) + '\z')
    $actual = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
    if (-not $match.Success -or $match.Groups[1].Value -ine $actual) {
        throw "SHA-256 ou nome inválido: $name"
    }
    Write-Host "$name | $((Get-Item -LiteralPath $file).Length) bytes | SHA-256 $actual"
}

foreach ($name in @($exe, $installer)) {
    $path = Join-Path $dist $name
    $version = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($path)
    $numeric = "{0}.{1}.{2}.{3}" -f $version.FileMajorPart, $version.FileMinorPart, $version.FileBuildPart, $version.FilePrivatePart
    $expectedLabel = if ($name -ceq $exe) { $info.ProductLabel } else { $info.DisplayVersion }
    if ($numeric -cne $info.FileVersion -or $version.ProductVersion -cne $expectedLabel) {
        throw "Versão incorreta em $name (arquivo '$numeric', produto '$($version.ProductVersion)')."
    }
}
Write-Host "Canal $($info.Tag), versão Windows $($info.FileVersion), 6 arquivos verificados."
