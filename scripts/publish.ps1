#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [Alias('Rid')]
    [ValidateSet('osx-arm64', 'win-x64')]
    [string] $RuntimeIdentifier,

    [string] $OutputDirectory = (Join-Path $PSScriptRoot '../artifacts/releases'),
    [string] $ToolsDirectory
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Invoke-PublishTool {
    param([string] $Executable, [string[]] $Arguments)
    & $Executable @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "$Executable 退出，错误码 $LASTEXITCODE。"
    }
}

function Assert-File {
    param([string] $Path)
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf) -or (Get-Item -LiteralPath $Path).Length -eq 0) {
        throw "缺少发布文件 $Path"
    }
}

function Assert-WindowsX64 {
    param([string] $Path, [switch] $CheckMediaImports)
    $reader = [Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($Path))
    try {
        if ($reader.PEHeaders.CoffHeader.Machine -ne 'Amd64') {
            throw "需要 Windows x64 文件 $Path"
        }
        if (-not $CheckMediaImports) {
            return
        }
        # 交叉发布时无法启动 Windows 工具，读取 IMAGE_IMPORT_DESCRIPTOR 中的 DLL 名称。
        $table = $reader.PEHeaders.PEHeader.ImportTableDirectory
        if ($table.Size -eq 0) {
            return
        }
        $imports = $reader.GetSectionData($table.RelativeVirtualAddress).GetReader(0, $table.Size)
        while ($imports.RemainingBytes -ge 20) {
            $imports.Offset += 12
            $nameAddress = $imports.ReadInt32()
            if (-not $nameAddress) {
                break
            }
            $imports.Offset += 4
            $data = $reader.GetSectionData($nameAddress).GetReader()
            while ($data.ReadByte() -ne 0) { }
            $length = $data.Offset - 1
            $data.Offset = 0
            $name = $data.ReadUTF8($length)
            if ($name -match '^(av(codec|device|filter|format|util)|sw(resample|scale)|postproc|SDL[23])(-\d+)?\.dll$') {
                Assert-File (Join-Path ([IO.Path]::GetDirectoryName($Path)) $name)
            }
        }
    }
    finally {
        $reader.Dispose()
    }
}

function Copy-ToolNotices {
    param([string] $From, [string] $To)
    foreach ($file in Get-ChildItem -LiteralPath $From -File) {
        if ($file.Name -match '^(COPYING|LICEN[CS]E|NOTICE|README)([.-].*)?$') {
            [void][IO.Directory]::CreateDirectory($To)
            [IO.File]::Copy($file.FullName, (Join-Path $To $file.Name), $true)
        }
    }
}

function Get-MachDependencies {
    param([string] $Path)
    # dylib 的第一条路径是自身的安装名。
    $skip = if ($Path.EndsWith('.dylib')) { 2 } else { 1 }
    $lines = Invoke-PublishTool 'otool' @('-L', $Path)
    foreach ($line in $lines | Select-Object -Skip $skip) {
        if ($line -match '^\s*(.+) \(compatibility version' -and
            -not $line.TrimStart().StartsWith('/usr/lib/') -and
            -not $line.TrimStart().StartsWith('/System/')) {
            $Matches[1]
        }
    }
}

