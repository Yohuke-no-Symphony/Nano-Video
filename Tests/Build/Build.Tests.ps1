#Requires -Version 7.2
. "$PSScriptRoot/../../scripts/build/Bootstrap.ps1"
. "$PSScriptRoot/../../scripts/publish/Package.ps1"

function Assert-Condition
{
    param([bool] $Result, [string] $Message)
    if (!$Result) { throw $Message }
}

function Assert-Throws
{
    param([scriptblock] $Action, [string] $Pattern)
    try { $null = & $Action }
    catch
    {
        if ($_.Exception.Message -match $Pattern) { return }
        throw
    }
    throw "预期失败 $Pattern"
}

function Test-AbiProbe
{
    param([string] $Directory, [string] $Compiler)
    function Add-Type { throw '原生 ABI 检查不应依赖 PowerShell 的 C# 引用程序集。' }

    function New-AbiFixture
    {
        param([int] $Version, [int] $RuntimeStatus)
        $source = "$Directory/abi-$Version-$RuntimeStatus.c"
        $library = if ($IsMacOS) { "$source.dylib" } else { "$source.dll" }
        $link = if ($IsMacOS) { '-dynamiclib' } else { '-shared' }
        @"
#include "nv_media.h"
uint32_t nv_media_abi_version(void) { return $Version; }
int32_t nv_media_check_runtime(void) { return $RuntimeStatus; }
"@ | Set-Content -LiteralPath $source
        $null = Invoke-CheckedTool $Compiler @($link, '-DNV_MEDIA_BUILD', '-Inative/media/include', $source, '-o', $library)
        return $library
    }

    Test-NanoVideoAbi (New-AbiFixture 2 0)
    $wrongVersion = New-AbiFixture 1 0
    $wrongRuntime = New-AbiFixture 2 -1
    Assert-Throws { Test-NanoVideoAbi $wrongVersion } 'nv_media_abi_version 返回 1'
    Assert-Throws { Test-NanoVideoAbi $wrongRuntime } 'nv_media_check_runtime 返回 -1'
}

