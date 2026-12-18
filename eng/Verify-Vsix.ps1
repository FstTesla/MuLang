param(
    [Parameter(Mandatory)]
    [string] $Path,

    [Parameter(Mandatory)]
    [string] $Version
)

$ErrorActionPreference = 'Stop'
$resolvedPath = Resolve-Path $Path
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [System.IO.Compression.ZipFile]::OpenRead($resolvedPath)

try
{
    $entries = @($archive.Entries)
    $entryNames = @($entries | ForEach-Object FullName)
    $requiredEntries = @(
        'extension.vsixmanifest'
        'Grammars/MuLang.tmLanguage.json'
        'Grammars/MuIR.tmLanguage.json'
        'MuLang-language-configuration.json'
        'MuIR-language-configuration.json'
        'MuLang.pkgdef'
        'MuLang.VisualStudio.dll'
    )

    foreach ($framework in 'net10.0', 'net11.0')
    {
        $requiredEntries += @(
            "LanguageServer/$framework/MuLang.LanguageServer.dll"
            "LanguageServer/$framework/MuLang.LanguageServer.exe"
            "LanguageServer/$framework/MuLang.LanguageServer.deps.json"
            "LanguageServer/$framework/MuLang.LanguageServer.runtimeconfig.json"
            "LanguageServer/$framework/MuLang.Core.dll"
            "LanguageServer/$framework/MuLang.IR.dll"
            "LanguageServer/$framework/MuLang.Compiler.dll"
        )
    }

    $missingEntries = @(
        $requiredEntries |
            Where-Object { $_ -notin $entryNames }
    )

    if ($missingEntries.Count -gt 0)
    {
        throw "VSIX '$resolvedPath' is missing '$($missingEntries -join ', ')'."
    }

    foreach ($framework in 'net10.0', 'net11.0')
    {
        $configurationEntry = $archive.GetEntry(
            "LanguageServer/$framework/MuLang.LanguageServer.runtimeconfig.json"
        )
        $reader = [System.IO.StreamReader]::new($configurationEntry.Open())

        try
        {
            $configuration = $reader.ReadToEnd() | ConvertFrom-Json
        }
        finally
        {
            $reader.Dispose()
        }

        if (
            $configuration.runtimeOptions.tfm -ne $framework -or
            $configuration.runtimeOptions.framework.name -ne 'Microsoft.NETCore.App' -or
            $configuration.runtimeOptions.framework.version -ne "$($framework.Substring(3)).0"
        )
        {
            throw "VSIX '$resolvedPath' contains an incorrect runtime configuration for '$framework'."
        }
    }

    if ($entryNames -match '^LanguageServer/[^/]+$')
    {
        throw "VSIX '$resolvedPath' contains obsolete language-server files outside the target-framework folders."
    }

    $unexpectedSymbols = @(
        $entryNames |
            Where-Object { $_.EndsWith('.pdb', [StringComparison]::OrdinalIgnoreCase) }
    )

    if ($unexpectedSymbols.Count -gt 0)
    {
        throw "VSIX '$resolvedPath' contains debug symbols '$($unexpectedSymbols -join ', ')'."
    }

    $manifestEntry = $entries |
        Where-Object FullName -EQ 'extension.vsixmanifest' |
        Select-Object -First 1
    $reader = [System.IO.StreamReader]::new($manifestEntry.Open())

    try
    {
        [xml] $manifest = $reader.ReadToEnd()
    }
    finally
    {
        $reader.Dispose()
    }

    $namespaceManager = [System.Xml.XmlNamespaceManager]::new(
        $manifest.NameTable
    )
    $namespaceManager.AddNamespace(
        'vsix',
        'http://schemas.microsoft.com/developer/vsx-schema/2011'
    )
    $identity = $manifest.SelectSingleNode(
        '/vsix:PackageManifest/vsix:Metadata/vsix:Identity',
        $namespaceManager
    )

    if ($null -eq $identity)
    {
        throw "VSIX '$resolvedPath' does not contain an extension identity."
    }

    if ($identity.Version -ne $Version)
    {
        throw "VSIX '$resolvedPath' has version '$($identity.Version)' instead of '$Version'."
    }

}
finally
{
    $archive.Dispose()
}

"Verified VSIX '$resolvedPath' with version '$Version'."
