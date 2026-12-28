#Requires -Version 7.2
[CmdletBinding()]
param(
    [Alias('Rid')][string] $RuntimeIdentifier,
    [string] $FfmpegRoot,
    [ValidateSet('nsis','nano')][string] $Installer,
    [string] $NsisPath,
    [string] $NanoInstallerPath,
    [ValidateRange(1,128)][int] $Jobs = 2
)

. "$PSScriptRoot/scripts/build/Bootstrap.ps1"
$null = Get-NanoVideoRuntimeIdentifier -RuntimeIdentifier $RuntimeIdentifier
if ($IsWindows -and $FfmpegRoot)
{
    Assert-NanoVideoFfmpeg (Resolve-Path -LiteralPath $FfmpegRoot).ProviderPath $script:RepositoryRoot (Get-NanoVideoHost)
}
$null = Resolve-NanoVideoInstaller $Installer $NsisPath $NanoInstallerPath -Install
$environment = Resolve-NanoVideoEnvironment $RuntimeIdentifier $FfmpegRoot -Install -Jobs $Jobs
Write-Host "就绪 $($environment.Rid) FFmpeg $($environment.Toolchain.version) $($environment.Sdk)"