function Copy-MacTools {
    param([string] $From, [string] $To, [string] $Notices)
    $origins = @{}
    $queue = [Collections.Generic.Queue[string]]::new()
    foreach ($name in 'ffmpeg', 'ffprobe', 'ffplay') {
        $queue.Enqueue((Join-Path $From $name))
    }
    while ($queue.Count -gt 0) {
        $path = $queue.Dequeue()
        $name = [IO.Path]::GetFileName($path)
        $source = Invoke-PublishTool 'realpath' @($path)
        if ($origins.ContainsKey($name)) {
            if ($origins[$name] -cne $source) {
                throw "多个动态库共享同一个目标名称 $name"
            }
            continue
        }
        $origins[$name] = $source
        $target = Join-Path $To $name
        [IO.File]::Copy($source, $target)
        Invoke-PublishTool 'chmod' @('u+wx', $target)
        Invoke-PublishTool 'lipo' @($target, '-verify_arch', 'arm64')
        if ($source -match '^(.+)/Cellar/([^/]+)/([^/]+)/(?:bin|lib)/') {
            $prefix = $Matches[1]
            $formula = $Matches[2]
            $version = $Matches[3]
            Copy-ToolNotices "$prefix/Cellar/$formula/$version" "$Notices/$formula-$version"
            # sdl2-compat 通过 dlopen 加载 SDL3，该库不在 otool -L 的列表中。
            if ($formula -eq 'sdl2-compat') {
                $queue.Enqueue("$prefix/opt/sdl3/lib/libSDL3.dylib")
            }
        }
        $edits = @()
        if ($name.EndsWith('.dylib')) {
            $edits += @('-id', "@loader_path/$name")
        }
        foreach ($dependency in Get-MachDependencies $source) {
            $leaf = [IO.Path]::GetFileName($dependency)
            $next = $dependency
            if ($dependency.StartsWith('@')) {
                $next = $dependency.Replace('@loader_path', [IO.Path]::GetDirectoryName($source)).Replace('@executable_path', $From)
                if (-not [IO.File]::Exists($next)) {
                    $next = Join-Path $From $leaf
                }
            }
            Assert-File $next
            $queue.Enqueue($next)
            if ($dependency -cne "@loader_path/$leaf") {
                $edits += @('-change', $dependency, "@loader_path/$leaf")
            }
        }
        if ($edits.Count) {
            Invoke-PublishTool 'install_name_tool' ($edits + $target)
        }
        Invoke-PublishTool 'codesign' @('--force', '--sign', '-', '--timestamp=none', $target)
    }
    foreach ($name in $origins.Keys) {
        foreach ($dependency in Get-MachDependencies (Join-Path $To $name)) {
            if (-not $dependency.StartsWith('@loader_path/')) {
                throw "工具 $name 仍依赖外部库 $dependency"
            }
            Assert-File (Join-Path $To ([IO.Path]::GetFileName($dependency)))
        }
    }
}

function Copy-MediaTools {
    param([string] $Root, [string] $To, [bool] $Mac)
    $bin = if (Test-Path -LiteralPath "$Root/bin" -PathType Container) { "$Root/bin" } else { $Root }
    $extension = if ($Mac) { '' } else { '.exe' }
    foreach ($name in 'ffmpeg', 'ffprobe', 'ffplay') {
        Assert-File (Join-Path $bin "$name$extension")
    }
    [void][IO.Directory]::CreateDirectory($To)
    # 含版本号的许可目录位于 Resources，避免 codesign 将它识别为嵌套代码包。
    $notices = if ($Mac) { [IO.Path]::GetFullPath("$To/../../Resources/licenses") } else { $To }
    Copy-ToolNotices $Root $notices
    if ([IO.Path]::GetFileName($bin) -eq 'bin') {
        Copy-ToolNotices ([IO.Path]::GetDirectoryName($bin)) $notices
    }
    if ($Mac) {
        Copy-MacTools $bin $To $notices
    }
    else {
        foreach ($file in Get-ChildItem -LiteralPath $bin -File) {
            if ($file.Name -in 'ffmpeg.exe', 'ffprobe.exe', 'ffplay.exe' -or $file.Extension -eq '.dll') {
                [IO.File]::Copy($file.FullName, (Join-Path $To $file.Name))
            }
        }
        foreach ($file in Get-ChildItem -LiteralPath $To -File) {
            if ($file.Extension -in '.exe', '.dll') {
                Assert-WindowsX64 $file.FullName -CheckMediaImports
            }
        }
    }
}

