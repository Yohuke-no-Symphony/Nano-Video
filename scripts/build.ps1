#Requires -Version 7.2
[CmdletBinding()]
param(
    [Alias('Rid')][string] $RuntimeIdentifier,
    [ValidateSet('Debug','Release')][string] $Configuration = 'Release',
    [string] $FfmpegRoot,
    [ValidateRange(1,128)][int] $Jobs = 2,
    [string] $Filter
)

. "$PSScriptRoot/build/Bootstrap.ps1"
$environment = Resolve-NanoVideoEnvironment $RuntimeIdentifier $FfmpegRoot
$version = Get-NanoVideoBuildVersion $script:RepositoryRoot
Invoke-NanoVideoNativeBuild $environment $Configuration $Jobs
$properties = @('-m:1') + (Get-NanoVideoVersionArguments $version)
Invoke-CheckedTool dotnet (@('restore', 'NanoVideo.sln') + $properties) -Stream
Invoke-CheckedTool dotnet (@('build', 'NanoVideo.sln', '-c', $Configuration, '--no-restore', '--disable-build-servers') + $properties) -Stream
$test = @('test', 'NanoVideo.sln', '-c', $Configuration, '--no-build')
if ($Filter) { $test += @('--filter', $Filter) }
Invoke-CheckedTool dotnet ($test + $properties) -Stream
