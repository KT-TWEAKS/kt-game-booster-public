# Keep public asset filenames compatible; the revision travels in the binaries.
function Get-KtReleaseInfo {
    param([string]$ExpectedTag = '')
    $repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
    $updater = Get-Content -LiteralPath (Join-Path $repoRoot 'ui\KTGameBoosterUI\UpdateService.cs') -Raw
    $match = [regex]::Match($updater, 'internal const string CurrentTag = "(?<tag>v1\.0-relaunch\.(?<revision>[1-9][0-9]{0,4}))";')
    if (-not $match.Success) { throw 'CurrentTag não segue o canal oficial do Game Booster.' }
    $tag = $match.Groups['tag'].Value
    $revision = [int]$match.Groups['revision'].Value
    if ($revision -gt 65535) { throw 'Revisão fora do intervalo de versão do Windows.' }
    if ($ExpectedTag -and $tag -cne $ExpectedTag) {
        throw "Tag $ExpectedTag não corresponde ao CurrentTag $tag registrado no código."
    }
    $displayVersion = "1.0.$revision"
    $fileVersion = "$displayVersion.0"
    $productLabel = $tag.Substring(1)
    $assembly = Get-Content -LiteralPath (Join-Path $repoRoot 'ui\KTGameBoosterUI\Properties\AssemblyInfo.cs') -Raw
    if (-not $assembly.Contains(('AssemblyFileVersion("' + $fileVersion + '")')) -or
        -not $assembly.Contains(('AssemblyInformationalVersion("' + $productLabel + '")'))) {
        throw "Metadados do EXE não correspondem ao canal $tag e à versão $fileVersion."
    }
    [pscustomobject]@{
        Tag = $tag
        Revision = $revision
        ProductLabel = $productLabel
        DisplayVersion = $displayVersion
        FileVersion = $fileVersion
        NotesPath = Join-Path $repoRoot "docs\RELEASE-$displayVersion.md"
    }
}
