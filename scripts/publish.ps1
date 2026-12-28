#Requires -Version 7.2
[CmdletBinding()]
param(
    [Alias('Rid')][string] $RuntimeIdentifier,
    [ValidateSet('Debug','Release')][string] $Configuration = 'Release',
    [string] $FfmpegRoot,
    [string] $ToolsDirectory,
    [string] $OutputDirectory,
    [string] $SigningIdentity = '-',
    [ValidateRange(1,128)][int] $Jobs = 2
)

. "$PSScriptRoot/build/Bootstrap.ps1"
. "$PSScriptRoot/publish/Package.ps1"
$environment = Resolve-NanoVideoEnvironment $RuntimeIdentifier $FfmpegRoot
$version = Get-NanoVideoBuildVersion $script:RepositoryRoot
Publish-NanoVideo $environment $version $OutputDirectory $Configuration $Jobs $ToolsDirectory $SigningIdentity
