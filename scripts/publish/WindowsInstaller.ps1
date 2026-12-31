#Requires -Version 7.2

function New-NanoVideoWindowsInstaller
{
    [CmdletBinding(SupportsShouldProcess, ConfirmImpact = 'Low')]
    param([Parameter(Mandatory)][string] $RepositoryRoot, [Parameter(Mandatory)][string] $PayloadDirectory,
        [Parameter(Mandatory)][string] $PublishDirectory, [Parameter(Mandatory)][string] $ProductVersion,
        [Parameter(Mandatory)][version] $FileVersion,
        [Parameter(Mandatory)][ValidateSet('win-x64')][string] $RuntimeIdentifier,
        [Parameter(Mandatory, ParameterSetName = 'NSIS')][string] $NsisCompiler,
        [Parameter(Mandatory, ParameterSetName = 'Nano')][string] $Tag,
        [Parameter(Mandatory, ParameterSetName = 'Nano')][string] $NanoInstallerCompiler)
    $payload = (Resolve-Path -LiteralPath $PayloadDirectory).ProviderPath
    $publish = (Resolve-Path -LiteralPath $PublishDirectory).ProviderPath
    $useNano = $PSCmdlet.ParameterSetName -eq 'Nano'
    $icon = Join-Path $RepositoryRoot 'scripts/publish/NanoVideo.ico'
    $license = Join-Path $RepositoryRoot 'LICENSE'
    if ($useNano)
    {
        $tool = 'Nano Installer'
        $scriptPath = Join-Path $RepositoryRoot 'scripts/publish/NanoVideo.nsiw'
        $logo = Join-Path $RepositoryRoot 'src/NanoVideo.Desktop/Assets/AppIcon.png'
        $assets = @($scriptPath, $icon, $logo, $license)
    }
    else
    {
        $tool = 'NSIS'
        $scriptPath = Join-Path $RepositoryRoot 'scripts/publish/NanoVideo.WindowsInstaller.nsi'
        $assets = @($scriptPath, $icon, $license)
    }
    foreach ($path in $assets)
    {
        if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing Windows installer asset: $path" }
    }
    foreach ($name in @('NanoVideo.Desktop.exe', 'NanoVideo.Export.Worker.exe', 'NanoVideo.Scripting.exe', 'mcp/NanoVideo.Mcp.exe'))
    {
        if (!(Test-Path -LiteralPath (Join-Path $payload $name) -PathType Leaf)) { throw "Missing published Windows executable: $name" }
    }
    Assert-NonemptyFile (Join-Path $payload 'Skills/nanovideo-mcp/SKILL.md')
    Assert-NonemptyFile (Join-Path $payload 'compiler-sdk.json')
    Assert-NonemptyFile (Join-Path $payload 'dotnet/dotnet.exe')
    foreach ($name in @('Uninstall.exe', 'install-state.ini', '.nano-install.json', '.nano-transaction'))
    {
        if (Test-Path -LiteralPath (Join-Path $payload $name)) { throw "Reserved installer path in payload: $name" }
    }
    $fileVersionText = $FileVersion.ToString()
    if ($FileVersion.Revision -lt 0 -or @($fileVersionText.Split('.') | Where-Object { [int]$_ -gt 65534 }).Count) { throw "Invalid Windows file version: $FileVersion" }
    $installer = Join-Path $publish "NanoVideo-$ProductVersion-$RuntimeIdentifier-setup.exe"
    if ((Test-Path -LiteralPath $installer) -or (Test-Path -LiteralPath "$installer.sig.json"))
    {
        throw "Installer destination already exists: $installer"
    }
    if (!$PSCmdlet.ShouldProcess($installer, "Build the Windows installer with $tool")) { return }
    Write-Information -InformationAction Continue -MessageData "[publish] Building the Windows installer with $tool..."
    $staging = Join-Path $publish ('.installer-stage-' + [guid]::NewGuid().ToString('N'))
    [IO.Directory]::CreateDirectory($staging) | Out-Null
    try
    {
        $compiled = Join-Path $staging ([IO.Path]::GetFileName($installer))
        if ($useNano)
        {
            $buildArguments = @('build', $scriptPath, '--define', "Payload=$payload", '--define', "ProductVersion=$ProductVersion",
                '--define', "FileVersion=$fileVersionText", '--define', "Tag=$Tag", '--output', $staging)
            $null = Invoke-CheckedTool $NanoInstallerCompiler $buildArguments -Stream
        }
        else
        {
            Invoke-NanoVideoNsisCompiler -RepositoryRoot $RepositoryRoot -Payload $payload -OutputFile $compiled `
                -ProductVersion $ProductVersion -FileVersion $fileVersionText -ScriptPath $scriptPath -Icon $icon -License $license -NsisCompiler $NsisCompiler
        }
        if (!(Test-Path -LiteralPath $compiled -PathType Leaf) -or (Get-Item -LiteralPath $compiled).Length -eq 0)
        {
            throw "$tool did not create the expected nonempty Windows installer."
        }
        if ($IsWindows)
        {
            $info = [Diagnostics.FileVersionInfo]::GetVersionInfo($compiled)
            if ($info.ProductVersion -cne $ProductVersion -or $info.FileVersion -cne $fileVersionText)
            {
                throw "$tool 安装器版本与发布版本不匹配，实际版本 $($info.ProductVersion) / $($info.FileVersion)。"
            }
        }
        $signed = $false
        if ($useNano)
        {
            $null = Invoke-CheckedTool $NanoInstallerCompiler @('verify', $compiled) -Stream
            $signed = Test-Path -LiteralPath "$compiled.sig.json" -PathType Leaf
            if (($env:NANO_SIGN_KEY -and !$signed) -or ($signed -and (Get-Item -LiteralPath "$compiled.sig.json").Length -eq 0))
            {
                throw 'Nano Installer did not create the expected detached signature.'
            }
        }
        if ($signed) { [IO.File]::Move("$compiled.sig.json", "$installer.sig.json") }
        try
        {
            [IO.File]::Move($compiled, $installer)
        }
        catch
        {
            if ($signed) { [IO.File]::Delete("$installer.sig.json") }
            throw
        }
        return $installer
    }
    finally
    {
        if (Test-Path -LiteralPath $staging) { Remove-Item -LiteralPath $staging -Recurse -Force -Confirm:$false }
    }
}