function Test-Payload {
    param([string] $Path, [bool] $Mac, [bool] $Bundled)
    $extension = if ($Mac) { '' } else { '.exe' }
    $native = if ($Mac) {
        'libAvaloniaNative.dylib', 'libSkiaSharp.dylib', 'libHarfBuzzSharp.dylib', 'libcoreclr.dylib', 'libhostfxr.dylib'
    }
    else {
        'libSkiaSharp.dll', 'libHarfBuzzSharp.dll', 'coreclr.dll', 'hostfxr.dll'
    }
    foreach ($file in $native) {
        $library = Join-Path $Path $file
        Assert-File $library
        if ($Mac) {
            Invoke-PublishTool 'lipo' @($library, '-verify_arch', 'arm64')
        }
        else {
            Assert-WindowsX64 $library
        }
    }
    foreach ($file in 'AvaloniaEdit.dll', 'Microsoft.CodeAnalysis.CSharp.dll', 'Microsoft.CodeAnalysis.dll',
        'System.Private.CoreLib.dll', 'System.Runtime.dll', 'System.Collections.dll', 'System.Linq.dll',
        'System.Console.dll', 'System.Threading.dll', 'i18n/zh-CN.json', 'i18n/en-US.json', 'i18n/ja-JP.json') {
        Assert-File (Join-Path $Path $file)
    }
    foreach ($module in 'Desktop', 'Scripting', 'Application', 'Core', 'Export', 'Graph', 'Media', 'Rendering', 'Timeline') {
        Assert-File (Join-Path $Path "VisualMusic.$module.dll")
    }
    foreach ($module in 'Desktop', 'Scripting') {
        $entry = Join-Path $Path "VisualMusic.$module$extension"
        Assert-File $entry
        Assert-File "$Path/VisualMusic.$module.deps.json"
        $runtime = Get-Content -Raw -LiteralPath "$Path/VisualMusic.$module.runtimeconfig.json" | ConvertFrom-Json
        if ('Microsoft.NETCore.App' -notin $runtime.runtimeOptions.includedFrameworks.name) {
            throw "VisualMusic.$module 未包含 .NET 运行时。"
        }
        if ($Mac) {
            Invoke-PublishTool 'lipo' @($entry, '-verify_arch', 'arm64')
        }
        else {
            Assert-WindowsX64 $entry
        }
    }
    $canRun = if ($Mac) {
        $IsMacOS -and [Runtime.InteropServices.RuntimeInformation]::OSArchitecture -eq 'Arm64'
    }
    else {
        $IsWindows
    }
    if ($canRun) {
        $worker = Join-Path $Path "VisualMusic.Scripting$extension"
        $request = '{"Source":"return frame.TimeSeconds + energy;","Frame":{"FrameIndex":30,"FrameRate":{"Numerator":60,"Denominator":1}},"Energy":1.25}'
        $response = $request | & $worker --script-worker
        if ($LASTEXITCODE -ne 0 -or -not $response) {
            throw '发布包中的工作进程未能返回结果。'
        }
        $result = $response | ConvertFrom-Json
        if (-not $result.Success -or $result.Value -ne 1.75) {
            throw "发布包工作进程自检失败。$response"
        }
        if ($Bundled) {
            foreach ($tool in 'ffmpeg', 'ffprobe', 'ffplay') {
                Invoke-PublishTool "$Path/tools/$tool$extension" @('-version') | Out-Null
            }
            $encoders = Invoke-PublishTool "$Path/tools/ffmpeg$extension" @('-hide_banner', '-encoders')
            foreach ($required in 'libx264', 'libx265', 'aac') {
                if (-not ($encoders -match "\s$required\s")) {
                    throw "当前 FFmpeg 缺少导出编码器 $required"
                }
            }
        }
        Write-Host '工作进程已编译并执行自检代码。'
    }
    else {
        Write-Warning '当前系统无法运行目标程序，仅完成文件、架构及运行时配置检查。'
    }
}

