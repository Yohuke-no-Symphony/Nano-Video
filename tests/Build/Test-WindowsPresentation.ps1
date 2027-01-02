# Run in an interactive Windows desktop. Build the native Release dependencies first,
# or supply a previously published win-x64 probe with the matching .NET SDK on PATH.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('qsv','intel_mf','nvenc','amf')][string] $Backend,
    [string] $ProbeDirectory,
    [string] $OutputDirectory = 'artifacts/gpu-validation',
    [switch] $PackageOnly,
    [switch] $CompareParticles,
    [switch] $Quick
)

$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw '此测试需要 Windows 交互桌面。' }
$run = [IO.Directory]::CreateDirectory((Join-Path $OutputDirectory "presentation-$Backend-$([guid]::NewGuid().ToString('N'))")).FullName
if (!$ProbeDirectory)
{
    $ProbeDirectory = Join-Path $run 'build'
    Push-Location "$PSScriptRoot/../.."
    try
    {
        dotnet publish tests/NanoVideo.Desktop.Ui.Tests -c Release -r win-x64 --self-contained false `
            -p:NanoVideoPlaybackProbe=true -p:DebugType=None -o $ProbeDirectory
        if ($LASTEXITCODE) { throw '探针编译失败。' }
    }
    finally { Pop-Location }
}
$root = (Resolve-Path $ProbeDirectory).Path
$probe = Join-Path $root 'NanoVideo.Desktop.Ui.Tests.dll'
foreach ($path in $probe,"$root/nanovideo_rendering.dll","$root/nanovideo_media.dll","$root/dxcompiler.dll")
{
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "缺少运行文件 $path" }
}

if ($PackageOnly)
{
    # Only published binaries, runtime manifests, bundled graphs and languages.
    # Use a clean publish directory. Keep the SDK and local test inputs out of the archive.
    $archive = Join-Path $run 'presentation-win-x64.zip'
    $files = @(
        Get-ChildItem $root -File | Where-Object Name -match '\.(dll|exe|deps\.json|runtimeconfig\.json)$'
        Get-ChildItem "$root/EditorSdk" -File -Filter '*.dll'
        foreach ($preset in Get-ChildItem "$PSScriptRoot/../../presets" -Recurse -File -Filter '*.nvgraph')
        {
            $relative = [IO.Path]::GetRelativePath((Resolve-Path "$PSScriptRoot/../../presets").Path, $preset.FullName)
            $item = Get-Item -LiteralPath (Join-Path "$root/Presets" $relative)
            if ((Get-FileHash $item).Hash -ne (Get-FileHash $preset).Hash) { throw "预设与仓库不符 $relative" }
            $item
        }
        foreach ($locale in 'zh-CN','ja-JP','en-US') { Get-Item "$root/i18n/$locale.json" }
    )
    $zip = [IO.Compression.ZipFile]::Open($archive, [IO.Compression.ZipArchiveMode]::Create)
    try
    {
        foreach ($file in $files)
        {
            $entry = [IO.Path]::GetRelativePath($root, $file.FullName).Replace('\','/')
            if ($file.LinkType -or $entry.StartsWith('../')) { throw "无效的打包路径 $entry" }
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file.FullName, $entry) | Out-Null
        }
    }
    finally { $zip.Dispose() }
    Get-FileHash $archive
    return
}

$settings = @{
    NANOVIDEO_GPU_PIPELINE = '1'
    NANOVIDEO_TEST_GPU_BACKEND = $Backend.ToLowerInvariant()
    NANOVIDEO_TEST_POINTER = $null
    NANOVIDEO_TEST_NO_PROFILE = $null
    NANOVIDEO_D3D11_DIRECT_OUTPUT = '1'
    NANOVIDEO_D3D11_IMPORT_CACHE = '1'
    NANOVIDEO_TEST_WIN32_COMPOSITION = $null
    NANOVIDEO_PLAYBACK_EVIDENCE = $null
}
$previous = @{}
$results = [ordered]@{}
function Invoke-PresentationProbe([string]$Name, [string[]]$Options)
{
    $folder = [IO.Directory]::CreateDirectory((Join-Path $run $Name)).FullName
    $env:NANOVIDEO_PLAYBACK_EVIDENCE = $folder
    dotnet $probe @Options 1> "$folder/result.jsonl" 2> "$folder/error.log"
    $exit = $LASTEXITCODE
    $records = @(Get-Content "$folder/result.jsonl" | Where-Object { $_.StartsWith('{"phase":') } |
        ForEach-Object { $_ | ConvertFrom-Json })
    if (!$records.Count) { throw "$Name 未生成有效结果，请检查 $folder/error.log" }
    $counters = if ($records[0].phase -ne 'window-only') { Import-Csv "$folder/windows.csv" }
    $results[$Name] = [ordered]@{ exit = $exit; counters = $counters; samples = $records }
    if ($records[0].phase -eq 'window-only' -and
        [string]$records[0].composition -ne [string]$env:NANOVIDEO_TEST_WIN32_COMPOSITION)
    {
        throw "$Name 合成方式不匹配，请重新编译探针。"
    }
    if ($exit)
    {
        if ($Name -eq 'stall-4k' -and (Select-String -Path "$folder/error.log" -SimpleMatch 'Insufficient frame lead'))
        {
            Write-Warning '4K 未达到预取门槛，未执行阻塞断言。'
            return
        }
        throw "$Name 失败，请检查 $folder/error.log"
    }
    foreach ($sample in $records | Where-Object phase -in 'cold','warm')
    {
        if ($sample.quality -ne 'Full' -or $sample.simplifiedFrames -or $sample.pausedScale -ne 1 -or
            $sample.playback.drawn -lt 1 -or $sample.playback.drawn -ne $sample.transfers.gpuPresented -or
            $sample.transfers.readbackBytes -or $sample.transfers.fallback.Count)
        {
            throw "$Name 全清 GPU 呈现验证失败。"
        }
        Write-Host "$Name $($sample.phase) 绘制 $($sample.playback.drawn)，按时 $($sample.playback.onTime) / $($sample.playback.expected)"
    }
}

function Invoke-ParticleProbe([string]$Name, [string]$Direct, [string]$Reuse, [int]$Rounds)
{
    $env:NANOVIDEO_D3D11_DIRECT_OUTPUT = $Direct
    $env:NANOVIDEO_D3D11_IMPORT_CACHE = $Reuse
    Invoke-PresentationProbe $Name @('--uhd','--scrub-range','4','--full','--particles','--no-wait','--silent-clock',"--rounds=$Rounds")
    $samples = $results[$Name].samples
    $drags = @($samples | Where-Object phase -eq 'drag')
    if ($drags.Count -ne $Rounds -or ($drags | Where-Object { $_.outputDivisor -ne 1 -or
        $_.transfers.readbackBytes -or $_.transfers.fallback.Count -or
        $_.releaseTiming.history.OmittedParticleLayers -or $_.releaseTiming.history.OmittedHistoryLayers }) -or
        ($samples | Where-Object phase -eq 'pause-summary').rounds -ne $Rounds -or
        ($samples | Where-Object phase -eq 'pointer-summary').moves -ne (120 * $Rounds))
    {
        throw "$Name 粒子场景完整性或交互次数不符合预期。"
    }
    $spikes = @($drags | Where-Object { $_.transfers.fenceWaitMs.max -ge 100 })
    $inputTiming = ($samples | Where-Object phase -eq 'pointer-summary').inputToCursorOrNewerMs
    $results[$Name].direct = $Direct
    $results[$Name].reuse = $Reuse
    $results[$Name].fenceOver100ms = @($spikes | ForEach-Object { $_.round })
    Write-Host "$Name 输入至游标 P95 $($inputTiming.p95) ms，P99 $($inputTiming.p99) ms，GPU 等待达到 100 ms 的轮数 $($spikes.Count)"
}

try
{
    Write-Host "测试报告保存在 $run"
    foreach ($key in $settings.Keys)
    {
        $previous[$key] = [Environment]::GetEnvironmentVariable($key)
        [Environment]::SetEnvironmentVariable($key, $settings[$key])
    }
    $env:NANOVIDEO_D3D11_DIRECT_OUTPUT = '0'
    $env:NANOVIDEO_D3D11_IMPORT_CACHE = '0'
    Invoke-PresentationProbe 'copy' @('--windows-textures')
    $env:NANOVIDEO_D3D11_DIRECT_OUTPUT = '1'
    $env:NANOVIDEO_D3D11_IMPORT_CACHE = '1'
    Invoke-PresentationProbe 'direct' @('--windows-textures')
    if ($results.direct.samples[0].pixelDigest -ne $results.copy.samples[0].pixelDigest)
    {
        throw '直写与复制路径输出像素不同。'
    }
    $common = @('--sequential','--silent-clock','--full','--no-wait')
    $play = @('--uhd') + $common + '--fps=0'
    $rounds = if ($Quick) { 2 } else { 30 }
    if ($Quick) { $play += '--quick' }
    if (!$Quick) { Invoke-PresentationProbe 'window-default' @('--window-only') }
    Invoke-PresentationProbe 'default' $play
    $env:NANOVIDEO_TEST_WIN32_COMPOSITION = 'RedirectionSurface'
    if (!$Quick) { Invoke-PresentationProbe 'window-redirected' @('--window-only') }
    Invoke-PresentationProbe 'redirected' $play
    Invoke-PresentationProbe 'fps24' (@('--uhd') + $common + @('--fps=24','--cold-only','--quick'))
    $hold = $common + @('--fps=0','--cold-only','--quick','--ui-stall-ms=1000')
    Invoke-PresentationProbe 'stall-1080p' (@('--fhd') + $hold)
    Invoke-PresentationProbe 'stall-4k' (@('--uhd') + $hold)
    $env:NANOVIDEO_TEST_POINTER = 'expanded'
    Invoke-ParticleProbe 'particles' '1' '1' $rounds
    if ($CompareParticles)
    {
        Invoke-ParticleProbe 'particles-cache' '0' '1' $rounds
        Invoke-ParticleProbe 'particles-direct' '1' '0' $rounds
        Invoke-ParticleProbe 'particles-off' '0' '0' $rounds
        Invoke-ParticleProbe 'particles-repeat' '1' '1' $rounds
    }
}
finally
{
    foreach ($key in $previous.Keys) { [Environment]::SetEnvironmentVariable($key, $previous[$key]) }
    $results | ConvertTo-Json -Depth 32 | Set-Content "$run/summary.json"
}
