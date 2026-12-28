#Requires -Version 7.2

. (Join-Path $PSScriptRoot 'Nsis.ps1')
. (Join-Path $PSScriptRoot 'NanoInstaller.ps1')

function Assert-NanoVideoInstallerSelection
{
    param([ValidateSet('nsis', 'nano')][string] $Installer = 'nsis', [string] $NsisPath, [string] $NanoInstallerPath)
    if ($Installer -ne 'nsis' -and $NsisPath) { throw '-NsisPath cannot be used with -Installer nano.' }
    if ($Installer -ne 'nano' -and $NanoInstallerPath) { throw '-NanoInstallerPath requires -Installer nano.' }
}

function Resolve-NanoVideoInstaller
{
    param([string] $Installer, [string] $NsisPath, [string] $NanoInstallerPath, [switch] $Install)
    if (!$IsWindows)
    {
        if ($Installer -or $NsisPath -or $NanoInstallerPath) { throw '安装器参数仅适用于 Windows x64。' }
        return
    }
    if (!$Installer) { $Installer = 'nsis' }
    Assert-NanoVideoInstallerSelection $Installer $NsisPath $NanoInstallerPath
    if ($Installer -eq 'nano')
    {
        $compiler = Get-NanoVideoNanoInstallerCompiler $script:RepositoryRoot $NanoInstallerPath
        Invoke-CheckedTool $compiler.Path @('validate', "$script:RepositoryRoot/scripts/publish/NanoVideo.nsiw", '--syntax-only') -Stream
    }
    else
    {
        if ($Install -and !$NsisPath -and !(Get-NanoVideoNsisCompiler $script:RepositoryRoot -AllowMissing))
        {
            $buckets = Invoke-CheckedTool scoop @('bucket', 'list')
            if ($buckets -notmatch '(?mi)^\s*extras(?:\s|$)') { Invoke-CheckedTool scoop @('bucket', 'add', 'extras') -Stream }
            Invoke-CheckedTool scoop @('install', 'extras/nsis') -Stream
        }
        $compiler = Get-NanoVideoNsisCompiler $script:RepositoryRoot $NsisPath
    }
    return [pscustomobject]@{ Name = $Installer; Path = $compiler.Path; Version = $compiler.Version }
}
