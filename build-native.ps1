#Requires -Version 7.2
[CmdletBinding()]
param(
    [Alias('Rid')][string] $RuntimeIdentifier,
    [ValidateSet('Debug','Release')][string] $Configuration = 'Release',
    [string] $FfmpegRoot,
    [switch] $CheckEnvironment,
    [ValidateRange(1,128)][int] $Jobs = 2
)

. "$PSScriptRoot/scripts/build/Bootstrap.ps1"
$environment = Resolve-NanoVideoEnvironment $RuntimeIdentifier $FfmpegRoot
Write-Host "已验证 $($environment.Rid) 及 FFmpeg $($environment.Toolchain.version) 共享 SDK $($environment.Sdk)"
if (!$CheckEnvironment) { Invoke-NanoVideoNativeBuild $environment $Configuration $Jobs }
