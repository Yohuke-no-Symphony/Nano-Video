#Requires -Version 7.2
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$script:RepositoryRoot = [IO.Path]::GetFullPath("$PSScriptRoot/../..")
foreach ($scriptName in 'Host','Dependencies','Ffmpeg','SdkInstall','SdkRecipes','SdkMacPaths','Environment','InstallerTools')
{
    . "$PSScriptRoot/$scriptName.ps1"
}
. "$PSScriptRoot/Runtime.ps1"
. "$PSScriptRoot/Native.ps1"
. "$PSScriptRoot/Version.ps1"