$root = Split-Path -Parent $PSScriptRoot
$mac = $RuntimeIdentifier -eq 'osx-arm64'
if ($mac -and -not $IsMacOS) {
    throw 'macOS 应用需在 macOS 下完成签名和归档。'
}
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$tools = if ($ToolsDirectory) { (Get-Item -LiteralPath $ToolsDirectory).FullName } else { '' }
$name = "VisualMusic-$RuntimeIdentifier"
$destination = Join-Path $output $name
if ((Test-Path -LiteralPath $destination) -or (Test-Path -LiteralPath "$destination.zip")) {
    throw "发布目标已存在，请选择新的 -OutputDirectory。$destination"
}
$work = Join-Path $output ('.publish-' + [Guid]::NewGuid().ToString('N'))
$folder = Join-Path $work $name
$bundle = Join-Path $folder 'Visual Music.app'
$payload = if ($mac) { "$bundle/Contents/MacOS" } else { $folder }
Push-Location -LiteralPath $root
try {
    [void][IO.Directory]::CreateDirectory($payload)
    Invoke-PublishTool 'dotnet' @('publish', 'src/VisualMusic.Desktop/VisualMusic.Desktop.csproj',
        '-c', 'Release', '-r', $RuntimeIdentifier, '--self-contained', 'true',
        '-p:PublishSingleFile=false', '-p:PublishTrimmed=false', '-p:PublishAot=false',
        '-p:DebugSymbols=false', '-p:DebugType=None', '-o', $payload)
    foreach ($category in 'Templates', 'NodeGroups') {
        $source = Join-Path $root "$category/Builtin"
        $pattern = if ($category -eq 'Templates') { '*.vmusic' } else { '*.json' }
        $items = @(Get-ChildItem -LiteralPath $source -File -Filter $pattern -ErrorAction SilentlyContinue)
        if (-not $items.Count) {
            throw "缺少内置资源 $category/Builtin/$pattern，无法发布。"
        }
        foreach ($item in $items) {
            Assert-File $item.FullName
            $copy = Join-Path $payload "$category/Builtin/$($item.Name)"
            Assert-File $copy
            if ((Get-FileHash -LiteralPath $item.FullName).Hash -ne (Get-FileHash -LiteralPath $copy).Hash) {
                throw "内置资源复制后内容不一致。$copy"
            }
        }
    }
    $presets = @(Get-ChildItem -LiteralPath (Join-Path $root 'Presets/Transitions') -File -Filter '*.vmgraph')
    $ids = [Collections.Generic.HashSet[Guid]]::new()
    if ($presets.Count -ne 30) {
        throw '内置转场应包含完整的 30 个图文件。'
    }
    foreach ($preset in $presets) {
        $graph = Get-Content -LiteralPath $preset.FullName -Raw -Encoding UTF8 | ConvertFrom-Json
        $id = [Guid]$graph.Id
        if ($id -eq [Guid]::Empty -or -not $ids.Add($id) -or $graph.Kind -ne 3) {
            throw "无效或重复的内置转场 $($preset.Name)"
        }
        $copy = Join-Path $payload "Presets/Transitions/$($preset.Name)"
        Assert-File $copy
        if ((Get-FileHash -LiteralPath $preset.FullName).Hash -ne (Get-FileHash -LiteralPath $copy).Hash) {
            throw "内置转场复制后内容不一致。$copy"
        }
    }
    if ($tools) {
        Copy-MediaTools $tools "$payload/tools" $mac
    }
    else {
        Write-Warning '未打包 FFmpeg 工具。音频、试听与导出需另行配置。'
    }
    if ($mac) {
        [void][IO.Directory]::CreateDirectory("$bundle/Contents/Resources")
        $meta = [Diagnostics.FileVersionInfo]::GetVersionInfo("$payload/VisualMusic.Desktop.dll")
        $version = "$($meta.FileMajorPart).$($meta.FileMinorPart).$($meta.FileBuildPart)"
        @"
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>CFBundleIdentifier</key><string>org.visualmusic.desktop</string>
  <key>CFBundleName</key><string>Visual Music</string>
  <key>CFBundleDisplayName</key><string>Visual Music</string>
  <key>CFBundleExecutable</key><string>VisualMusic.Desktop</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>$version</string>
  <key>CFBundleVersion</key><string>$version</string>
  <key>NSHighResolutionCapable</key><true/>
</dict></plist>
"@ | Set-Content -LiteralPath "$bundle/Contents/Info.plist" -Encoding utf8NoBOM
        Invoke-PublishTool 'plutil' @('-lint', "$bundle/Contents/Info.plist")
        foreach ($native in Get-ChildItem -LiteralPath $payload -File -Filter '*.dylib') {
            Invoke-PublishTool 'codesign' @('--force', '--sign', '-', '--timestamp=none', $native.FullName)
        }
        Invoke-PublishTool 'codesign' @('--force', '--sign', '-', '--timestamp=none', "$payload/VisualMusic.Scripting")
        Invoke-PublishTool 'codesign' @('--force', '--deep', '--sign', '-', '--timestamp=none', $bundle)
        Invoke-PublishTool 'codesign' @('--verify', '--deep', '--strict', $bundle)
    }
    Test-Payload $payload $mac ([bool]$tools)
    $archive = "$folder.zip"
    if ($mac) {
        Invoke-PublishTool 'ditto' @('-c', '-k', '--sequesterRsrc', '--keepParent', $bundle, $archive)
    }
    else {
        [IO.Compression.ZipFile]::CreateFromDirectory($folder, $archive, [IO.Compression.CompressionLevel]::Optimal, $true)
    }
    Assert-File $archive
    [IO.Directory]::Move($folder, $destination)
    [IO.File]::Move($archive, "$destination.zip")
    Write-Host "$destination.zip"
}
finally {
    Pop-Location
    if ([IO.Directory]::Exists($work)) {
        [IO.Directory]::Delete($work, $true)
    }
}
