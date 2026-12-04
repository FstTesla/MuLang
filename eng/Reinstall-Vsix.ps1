$ErrorActionPreference = 'Stop'
$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$projectDirectory = Join-Path $root 'src\MuLang.VisualStudio'
$project = Join-Path $projectDirectory 'MuLang.VisualStudio.csproj'
$package = Join-Path $projectDirectory 'bin\Release\net472\MuLang.VisualStudio.vsix'
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'

if (!(Test-Path -LiteralPath $vswhere -PathType Leaf))
{
    throw "vswhere was not found at '$vswhere'."
}

$visualStudio = & $vswhere -latest -version '[17.0,19.0)' -format json |
    ConvertFrom-Json

if ($LASTEXITCODE -ne 0)
{
    throw "vswhere failed with exit code $LASTEXITCODE."
}

if (!$visualStudio)
{
    throw 'No supported Visual Studio 2022 or 2026 installation was found.'
}

$installer = Join-Path $visualStudio.enginePath 'VSIXInstaller.exe'

if (!(Test-Path -LiteralPath $installer -PathType Leaf))
{
    throw "VSIXInstaller was not found at '$installer'."
}

[xml] $manifest = Get-Content -LiteralPath (Join-Path $projectDirectory 'source.extension.vsixmanifest') -Raw
$extensionId = $manifest.PackageManifest.Metadata.Identity.Id

if ([string]::IsNullOrWhiteSpace($extensionId))
{
    throw 'The VSIX manifest does not declare an extension ID.'
}

function Invoke-VsixInstaller
{
    param(
        [string[]] $InstallerArguments,
        [int[]] $SuccessExitCodes = @(0)
    )

    if (Get-Process | Where-Object ProcessName -EQ 'devenv')
    {
        throw 'Close all Visual Studio instances before reinstalling the extension.'
    }

    $process = Start-Process -FilePath $installer -ArgumentList (@('/quiet') + $InstallerArguments) -Wait -PassThru

    if ($process.ExitCode -notin $SuccessExitCodes)
    {
        throw "VSIXInstaller failed with exit code $($process.ExitCode)."
    }

    if ($process.ExitCode -eq 1002)
    {
        Write-Host 'The extension is not installed; continuing with installation.'
    }
}

Write-Host 'Rebuilding the Visual Studio extension in Release mode...'
& dotnet build $project --configuration Release --no-incremental --no-restore

if ($LASTEXITCODE -ne 0)
{
    throw "The Release rebuild failed with exit code $LASTEXITCODE."
}

if (!(Test-Path -LiteralPath $package -PathType Leaf))
{
    throw "The rebuilt VSIX was not found at '$package'."
}

Write-Host "Uninstalling the extension from $($visualStudio.displayName)..."
Invoke-VsixInstaller -InstallerArguments @(
    "/instanceIds:$($visualStudio.instanceId)"
    "/uninstall:$extensionId"
) -SuccessExitCodes @(0, 1002)

Write-Host 'Installing the rebuilt extension...'
Invoke-VsixInstaller -InstallerArguments @(
    "/instanceIds:$($visualStudio.instanceId)"
    "`"$package`""
)

Write-Host 'The extension was reinstalled successfully.'
