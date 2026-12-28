#Requires -Version 7.2
[CmdletBinding()]
param(
    [Alias('Rid')][string] $RuntimeIdentifier,
    [ValidateSet('Debug','Release')][string] $Configuration = 'Release',
    [string] $Tag,
    [string] $Version,
    [switch] $Force,
    [string] $FfmpegRoot,
    [string] $ToolsDirectory,
    [string] $OutputDirectory,
    [string] $SigningIdentity = '-',
    [ValidateSet('nsis','nano')][string] $Installer,
    [string] $NsisPath,
    [string] $NanoInstallerPath,
    [ValidateRange(1,128)][int] $Jobs = 2
)

. "$PSScriptRoot/scripts/build/Bootstrap.ps1"
. "$PSScriptRoot/scripts/publish/Package.ps1"
$null = Get-NanoVideoRuntimeIdentifier -RuntimeIdentifier $RuntimeIdentifier
$buildVersion = Get-NanoVideoBuildVersion $script:RepositoryRoot $Tag $Version -Force:$Force -RequireRelease
$compiler = Resolve-NanoVideoInstaller $Installer $NsisPath $NanoInstallerPath
$environment = Resolve-NanoVideoEnvironment $RuntimeIdentifier $FfmpegRoot
Publish-NanoVideo $environment $buildVersion $OutputDirectory $Configuration $Jobs $ToolsDirectory $SigningIdentity -Release -Installer $compiler
