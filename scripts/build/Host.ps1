function Get-NanoVideoHost
{
    $platform = if ($IsMacOS) { 'MacOS' } elseif ($IsWindows) { 'Windows' } elseif ($IsLinux) { 'Linux' } else { 'Unknown' }
    [pscustomobject]@{
        Platform = $platform
        Architecture = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()
        ProcessArchitecture = [System.Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString()
    }
}

function Get-NanoVideoRuntimeIdentifier
{
    param([object] $HostInfo = (Get-NanoVideoHost), [string] $RuntimeIdentifier)
    $expected = if ($HostInfo.Platform -eq 'Windows' -and $HostInfo.Architecture -eq 'X64') { 'win-x64' }
        elseif ($HostInfo.Platform -eq 'MacOS' -and $HostInfo.Architecture -eq 'Arm64') { 'osx-arm64' }
    if (!$expected -or $HostInfo.ProcessArchitecture -ne $HostInfo.Architecture)
    {
        throw '请在 Apple Silicon Mac 或 Windows x64 上使用原生架构的 PowerShell 7.2+。'
    }
    if ($RuntimeIdentifier -and $RuntimeIdentifier -ne $expected)
    {
        throw "目标 RID $RuntimeIdentifier 与当前主机不匹配。此主机仅支持 $expected，请在对应系统和架构上构建。"
    }
    return $expected
}

function Find-NanoVideoCommand
{
    param([Parameter(Mandatory)][string] $Name)
    $command = Get-Command $Name -CommandType Application, ExternalScript -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($command)
    {
        $command.Path
    }
}

function Invoke-NanoVideoCommand
{
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string] $FilePath,
        [string[]] $Arguments = [string[]]@(),
        [Parameter(Mandatory)][string] $WorkingDirectory,
        [hashtable] $Environment = @{},
        [switch] $StreamOutput
    )
    $savedEnvironment = @{}
    $previousExitCode = Get-Variable LASTEXITCODE -Scope Global -ErrorAction SilentlyContinue
    $previousExitValue = if ($previousExitCode) { $previousExitCode.Value } else { $null }
    $PSNativeCommandUseErrorActionPreference = $false
    $ErrorActionPreference = 'Continue'
    Push-Location -LiteralPath $WorkingDirectory -ErrorAction Stop
    try
    {
        foreach ($key in $Environment.Keys)
        {
            $savedEnvironment[$key] = [Environment]::GetEnvironmentVariable($key, 'Process')
            [Environment]::SetEnvironmentVariable($key, $Environment[$key], 'Process')
        }

        $global:LASTEXITCODE = 0
        $output = @(& $FilePath @Arguments 2>&1 | ForEach-Object {
            if ($StreamOutput)
            {
                Write-Information -MessageData $_.ToString() -InformationAction Continue
            }
            $_
        })
        $succeeded = $?
        $code = $global:LASTEXITCODE
        if (!$succeeded -and $code -eq 0)
        {
            $code = 1
        }

        [pscustomobject]@{ ExitCode = $code; Output = ($output -join [Environment]::NewLine).TrimEnd() }
    }
    finally
    {
        foreach ($key in $savedEnvironment.Keys)
        {
            [Environment]::SetEnvironmentVariable($key, $savedEnvironment[$key], 'Process')
        }

        if ($previousExitCode)
        {
            $global:LASTEXITCODE = $previousExitValue
        }
        else
        {
            Remove-Variable LASTEXITCODE -Scope Global -ErrorAction SilentlyContinue
        }

        Pop-Location
    }
}

function Test-NanoVideoSdkVersion
{
    param([string] $SelectedVersion, [string] $RequiredVersion)
    if ($SelectedVersion -notmatch '^\d+\.\d+\.\d+$' -or $RequiredVersion -notmatch '^\d+\.\d+\.\d+$')
    {
        return $false
    }

    $selected = $null
    $required = $null
    if (![version]::TryParse($SelectedVersion, [ref]$selected) -or ![version]::TryParse($RequiredVersion, [ref]$required))
    {
        return $false
    }
    return $selected.Major -eq $required.Major -and $selected.Minor -eq $required.Minor -and
        [math]::Floor($selected.Build / 100) -eq [math]::Floor($required.Build / 100) -and $selected -ge $required
}

function Invoke-CheckedTool
{
    param([string] $Name, [string[]] $Arguments, [switch] $Stream)
    $result = Invoke-NanoVideoCommand $Name $Arguments $script:RepositoryRoot -StreamOutput:$Stream
    if ($result.ExitCode -ne 0)
    {
        throw "$Name $($Arguments -join ' ') 退出码 $($result.ExitCode)。$($result.Output)"
    }
    if (!$Stream) { return $result.Output }
}

function Assert-NonemptyFile
{
    param([string] $Path)
    if (![IO.File]::Exists($Path) -or [IO.FileInfo]::new($Path).Length -eq 0) { throw "缺失文件或文件为空 $Path" }
}

function Assert-MatchingFile
{
    param([string] $Source, [string] $Destination)
    Assert-NonemptyFile $Destination
    if ((Get-FileHash -LiteralPath $Source).Hash -ne (Get-FileHash -LiteralPath $Destination).Hash)
    {
        throw "同名文件内容不一致 $Source 和 $Destination。"
    }
}
