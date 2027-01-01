function Merge-NanoVideoPayload
{
    param([string] $Source, [string] $Destination)
    foreach ($file in Get-ChildItem -LiteralPath $Source -File -Recurse -Force)
    {
        $relative = [IO.Path]::GetRelativePath($Source, $file.FullName)
        $target = Join-Path $Destination $relative
        if ([IO.File]::Exists($target)) { Assert-MatchingFile $file.FullName $target }
        else
        {
            [void][IO.Directory]::CreateDirectory((Split-Path $target))
            [IO.File]::Copy($file.FullName, $target)
        }
    }
}

function Assert-NanoVideoResourceContent
{
    param([object] $Value, [string] $Name, [switch] $Language)
    if ($Value -is [string])
    {
        if ($Value.Replace('\','/') -match '(?:/(?:Users|Volumes|home)/|[A-Z]:/+Users/+)[^/\r\n"]+/')
        {
            throw "内置资源包含个人路径 $Name"
        }
        if ($Value -match '^(?:MarchBars|NodeKindMarchBars|Group(?:March|Suite)(?:Title)?|MarchGroups|SuiteGroups|InstrumentGroups)$')
        {
            throw "内置资源包含旧版专用标识 $Name"
        }
    }
    elseif ($Value -is [Collections.IDictionary])
    {
        foreach ($key in $Value.Keys)
        {
            $child = $Value[$key]
            if (!$Language -and (
                ($key -eq 'AssetId' -and $null -ne $child) -or
                ($key -in 'Assets','Assignments' -and $child) -or
                ($key -eq 'Path' -and $child -match '^(?:[A-Za-z]+:|[/\\])|(?:^|[/\\])\.\.(?:[/\\]|$)')))
            {
                throw "内置资源包含外部路径或工程素材绑定 $Name"
            }
            Assert-NanoVideoResourceContent $key $Name -Language:$Language
            Assert-NanoVideoResourceContent $child $Name -Language:$Language
        }
    }
    elseif ($Value -is [array])
    {
        foreach ($child in $Value) { Assert-NanoVideoResourceContent $child $Name -Language:$Language }
    }
}

function Test-NanoVideoResources
{
    param([string] $Payload)
    $ids = [Collections.Generic.HashSet[guid]]::new()
    $catalogs = @(
        @{ Source = 'templates/Builtin'; Directory = 'Templates/Builtin'; Filter = 'Builtin.*.nvproj'; Count = 12 },
        @{ Source = 'node-groups/Builtin'; Directory = 'NodeGroups/Builtin'; Filter = 'Builtin.*.json'; Count = 8 },
        @{ Source = 'presets/Transitions'; Directory = 'Presets/Transitions'; Filter = '*.nvgraph'; Count = 30; Kind = 3 },
        @{ Source = 'presets/Vfx'; Directory = 'Presets/Vfx'; Filter = '*.nvgraph'; Count = 3; Kind = 5 }
    )
    foreach ($catalog in $catalogs)
    {
        $dir = $catalog.Directory
        $items = @(Get-ChildItem -LiteralPath "$script:RepositoryRoot/$($catalog.Source)" -Filter $catalog.Filter -File)
        $shipped = @(Get-ChildItem -LiteralPath "$Payload/$dir" -File -Recurse -Force)
        if ($items.Count -ne $catalog.Count -or $shipped.Count -ne $catalog.Count)
        {
            throw "内置资源 $dir 应包含 $($catalog.Count) 个文件。"
        }
        foreach ($item in $items)
        {
            $path = "$Payload/$dir/$($item.Name)"
            Assert-MatchingFile $item.FullName $path
            $resource = Get-Content -LiteralPath $path -Raw | ConvertFrom-Json -AsHashtable
            Assert-NanoVideoResourceContent $resource $item.Name
            if ($item.Extension -eq '.nvgraph')
            {
                $id = [guid]$resource.Id
                if ($id -eq [guid]::Empty -or !$ids.Add($id) -or $resource.Kind -ne $catalog.Kind) { throw "无效或重复的内置图 $($item.Name)" }
            }
        }
    }
    $languages = 'zh-CN','en-US','ja-JP'
    if (@(Get-ChildItem -LiteralPath "$Payload/i18n" -File -Recurse -Force).Count -ne $languages.Count)
    {
        throw '发布目录中的语言包数量不符。'
    }
    $keys = $null
    foreach ($name in $languages)
    {
        $path = "$Payload/i18n/$name.json"
        Assert-MatchingFile "$script:RepositoryRoot/src/NanoVideo.Localization/Languages/$name.json" $path
        $pack = Get-Content -LiteralPath $path -Raw | ConvertFrom-Json -AsHashtable
        if ($pack.LanguageID -cne $name -or !$pack.Strings.Count -or
            $pack.Strings.Values.Where({ [string]::IsNullOrWhiteSpace($_) }, 'First').Count)
        {
            throw "语言包标识或文案无效 $name"
        }
        Assert-NanoVideoResourceContent $pack $name -Language
        if ($null -eq $keys) { $keys = [Collections.Generic.HashSet[string]]::new([string[]]$pack.Strings.Keys) }
        elseif (!$keys.SetEquals([string[]]$pack.Strings.Keys)) { throw "语言包键不一致 $name" }
    }
}

function Test-NanoVideoManagedPayload
{
    param([string] $Payload, [object] $BuildVersion)
    foreach ($file in 'AvaloniaEdit.dll','Microsoft.CodeAnalysis.CSharp.dll','Microsoft.CodeAnalysis.dll',
        'System.Private.CoreLib.dll','System.Runtime.dll','System.Collections.dll','System.Linq.dll','System.Console.dll','System.Threading.dll')
    {
        Assert-NonemptyFile "$Payload/$file"
    }
    Assert-MatchingFile "$script:RepositoryRoot/src/NanoVideo.Desktop/Automation/Skills/nanovideo-mcp/SKILL.md" "$Payload/Skills/nanovideo-mcp/SKILL.md"
    foreach ($font in 'NotoSansSC','NotoSerifSC')
    {
        Assert-MatchingFile "$script:RepositoryRoot/fonts/$font/$font.ttf" "$Payload/Fonts/$font/$font.ttf"
        Assert-MatchingFile "$script:RepositoryRoot/fonts/$font/OFL.txt" "$Payload/Fonts/$font/OFL.txt"
    }
    foreach ($file in 'Tomlyn.dll','YamlDotNet.dll','mcp/ModelContextProtocol.dll','mcp/ModelContextProtocol.Core.dll',
        'mcp/ModelContextProtocol.AspNetCore.dll','mcp/Microsoft.Extensions.AI.Abstractions.dll','mcp/System.Private.CoreLib.dll')
    {
        Assert-NonemptyFile "$Payload/$file"
    }
    foreach ($module in 'nano-video','nv-builtins','nv-compiler','nv-effects','nv-templates','nv-scripting','nv-application','nv-core',
        'nv-export','nv-graph','nv-media','nv-rendering','nv-timeline','nv-pipeline','nv-exporter','nv-media-interop','nv-localization','nv-mcp-protocol','nv-mcp')
    {
        $path = if ($module -eq 'nv-mcp') { "$Payload/mcp/nv-mcp.dll" } else { "$Payload/$module.dll" }
        Assert-NonemptyFile $path
        $info = [Diagnostics.FileVersionInfo]::GetVersionInfo($path)
        if ($info.FileVersion -ne $BuildVersion.FileVersion -or $info.ProductVersion -ne $BuildVersion.ProductVersion -or
            [Reflection.AssemblyName]::GetAssemblyName($path).Version.ToString() -ne $BuildVersion.AssemblyVersion)
        {
            throw "$path 版本不符，实际版本 $($info.FileVersion) / $($info.ProductVersion)。"
        }
    }
    $suffix = if ($IsWindows) { '.exe' } else { '' }
    Assert-MatchingFile "$Payload/nv-mcp-protocol.dll" "$Payload/mcp/nv-mcp-protocol.dll"
    foreach ($module in 'nano-video','nv-scripting','nv-exporter','nv-mcp')
    {
        $base = if ($module -eq 'nv-mcp') { "$Payload/mcp" } else { $Payload }
        Assert-NonemptyFile "$base/$module$suffix"
        Assert-NonemptyFile "$base/$module.deps.json"
        $runtime = Get-Content -LiteralPath "$base/$module.runtimeconfig.json" -Raw | ConvertFrom-Json
        if ('Microsoft.NETCore.App' -notin $runtime.runtimeOptions.includedFrameworks.name -or
            ($module -eq 'nv-mcp' -and 'Microsoft.AspNetCore.App' -notin $runtime.runtimeOptions.includedFrameworks.name))
        {
            throw "$module 未包含 .NET 运行时。"
        }
    }
    $request = '{"Source":"return frame.TimeSeconds + energy;","Frame":{"FrameIndex":30,"FrameRate":{"Numerator":60,"Denominator":1}},"Energy":1.25}'
    $response = $request | & "$Payload/nv-scripting$suffix" --script-worker
    if ($LASTEXITCODE -ne 0 -or !$response) { throw '脚本进程启动或编译失败。' }
    $result = ($response | ConvertFrom-Json).Result
    if (!$result.Success -or $result.Value -ne 1.75) { throw "脚本进程自检失败 $response" }
    $temp = [IO.Directory]::CreateDirectory((Join-Path ([IO.Path]::GetTempPath()) "nanovideo-probe-$([guid]::NewGuid())"))
    try
    {
        $compiler = Invoke-NanoVideoCommand "$Payload/nv-scripting$suffix" @('--compiler-probe') $temp.FullName @{
            DOTNET_ROOT = $null; DOTNET_HOST_PATH = $null; PATH = $temp.FullName; NANOVIDEO_PREFERENCES_DIRECTORY = $temp.FullName
        }
        if ($compiler.ExitCode -ne 0) { throw "内置 SDK 离线编译或脚本执行失败 $($compiler.Output)" }
    }
    finally { $temp.Delete($true) }
    $test = Invoke-NanoVideoCommand "$Payload/nv-exporter$suffix" @() $Payload
    if ($test.ExitCode -ne 2) { throw "导出进程入口自检失败 $($test.Output)" }
    $broker = Invoke-NanoVideoCommand "$Payload/mcp/nv-mcp$suffix" @('--version') $Payload
    if ($broker.ExitCode -ne 0 -or $broker.Output -cne $BuildVersion.ProductVersion)
    {
        throw "MCP 服务入口或版本自检失败 $($broker.Output)"
    }
}

function Test-NanoVideoShaderRuntime
{
    param([string] $Payload, [Collections.IDictionary] $Manifest)
    $decoding = @('nv_decode_create','nv_decode_open','nv_decode_read','nv_decode_forward','nv_decode_cancel','nv_decode_destroy')
    $rendering = @(
        'nv_hlsl_create','nv_hlsl_destroy','nv_hlsl_error','nv_hlsl_fields','nv_hlsl_compile','nv_hlsl_spirv',
        'nv_hlsl_enable_high_precision','nv_hlsl_configure','nv_hlsl_set_instances','nv_hlsl_set_buffer',
        'nv_hlsl_set_value','nv_hlsl_set_image','nv_hlsl_input_staging','nv_hlsl_set_sampler','nv_hlsl_bind_resource','nv_hlsl_draw',
        'nv_hlsl_reset','nv_hlsl_history_create','nv_hlsl_history_clone','nv_hlsl_history_destroy',
        'nv_hlsl_history_bytes','nv_hlsl_history_error','nv_hlsl_begin_frame','nv_hlsl_record','nv_hlsl_submit',
        'nv_hlsl_draw_image','nv_hlsl_submit_image','nv_hlsl_image_pixels','nv_hlsl_image_release',
        'nv_hlsl_end_frame'
    )
    $libraries = if ($IsMacOS)
    {
        @{
            'libnanovideo_media.dylib' = $decoding
            'libnanovideo_rendering.dylib' = $rendering
            'libMoltenVK.dylib' = @('vkGetInstanceProcAddr')
            'libvk_swiftshader.dylib' = @('vkGetInstanceProcAddr')
            'libdxcompiler.dylib' = @('DxcCreateInstance')
        }
    }
    else
    {
        @{
            'nanovideo_media.dll' = $decoding
            'nanovideo_rendering.dll' = $rendering
            'vk_swiftshader.dll' = @('vkGetInstanceProcAddr')
            'dxcompiler.dll' = @('DxcCreateInstance')
        }
    }
    foreach ($file in $libraries.Keys)
    {
        $path = "$Payload/$file"
        Assert-NonemptyFile $path
        $handle = [Runtime.InteropServices.NativeLibrary]::Load($path, [object].Assembly,
            [Runtime.InteropServices.DllImportSearchPath]::UseDllDirectoryForDependencies -bor
            [Runtime.InteropServices.DllImportSearchPath]::System32)
        try
        {
            foreach ($entry in $libraries[$file])
            {
                $null = [Runtime.InteropServices.NativeLibrary]::GetExport($handle, $entry)
            }
        }
        finally { [Runtime.InteropServices.NativeLibrary]::Free($handle) }
        $Manifest.Files[$file] = (Get-FileHash -LiteralPath $path).Hash
    }
}

function Test-NanoVideoNativeManifest
{
    param([string] $Payload, [object] $Environment, [string] $Configuration)
    $base = "$script:RepositoryRoot/artifacts/native/$($Environment.Rid)/$Configuration"
    Assert-MatchingFile "$base/native-manifest.json" "$Payload/native-manifest.json"
    $manifest = Get-Content -LiteralPath "$Payload/native-manifest.json" -Raw | ConvertFrom-Json -AsHashtable
    if ($manifest.Rid -ne $Environment.Rid -or $manifest.Configuration -ne $Configuration -or $manifest.Abi -ne 2 -or
        $manifest.Ffmpeg -ne $Environment.Toolchain.version -or $manifest.SdkLockSha256 -ne (Get-FileHash "$script:RepositoryRoot/native/sdk-dependencies.json").Hash)
    {
        throw '原生库清单与当前平台、配置或 SDK 不匹配。'
    }
    foreach ($name in $manifest.Files.Keys)
    {
        if ((Get-FileHash -LiteralPath "$Payload/$name").Hash -ne $manifest.Files[$name]) { throw "$name 与原生库清单的摘要不一致。" }
    }
    Test-NanoVideoShaderRuntime $Payload $manifest
    return $manifest
}

function Test-NanoVideoPlatform
{
    param([string] $Payload, [object] $Environment, [string] $SigningIdentity)
    if ($IsMacOS)
    {
        foreach ($name in 'libAvaloniaNative.dylib','libSkiaSharp.dylib','libHarfBuzzSharp.dylib','libcoreclr.dylib','libhostfxr.dylib')
        {
            Assert-NonemptyFile "$Payload/$name"
        }
        $binaries = @(Get-ChildItem -LiteralPath $Payload -File -Recurse | Where-Object {
            $_.Extension -eq '.dylib' -or $_.Name -in 'nano-video','nv-exporter','nv-scripting','nv-mcp','ffmpeg','ffprobe','createdump'
        })
        foreach ($file in $binaries)
        {
            $null = Invoke-CheckedTool lipo @($file.FullName, '-verify_arch', 'arm64')
            if ($file.Extension -eq '.dylib')
            {
                $id = Invoke-CheckedTool otool @('-arch', 'arm64', '-D', $file.FullName)
                if ($id -match '\n/')
                {
                    $null = Invoke-CheckedTool install_name_tool @('-id', "@loader_path/$($file.Name)", $file.FullName)
                }
            }
            foreach ($reference in Get-MacLibraryReferences $file.FullName)
            {
                if ($reference -notmatch '^@(loader_path|rpath|executable_path)/([^/]+)$') { throw "$file 包含外部依赖 $reference。" }
                Assert-NonemptyFile (Join-Path $file.DirectoryName $Matches[2])
            }
            if ($file.Name -ne 'nano-video')
            {
                Set-NanoVideoMacSignature $file.FullName $SigningIdentity
            }
        }
        Test-NanoVideoAbi "$Payload/libnanovideo_media.dylib"
    }
    else
    {
        foreach ($name in 'libSkiaSharp.dll','libHarfBuzzSharp.dll','coreclr.dll','hostfxr.dll','vcruntime140.dll','msvcp140.dll')
        {
            Assert-NonemptyFile "$Payload/$name"
        }
        foreach ($file in Get-ChildItem -LiteralPath $Payload -Recurse -File | Where-Object Extension -In '.exe','.dll')
        {
            foreach ($dependency in Get-WindowsImports $file.FullName)
            {
                Assert-NonemptyFile (Join-Path $file.DirectoryName $dependency)
            }
        }
        Test-NanoVideoAbi "$Payload/nanovideo_media.dll"
    }
    Assert-NanoVideoToolDirectory "$Payload/tools" $Environment.Toolchain
}

function Get-NanoVideoFileMap
{
    param([string] $Directory)
    $files = [ordered]@{}
    foreach ($file in Get-ChildItem -LiteralPath $Directory -File -Recurse -Force | Sort-Object FullName)
    {
        $key = [IO.Path]::GetRelativePath($Directory, $file.FullName).Replace('\','/')
        $files[$key] = (Get-FileHash -LiteralPath $file.FullName).Hash
    }
    return $files
}

function Test-NanoVideoPackage
{
    param([string] $Directory, [string] $ManifestName)
    $manifest = Get-Content -LiteralPath (Join-Path $Directory $ManifestName) -Raw | ConvertFrom-Json -AsHashtable
    $actual = Get-NanoVideoFileMap $Directory
    $actual.Remove($ManifestName)
    if ($actual.Count -ne $manifest.Files.Count -or !$actual.Count) { throw '发布清单文件数量不符。' }
    foreach ($key in $manifest.Files.Keys)
    {
        if ($actual[$key] -ne $manifest.Files[$key]) { throw "文件缺失或摘要不符 $key" }
    }
}

function Test-NanoVideoOfflineExport
{
    param([string] $Payload)
    $directory = [IO.Directory]::CreateDirectory((Join-Path ([IO.Path]::GetTempPath()) "nanovideo-export-$([guid]::NewGuid())"))
    try
    {
        $root = $directory.FullName
        $suffix = if ($IsWindows) { '.exe' } else { '' }
        $isolated = @{
            NANOVIDEO_FFMPEG = ''; NANOVIDEO_FFPROBE = ''; DYLD_LIBRARY_PATH = ''; DYLD_FALLBACK_LIBRARY_PATH = ''
            PATH = if ($IsWindows) { [Environment]::SystemDirectory } else { '/usr/bin:/bin' }
        }
        $ffmpeg = "$Payload/tools/ffmpeg$suffix"
        $ffprobe = "$Payload/tools/ffprobe$suffix"
        [void][IO.Directory]::CreateDirectory("$root/Assets")
        $source = "$root/Assets/source.mp4"
        $destination = "$root/export.mp4"
        $asset = [guid]::NewGuid()
        $timeline = [guid]::NewGuid()
        $frameRate = @{ Numerator = 12; Denominator = 1 }
        $clip = @{ Id = [guid]::NewGuid(); Name = 'Video'; Kind = 'Video'; AssetId = $asset; Start = 0; Duration = 0.25; IncludeAudio = $true }
        $track = @{ Id = [guid]::NewGuid(); Name = 'Track'; Kind = 'Standard'; Clips = @($clip) }
        $title = @{
            Id = [guid]::NewGuid(); Name = 'Title'; Kind = 'Text'; Start = 0; Duration = 0.25
            Text = @{ Content = '字 Aa'; FontSize = 18; Weight = 550 }
            Box = @{ Width = 64; Height = 64 }
        }
        $titles = @{ Id = [guid]::NewGuid(); Name = 'Titles'; Kind = 'Standard'; Clips = @($title) }
        $sequence = @{
            Id = $timeline; Name = 'Timeline'; Path = ''; Width = 64; Height = 64; FrameRate = $frameRate
            Export = @{ EncodeMode = 'Cpu'; DecodeMode = 'Cpu'; CopyCompatibleAudio = $false }
            Sequence = @{ Tracks = @($titles, $track) }
        }
        $document = @{
            FormatVersion = 1; Name = 'Smoke'; TimelineId = $timeline; Width = 64; Height = 64; FrameRate = $frameRate
            Assets = @(@{ Id = $asset; Kind = 'Video'; Path = 'Assets/source.mp4' })
            Timelines = @($sequence)
        }
        @{ Id = $asset; Kind = 'Media' } | ConvertTo-Json | Set-Content "$source.meta" -Encoding utf8NoBOM
        $document | ConvertTo-Json -Depth 15 | Set-Content "$root/test.nvproj" -Encoding utf8NoBOM
        $inputOptions = @('-v','error','-f','lavfi','-i','color=c=blue:s=64x64:r=12','-f','lavfi','-i',
            'anullsrc=r=48000:cl=stereo','-t','0.25','-pix_fmt','yuv420p','-c:v','libx264','-c:a','aac',$source)
        $commands = @(
            @{ Binary = $ffmpeg; Options = $inputOptions },
            @{ Binary = "$Payload/nano-video$suffix"; Options = @('--export', "$root/test.nvproj", $destination) },
            @{ Binary = $ffmpeg; Options = @('-v','error','-xerror','-i',$destination,'-f','null','-') },
            @{ Binary = $ffprobe; Options = @('-v','error','-show_streams','-of','json',$destination) }
        )
        foreach ($command in $commands)
        {
            $result = Invoke-NanoVideoCommand $command.Binary $command.Options $root $isolated
            if ($result.ExitCode -ne 0) { throw "离线导出自检失败 $($command.Binary) $($result.Output)" }
        }
        $streams = ($result.Output | ConvertFrom-Json).streams
        if ($streams.Count -ne 2 -or $streams[0].codec_name -ne 'h264' -or $streams[0].nb_frames -ne '3' -or
            $streams[1].codec_name -ne 'aac' -or $streams[1].channels -ne 2)
        {
            throw "离线导出的流或帧数异常 $($result.Output)"
        }
        Write-Host '随包工具与独立进程离线导出成功，H.264 三帧、AAC 双声道。'
    }
    finally { $directory.Delete($true) }
}
