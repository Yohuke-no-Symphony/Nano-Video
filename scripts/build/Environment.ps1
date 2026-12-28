function Install-NanoVideoTool
{
    param([string] $Name, [string] $Package, [switch] $Upgrade)
    $manager = if ($IsMacOS) { 'brew' } else { 'scoop' }
    $operation = if (!$Upgrade) { 'install' } elseif ($IsMacOS) { 'upgrade' } else { 'update' }
    if (!(Find-NanoVideoCommand $manager)) { throw "安装 $Name 需要先配置 $manager。" }
    Invoke-CheckedTool $manager @($operation, $Package) -Stream
    if (!(Find-NanoVideoCommand $Name)) { throw "$Name 尚不可用，请重载环境后重试。" }
}

function Install-NanoVideoRecipeTools
{
    param([object] $HostInfo)
    $tools = if ($HostInfo.Platform -eq 'Windows') { @{ '7z' = 'main/7zip' } }
        else { @{ 'pkg-config' = 'pkgconf'; meson = 'meson'; python3 = 'python' } }
    foreach ($name in $tools.Keys)
    {
        if (!(Find-NanoVideoCommand $name)) { Install-NanoVideoTool $name $tools[$name] }
    }
}

function Assert-NanoVideoToolchain
{
    param([switch] $Install)
    $tools = @{ 'git-lfs' = 'git-lfs'; cmake = 'cmake'; ninja = 'ninja' }
    if ($IsWindows)
    {
        $tools['g++'] = 'mingw'
        if ($Install -and (!(Find-NanoVideoCommand 'scoop') -or !(Find-NanoVideoCommand 'winget')))
        {
            throw '请先配置 Scoop 和 WinGet。'
        }
    }
    else
    {
        if ($Install -and !(Find-NanoVideoCommand 'brew')) { throw '请先配置 Homebrew。' }
        if (!(Find-NanoVideoCommand 'xcrun')) { throw '请先安装 Xcode Command Line Tools。' }
        $null = Invoke-CheckedTool xcrun @('--find', 'clang++')
        $null = Invoke-CheckedTool xcrun @('--sdk', 'macosx', '--show-sdk-path')
    }
    foreach ($name in $tools.Keys)
    {
        if (!(Find-NanoVideoCommand $name))
        {
            if (!$Install) { throw "缺少 $name，请运行 ./install-dependency.ps1。" }
            Install-NanoVideoTool $name $tools[$name]
        }
    }
    foreach ($name in 'cmake', 'ninja')
    {
        $required = if ($name -eq 'cmake') { [version]'3.25' } else { [version]'1.10' }
        $version = [version][regex]::Match((Invoke-CheckedTool $name @('--version')), '\d+\.\d+(?:\.\d+)?').Value
        if ($Install -and $version -lt $required)
        {
            Install-NanoVideoTool $name $tools[$name] -Upgrade
            $version = [version][regex]::Match((Invoke-CheckedTool $name @('--version')), '\d+\.\d+(?:\.\d+)?').Value
        }
        if ($version -lt $required) { throw "请安装 $name $required 或更高版本。" }
    }
    if ($IsWindows -and (Invoke-CheckedTool 'g++' @('-dumpmachine')) -ne 'x86_64-w64-mingw32')
    {
        throw '需要 MinGW x64 编译器。'
    }
    $null = Invoke-CheckedTool git @('lfs', 'version')
    $required = (Get-Content "$script:RepositoryRoot/global.json" -Raw | ConvertFrom-Json).sdk.version
    $installed = if (Find-NanoVideoCommand 'dotnet') { (Invoke-NanoVideoCommand dotnet @('--version') $script:RepositoryRoot).Output }
    if ($Install -and !(Test-NanoVideoSdkVersion $installed $required))
    {
        $major = ([version]$required).Major
        if ($IsWindows)
        {
            Invoke-CheckedTool winget @('install', '--id', "Microsoft.DotNet.SDK.$major", '--exact', '--version', $required, '--source', 'winget') -Stream
        }
        else
        {
            Invoke-CheckedTool brew @('install', '--cask', "dotnet-sdk@$major") -Stream
        }
        $installed = Invoke-CheckedTool dotnet @('--version')
    }
    if (!(Test-NanoVideoSdkVersion $installed $required))
    {
        throw "未找到 global.json 指定的 SDK $required 或兼容的补丁版本，请运行 ./install-dependency.ps1。$installed"
    }
}

function Resolve-NanoVideoEnvironment
{
    param([string] $RuntimeIdentifier, [string] $FfmpegRoot, [switch] $Install, [int] $Jobs = 2)
    $hostInfo = Get-NanoVideoHost
    $rid = Get-NanoVideoRuntimeIdentifier $hostInfo $RuntimeIdentifier
    $sdk = if ($FfmpegRoot) { (Resolve-Path -LiteralPath $FfmpegRoot).ProviderPath }
        else { Get-NanoVideoProjectSdkRoot $script:RepositoryRoot $hostInfo 'ffmpeg' }
    if ($FfmpegRoot) { Assert-NanoVideoFfmpeg $sdk $script:RepositoryRoot $hostInfo }
    Assert-NanoVideoToolchain -Install:$Install
    $names = @()
    if (!$FfmpegRoot) { $names += 'ffmpeg' }
    if ($IsWindows) { $names += 'msvc-runtime' }
    if ($Install -and $names.Count) { Install-NanoVideoProjectSdk $script:RepositoryRoot $hostInfo $names $Jobs }
    $manifest = Get-NanoVideoDependencyManifest
    foreach ($name in $names)
    {
        $location = Get-NanoVideoProjectSdkRoot $script:RepositoryRoot $hostInfo $name
        if (!(Test-Path -LiteralPath "$location/.nanovideo-sdk.json"))
        {
            throw "未找到 $name 的安装记录，请运行 ./install-dependency.ps1，或用 -FfmpegRoot 指向兼容 SDK。"
        }
        Test-NanoVideoPreparedSdk $location $script:RepositoryRoot $hostInfo $manifest $name
    }
    [pscustomobject]@{
        Rid = $rid
        Sdk = $sdk
        Toolchain = Get-Content -LiteralPath "$script:RepositoryRoot/native/ffmpeg-toolchain.json" -Raw | ConvertFrom-Json
        Crt = if ($IsWindows) { Get-NanoVideoProjectSdkRoot $script:RepositoryRoot $hostInfo 'msvc-runtime' }
        HostInfo = $hostInfo
    }
}