$temporary = [IO.Directory]::CreateDirectory((Join-Path ([IO.Path]::GetTempPath()) "nanovideo-build-$([guid]::NewGuid())"))
try
{
    $root = $temporary.FullName
    $compiler = if ($IsMacOS) { Find-NanoVideoCommand clang } elseif ($IsWindows) { Find-NanoVideoCommand gcc }
    if ($compiler) { Test-AbiProbe $root $compiler }
    $windows = [pscustomobject]@{ Platform = 'Windows'; Architecture = 'X64'; ProcessArchitecture = 'X64' }
    $mac = [pscustomobject]@{ Platform = 'MacOS'; Architecture = 'Arm64'; ProcessArchitecture = 'Arm64' }
    Assert-Throws { Get-NanoVideoRuntimeIdentifier $mac 'win-x64' } 'osx-arm64'
    Assert-Throws { Get-NanoVideoRuntimeIdentifier $windows 'osx-arm64' } 'win-x64'
    Assert-Throws { Assert-NanoVideoInstallerSelection nano 'makensis' } 'NsisPath'
    Assert-Throws { Assert-NanoVideoInstallerSelection nsis '' 'nano-installer' } 'NanoInstallerPath'
    Assert-Throws { Get-NanoVideoNsisCompiler $root "$root/missing.exe" } 'NSIS'
    Assert-Throws { Get-NanoVideoNanoInstallerCompiler $root "$root/missing.exe" } 'Nano Installer'
    Assert-Throws { Assert-NanoVideoFfmpeg $root $script:RepositoryRoot $mac } 'header'
    foreach ($rid in 'win-x64', 'osx-arm64')
    {
        $sdk = Get-NanoVideoCompilerSdk $rid
        Assert-Condition ($sdk.url.Contains($rid) -and $sdk.sha512.Length -eq 128) '内置编译器平台或摘要不匹配。'
        $archive = Join-Path $root ([IO.Path]::GetFileName($sdk.url))
        Set-Content -LiteralPath $archive 'fixture'
        $sdk.sha512 = (Get-FileHash -LiteralPath $archive -Algorithm SHA512).Hash
        Assert-Condition ((Save-NanoVideoCompilerSdk $sdk $root) -eq $archive) '应复用校验通过的 SDK。'
        Add-Content -LiteralPath $archive 'corrupt'
        Assert-Throws { Copy-NanoVideoCompilerSdk $sdk $archive $root $root '-' } 'SHA-512'
    }
    $manifest = Get-NanoVideoDependencyManifest
    $order = @(Get-NanoVideoSdkInstallOrder $manifest @('ffmpeg') 'MacOS')
    Assert-Condition ($order.Count -eq 7 -and $order[-1] -eq 'ffmpeg') 'FFmpeg SDK 安装顺序'
    $receipt = [ordered]@{
        owner = 'NanoVideo'
        rid = 'osx-arm64'
        name = 'ffmpeg'
        installPrefix = $root
        fingerprint = Get-NanoVideoSdkFingerprint $manifest ffmpeg MacOS
        files = @{ 'sample' = (Get-FileHash "$script:RepositoryRoot/LICENSE").Hash }
    }
    $receipt | ConvertTo-Json | Set-Content "$root/.nanovideo-sdk.json"
    Copy-Item "$script:RepositoryRoot/LICENSE" "$root/sample"
    Assert-Condition (Test-NanoVideoInstalledSdk $root $manifest ffmpeg $mac) '应当命中缓存。'
    Add-Content "$root/sample" 'corrupted'
    Assert-Condition (!(Test-NanoVideoInstalledSdk $root $manifest ffmpeg $mac)) '摘要变化后应当拒绝缓存。'
    $manifest.packages.ffmpeg.dependencies += 'ffmpeg'
    Assert-Throws { Get-NanoVideoSdkInstallOrder $manifest @('ffmpeg') 'MacOS' } 'cyclic'

    $repo = "$root/repo"
    $null = Invoke-CheckedTool git @('init', '-q', $repo)
    $commit = @('-C', $repo, '-c','user.name=Build Tests','-c','user.email=test@example.invalid','-c','commit.gpgsign=false','commit','-qm','fixture','--allow-empty')
    $null = Invoke-CheckedTool git $commit
    $dev = Get-NanoVideoBuildVersion $repo
    Assert-Condition ($dev.Channel -eq 'dev' -and $dev.BuildNumber -eq 1) '开发版本必须可构建。'
    Assert-Throws { Get-NanoVideoBuildVersion $repo -RequireRelease } '没有符合'
    Assert-Throws { Get-NanoVideoBuildVersion $repo -Force } '显式'
    Assert-Throws { Get-NanoVideoBuildVersion $repo -Version '1.2.3' } '四段'
    foreach ($bad in 'rel/beta/01.2.3.4','rel/stable/1.2.65535.4','rel/BETA/1.2.3.4','rel/stable/0.0.0.65535')
    {
        Assert-Throws { Get-NanoVideoBuildVersion $repo -Tag $bad -Force } '无效标签'
    }
    $beta = 'rel/beta/1.2.3.4'
    $stable = 'rel/stable/1.2.3.5'
    $test = Get-NanoVideoBuildVersion $repo -Tag $beta -Force -Version '1.2.3.4'
    Assert-Condition ($test.IsTestPackage -and $test.ProductVersion -eq '1.2.3-beta.4' -and $test.FileVersion -eq '1.2.3.1') '测试包版本映射错误。'
    Assert-Condition (!(Invoke-CheckedTool git @('-C',$repo,'tag'))) '不得创建测试标签。'
    $null = Invoke-CheckedTool git @('-C',$repo,'-c','tag.gpgSign=false','tag',$beta)
    $release = Get-NanoVideoBuildVersion $repo -RequireRelease
    Assert-Condition (!$release.IsTestPackage -and $release.ReleaseTag -eq $beta) '未选择唯一标签。'
    $null = Invoke-CheckedTool git @('-C',$repo,'-c','tag.gpgSign=false','tag',$stable)
    Assert-Throws { Get-NanoVideoBuildVersion $repo -RequireRelease } '多个'
    Assert-Throws { Get-NanoVideoBuildVersion $repo -Version '1.2.3.4' -Tag $stable } '不匹配'
    $release = Get-NanoVideoBuildVersion $repo -Tag $stable
    Assert-Condition ($release.ProductVersion -eq '1.2.3' -and $release.ReleaseSequence -eq 5 -and $release.AssemblyVersion -eq '1.2.3.0') '正式版本映射错误。'
    $null = Invoke-CheckedTool git $commit
    Assert-Throws { Get-NanoVideoBuildVersion $repo -Tag $stable -Force } '其他提交'
    $null = Invoke-CheckedTool git @('clone','-q','--no-local','--depth','1',$repo,"$root/shallow")
    Assert-Throws { Get-NanoVideoBuildVersion "$root/shallow" -Tag $beta -Force } '浅克隆'

    $stage = [IO.Directory]::CreateDirectory("$root/中文 目录").FullName
    $target = [IO.Directory]::CreateDirectory("$root/result").FullName
    Set-Content "$stage/app.dll" 'a'
    Merge-NanoVideoPayload $stage $target
    Merge-NanoVideoPayload $stage $target
    Set-Content "$stage/app.dll" 'b'
    Assert-Throws { Merge-NanoVideoPayload $stage $target } '同名'
    @{ Files = Get-NanoVideoFileMap $target } | ConvertTo-Json | Set-Content "$target/manifest.json"
    Test-NanoVideoPackage $target 'manifest.json'
    Set-Content "$target/app.dll" 'changed'
    Assert-Throws { Test-NanoVideoPackage $target 'manifest.json' } '摘要不符'

    foreach ($name in 'Desktop','Scripting','Export.Worker') { Set-Content "$stage/NanoVideo.$name.exe" 'fixture' }
    $installerArgs = @{
        RepositoryRoot = $script:RepositoryRoot
        PayloadDirectory = $stage
        PublishDirectory = $target
        ProductVersion = $test.ProductVersion
        FileVersion = $test.FileVersion
        RuntimeIdentifier = 'win-x64'
        NsisCompiler = 'makensis'
    }
    Assert-Throws { New-NanoVideoWindowsInstaller @installerArgs -WhatIf } 'NanoVideo.Mcp.exe'
    [void][IO.Directory]::CreateDirectory("$stage/mcp")
    Set-Content "$stage/mcp/NanoVideo.Mcp.exe" 'fixture'
    Assert-Throws { New-NanoVideoWindowsInstaller @installerArgs -WhatIf } 'SKILL.md'
    [void][IO.Directory]::CreateDirectory("$stage/Skills/nanovideo-mcp")
    Set-Content "$stage/Skills/nanovideo-mcp/SKILL.md" 'fixture'
    Assert-Throws { New-NanoVideoWindowsInstaller @installerArgs -WhatIf } 'compiler-sdk.json'
    Set-Content "$stage/compiler-sdk.json" 'fixture'
    [void][IO.Directory]::CreateDirectory("$stage/dotnet")
    Set-Content "$stage/dotnet/dotnet.exe" 'fixture'
    $compiler = Find-NanoVideoCommand makensis
    if ($compiler)
    {
        $installerArgs.NsisCompiler = $compiler
        $file = New-NanoVideoWindowsInstaller @installerArgs
        Assert-NonemptyFile $file
        $resources = [Text.Encoding]::Unicode.GetString([IO.File]::ReadAllBytes($file))
        Assert-Condition ($resources.Contains($test.ProductVersion) -and $resources.Contains($test.FileVersion)) 'NSIS 未传递产品版本或文件版本。'
    }
    Write-Host '通过平台、SDK、版本、依赖合并和发布摘要检查。'
}
finally { $temporary.Delete($true) }

# Exercise decoded content independently of filename and hash checks.
$generic = @{
    Path = 'Assets/Effects/Generic.nvgraph'
    Nodes = @(@{
        Kind = 'GroupedBars'
        AssetId = $null
        Settings = @{ Speed = '300'; SwitchTime = '0' }
        GroupScheme = @{ Groups = @(@{ Name = 'Lead'; MinimumColumns = 6 }); Assignments = @() }
    })
}
Assert-NanoVideoResourceContent $generic 'generic'
Assert-NanoVideoResourceContent @{ Strings = @{ Assets = 'Assets'; Path = 'Path' } } 'language' -Language
Assert-Throws { Assert-NanoVideoResourceContent @{ Nodes = @(@{ Kind = 'MarchBars' }) } 'legacy' } '旧版专用标识'
Assert-Throws { Assert-NanoVideoResourceContent @{ GroupScheme = @{ Assignments = @(@{ TrackNames = @('A') }) } } 'bound' } '工程素材绑定'
Assert-Throws { Assert-NanoVideoResourceContent @{ Path = '../local/clip.mov' } 'external' } '外部路径'
Assert-Throws { Assert-NanoVideoResourceContent @{ Source = 'var input = "C:\Users\fixture\local";' } 'script' } '个人路径'
