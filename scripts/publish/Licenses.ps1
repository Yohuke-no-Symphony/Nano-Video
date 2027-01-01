function Copy-NanoVideoNugetLicenses
{
    param([string] $Destination, [string] $ManagedDirectory)
    $packages = @{}
    foreach ($module in 'Desktop','Export.Worker','Scripting','Rendering','Mcp','Mcp.Protocol')
    {
        $assets = Get-Content -LiteralPath "$ManagedDirectory/obj/NanoVideo.$module/project.assets.json" -Raw | ConvertFrom-Json -AsHashtable -Depth 100
        foreach ($key in $assets.libraries.Keys)
        {
            $item = $assets.libraries[$key]
            if ($item.type -ne 'package' -or $packages.ContainsKey($key)) { continue }
            $directory = $assets.packageFolders.Keys | ForEach-Object { Join-Path $_ $item.path } | Where-Object { [IO.Directory]::Exists($_) } | Select-Object -First 1
            if (!$directory) { throw "找不到依赖 $key 所在目录。" }
            $spec = Get-ChildItem -LiteralPath $directory -Filter '*.nuspec' -File | Select-Object -First 1
            [xml]$xml = Get-Content -LiteralPath $spec.FullName -Raw
            $metadata = $xml.package.metadata
            $license = $metadata.SelectSingleNode("*[local-name()='license']")
            $notices = @(Get-ChildItem -LiteralPath $directory -File | Where-Object Name -Match '^(LICEN[CS]E|COPYING|NOTICE|THIRD[-_ ]?PARTY[-_ ]?NOTICES)([._-].*)?$')
            if ($key.StartsWith('MonoGame.Tool.Dxc/') -and $IsWindows)
            {
                $notices += Get-ChildItem -LiteralPath "$directory/binaries/windows-x64" -File -Filter 'LICENSE-*.txt'
            }
            if (!$notices.Count -and !$license) { throw "$key 缺少许可证说明。" }
            $target = [IO.Directory]::CreateDirectory("$Destination/$key").FullName
            if ($license -and $license.GetAttribute('type') -eq 'file')
            {
                $declared = [IO.Path]::GetFullPath("$directory/$($license.InnerText)")
                if (![IO.Path]::GetRelativePath($directory, $declared).StartsWith('..'))
                {
                    Assert-NonemptyFile $declared
                    $notices += Get-Item -LiteralPath $declared
                }
                else { throw "无效的 NuGet 许可文件 $declared" }
            }
            foreach ($file in $notices | Sort-Object FullName -Unique)
            {
                Assert-NonemptyFile $file.FullName
                [IO.File]::Copy($file.FullName, "$target/$($file.Name)")
            }
            $packages[$key] = [ordered]@{
                Authors = $metadata.authors
                Copyright = $metadata.SelectSingleNode("*[local-name()='copyright']")?.InnerText
                License = ${license}?.InnerText
                Url = $metadata.SelectSingleNode("*[local-name()='licenseUrl']")?.InnerText
            }
        }
    }
    $packages | ConvertTo-Json -Depth 6 | Set-Content "$Destination/packages.json" -Encoding utf8NoBOM
    Copy-Item "$script:RepositoryRoot/scripts/publish/licenses/MIT.txt" $Destination
    Copy-Item "$script:RepositoryRoot/scripts/publish/licenses/Apache-2.0.txt" $Destination
    foreach ($package in 'Microsoft.Extensions.AI.Abstractions','ModelContextProtocol','ModelContextProtocol.Core',
        'ModelContextProtocol.AspNetCore','Tomlyn','YamlDotNet')
    {
        $keys = @($packages.Keys -like "$package/*")
        if (!$keys.Count) { throw "缺少 MCP 相关依赖 $package 的许可。" }
        foreach ($key in $keys)
        {
            $version = $key.Split('/')[1]
            $name = if ($package -like 'ModelContextProtocol*') { 'ModelContextProtocol' } else { $package }
            $notice = "$script:RepositoryRoot/scripts/publish/licenses/mcp-dependencies/LICENSE-$name-$version.txt"
            Assert-NonemptyFile $notice
            Copy-Item -LiteralPath $notice -Destination "$Destination/$key"
            Assert-MatchingFile $notice "$Destination/$key/$([IO.Path]::GetFileName($notice))"
        }
    }
    foreach ($package in 'MonoGame.Tool.Dxc','Silk.NET.Vulkan.SwiftShader.Native','Silk.NET.MoltenVK.Native')
    {
        if ($IsWindows -and $package -eq 'Silk.NET.MoltenVK.Native') { continue }
        if (!($packages.Keys -like "$package/*")) { throw "缺少 HLSL 运行库许可 $package" }
    }
}

function Copy-NanoVideoLicenses
{
    param([object] $Environment, [string] $Destination, [string] $ManagedDirectory)
    $notices = [IO.Directory]::CreateDirectory("$Destination/licenses").FullName
    if ($IsWindows)
    {
        foreach ($name in 'LICENSE','third-party-programs.txt')
        {
            Assert-NonemptyFile "$notices/onevpl/$name"
        }
    }
    foreach ($name in 'LICENSE','THIRD-PARTY-NOTICES.md','THIRD-PARTY-NOTICES.zh-CN.md','native/sdk-dependencies.json','native/ffmpeg-toolchain.json')
    {
        $source = "$script:RepositoryRoot/$name"
        Copy-Item -LiteralPath $source -Destination $Destination
        Assert-MatchingFile $source "$Destination/$([IO.Path]::GetFileName($name))"
    }
    $manifest = Get-NanoVideoDependencyManifest
    $sdk = $Environment.Sdk
    $names = if ($IsWindows) { @('ffmpeg','msvc-runtime') } else { @('ffmpeg') + $manifest.packages.ffmpeg.dependencies }
    foreach ($name in $names)
    {
        $root = switch ($name)
        {
            'ffmpeg' { $sdk }
            'msvc-runtime' { $Environment.Crt }
            default { [IO.Path]::GetFullPath("$sdk/../../$name/$($manifest.packages[$name].version)") }
        }
        $sources = @("$sdk/share/licenses/$name", "$root/share/licenses/$name")
        if ($name -eq 'ffmpeg' -and $IsWindows) { $sources += "$sdk/share/licenses/ffmpeg-windows" }
        $directory = $sources | Where-Object { [IO.Directory]::Exists($_) } | Select-Object -First 1
        $target = [IO.Directory]::CreateDirectory("$notices/$name").FullName
        if ($directory)
        {
            foreach ($file in Get-ChildItem -LiteralPath $directory -File -Recurse)
            {
                $path = Join-Path $target ([IO.Path]::GetRelativePath($directory, $file.FullName))
                [void][IO.Directory]::CreateDirectory((Split-Path $path))
                [IO.File]::Copy($file.FullName, $path)
            }
        }
        elseif ([IO.Directory]::Exists($root))
        {
            Get-ChildItem -LiteralPath $root -File | Where-Object Name -Match '^(LICEN[CS]E|NOTICE|COPYING|README)([._-].*)?$' | Copy-Item -Destination $target
        }
        if (!@(Get-ChildItem -LiteralPath $target -File -Recurse | Where-Object { $_.Name -match '^(LICEN[CS]E|COPYING)([._-].*)?$' -and $_.Length }).Count)
        {
            throw "$name 缺少许可文件。请检查 $root/share/licenses 或自定义 SDK 的 share/licenses/$name。"
        }
    }
    Copy-NanoVideoNugetLicenses "$notices/nuget" $ManagedDirectory
}
