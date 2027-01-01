#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet('videotoolbox','qsv','nvenc','amf','intel_mf')]
    [string] $Backend,
    [string] $OutputDirectory = 'artifacts/gpu-validation',
    [switch] $SkipWindow,
    [switch] $MeasurePlayback,
    [ValidateRange(1,3)][int] $InFlight = 2,
    [ValidateSet('WinUIComposition','DirectComposition','RedirectionSurface','LowLatencyDxgiSwapChain')]
    [string] $Win32Composition,
    [switch] $CompareCompositors,
    [switch] $NoBuild
)

$ErrorActionPreference = 'Stop'
$Backend = $Backend.ToLowerInvariant()
if ($SkipWindow -and $MeasurePlayback)
{
    throw '播放与拖动计时需要原生窗口，不能同时指定 -SkipWindow 和 -MeasurePlayback。'
}
if (($CompareCompositors -or $Win32Composition) -and (!$IsWindows -or $SkipWindow))
{
    throw '合成器对照需要 Windows 交互桌面。'
}
if (!(($IsMacOS -and $Backend -eq 'videotoolbox') -or ($IsWindows -and $Backend -ne 'videotoolbox')))
{
    throw "当前系统无法测试 $Backend。"
}
$run = [IO.Directory]::CreateDirectory((Join-Path $OutputDirectory "gpu-$Backend-$([guid]::NewGuid().ToString('N'))")).FullName
$rid = if ($IsMacOS) { 'osx-arm64' } else { 'win-x64' }
$previous = @{}
$variables = @{
    NANOVIDEO_GPU_PIPELINE = '1'
    NANOVIDEO_GPU_IN_FLIGHT = "$InFlight"
    NANOVIDEO_TEST_WIN32_COMPOSITION = $Win32Composition
    NANOVIDEO_TEST_GPU_BACKEND = $Backend
    NANOVIDEO_TEST_GPU_TEXTURES = '1'
    NANOVIDEO_TEST_DECODE_4K = '1'
    NANOVIDEO_TEST_VIDEOTOOLBOX = [int]$IsMacOS
    NANOVIDEO_TEST_METAL = [int]$IsMacOS
    NANOVIDEO_TEST_D3D11VA = [int]$IsWindows
    NANOVIDEO_TEST_QSV = [int]($Backend -eq 'qsv')
    NANOVIDEO_TEST_NVENC = [int]($Backend -eq 'nvenc')
    NANOVIDEO_TEST_AMF = [int]($Backend -eq 'amf')
}
$report = [ordered]@{
    backend = $Backend
    inFlight = $InFlight
    requestedWin32Composition = $Win32Composition
    system = [Runtime.InteropServices.RuntimeInformation]::OSDescription
    architecture = $rid
    window = if ($SkipWindow) { 'skipped' } else { 'pending' }
    passed = $false
    error = $null
}

function Invoke-ValidationTool([string]$Log, [string]$Program, [string[]]$Options)
{
    & $Program @Options *> "$run/$Log.log"
    if ($LASTEXITCODE -ne 0)
    {
        Get-Content "$run/$Log.log" -Tail 18 | Write-Host
        throw "$Log 失败，退出码 $LASTEXITCODE。"
    }
}

function Read-WindowSamples([string]$Log, [string]$Phase)
{
    Get-Content "$run/$Log.log" | Where-Object { $_.StartsWith('{"phase":') } |
        ForEach-Object { $_ | ConvertFrom-Json } | Where-Object { $_.phase -eq $Phase }
}

function Assert-GpuDraws($Sample, $Drawn)
{
    if ($Drawn -lt 1 -or $Sample.transfers.gpuPresented -ne $Drawn -or
        $Sample.transfers.readbackBytes -ne 0 -or $Sample.transfers.fallback.Count)
    {
        throw "4K 窗口未全程使用完成纹理，阶段 $($Sample.phase)，绘制 $Drawn 帧。"
    }
}

Push-Location "$PSScriptRoot/../.."
try
{
    Write-Host "本次 GPU 验收记录保存在 $run"
    foreach ($key in $variables.Keys)
    {
        $previous[$key] = [Environment]::GetEnvironmentVariable($key)
        [Environment]::SetEnvironmentVariable($key, [string]$variables[$key])
    }
    $report.adapters = if ($IsWindows)
    {
        @(Get-CimInstance Win32_VideoController | Select-Object Name,DriverVersion,VideoProcessor)
    }
    else
    {
        @( (system_profiler SPDisplaysDataType -json | ConvertFrom-Json).SPDisplaysDataType |
            Select-Object sppci_model,spdisplays_metal,spdisplays_vendor )
    }
    if (!$NoBuild)
    {
        Invoke-ValidationTool 'native-build' 'pwsh' @('-NoProfile','-File','build-native.ps1','-Configuration','Release')
        foreach ($project in 'Export','Rendering','Desktop.Ui')
        {
            if ($SkipWindow -and $project -eq 'Desktop.Ui') { continue }
            $options = @('build',"tests/NanoVideo.$project.Tests",'-c','Release')
            if ($project -eq 'Desktop.Ui') { $options += '-p:NanoVideoPlaybackProbe=true' }
            Invoke-ValidationTool "build-$project" 'dotnet' $options
        }
    }
    Invoke-ValidationTool 'native' 'ctest' @('--test-dir',"artifacts/native/$rid/Release/build",
        '-C','Release','-V','--no-tests=error','-R','^nv_gpu_(decode|encode)_tests$')
    $native = Get-Content "$run/native.log" -Raw
    foreach ($test in 'nv_gpu_decode_tests','nv_gpu_encode_tests')
    {
        if ($native -notmatch "$test[^\r\n]*Passed") { throw "硬件测试 $test 未执行或未通过。" }
    }
    $report.pixelChecks = @($native -split '\r?\n' | Where-Object { $_ -match 'rotation \d+ max |plane \d+ PSNR ' })
    $report.optionalCodecs = @($native -split '\r?\n' | Where-Object { $_ -match 'Optional (vp9|av1)_' })
    if (!$report.pixelChecks.Count) { throw '缺少硬件像素对照。' }
    Invoke-ValidationTool 'textures' 'dotnet' @('test','tests/NanoVideo.Rendering.Tests','--no-build','-c','Release',
        '--filter','FullyQualifiedName~ShaderTextureTests|FullyQualifiedName~GpuRenderSessionTests','--logger','console;verbosity=detailed')
    $report.composition = (Select-String -Path "$run/textures.log" -SimpleMatch '4K shader and composition').Line
    if (!$report.composition)
    {
        throw '未获得 4K 材质互通测量。'
    }
    Invoke-ValidationTool 'worker' 'pwsh' @('-NoProfile','-File','tests/Build/Test-GpuWorker.ps1',
        '-Backend',$Backend,'-OutputDirectory',$run,'-NoBuild')
    $profiles = @(Get-ChildItem $run -Recurse -Filter 'export-*.json' -File)
    if ($profiles.Count -ne 4) { throw '缺少完整的编码矩阵。' }
    $report.exports = @()
    $report.presentation = @()
    $probe = 'tests/NanoVideo.Desktop.Ui.Tests/bin/PlaybackProbe/Release/net10.0/NanoVideo.Desktop.Ui.Tests.dll'
    foreach ($profile in $profiles)
    {
        $case = $profile.Directory.Parent
        $data = Get-Content $profile.FullName -Raw | ConvertFrom-Json
        if ($null -eq $data.firstPacketMs -or $data.firstPacketMs -lt $data.firstFrameSubmittedMs -or
            $data.totalMs -lt $data.firstPacketMs)
        {
            throw "首包计时缺失或错误，请检查原生库版本。$($case.Name)"
        }
        $report.exports += [ordered]@{ name = $case.Name; profile = $data }
        if ($SkipWindow) { continue }
        $height = if ($case.Name -like '*2160*') { '2160' } else { '1080' }
        $name = "window-$($case.Name)"
        # PowerShell may set DOTNET_ROOT to its own runtime. Use the same host as dotnet test.
        Invoke-ValidationTool $name 'dotnet' @($probe,'--gpu-video',"$($case.FullName)/input.mp4",$height)
        $frames = @(Read-WindowSamples $name 'gpu-video')
        if ($frames.Count -ne 3) { throw "$name 缺少完整的窗口读回校验。" }
        $report.presentation += [ordered]@{ name = $case.Name; frames = $frames }
    }
    if (!$SkipWindow) { $report.window = 'passed' }
    if ($CompareCompositors)
    {
        # Diagnostic only. A driver can reject an optional compositor. Keep each result separate.
        $report.compositors = [ordered]@{}
        foreach ($mode in 'WinUIComposition','DirectComposition','RedirectionSurface','LowLatencyDxgiSwapChain')
        {
            $env:NANOVIDEO_TEST_WIN32_COMPOSITION = $mode
            $log = "compositor-$mode"
            try
            {
                Invoke-ValidationTool $log 'dotnet' @($probe,'--uhd','--sequential','--silent-clock','--full','--no-wait','--quick')
                $warm = @(Read-WindowSamples $log 'warm')
                if ($warm.Count -ne 1 -or $warm[0].playback.timing.requestedWin32Composition -ne $mode -or
                    $warm[0].playback.expected -ne 180 -or $warm[0].simplifiedFrames -ne 0)
                {
                    throw "缺少 $mode 的 4K 测量记录。"
                }
                Assert-GpuDraws $warm[0] $warm[0].playback.drawn
                $report.compositors[$mode] = $warm[0]
            }
            catch
            {
                $report.compositors[$mode] = @{ error = $_.Exception.Message }
            }
        }
        [Environment]::SetEnvironmentVariable('NANOVIDEO_TEST_WIN32_COMPOSITION', $Win32Composition)
    }
    if ($MeasurePlayback)
    {
        # Generated material scenes use no external projects. Keep timing separate from the pixel readbacks.
        Invoke-ValidationTool 'playback' 'dotnet' @($probe,'--uhd','--sequential','--silent-clock','--full','--no-wait')
        $report.playback = @()
        foreach ($phase in 'cold','warm')
        {
            $samples = @(Read-WindowSamples 'playback' $phase)
            if ($samples.Count -ne 1 -or $samples[0].playback.expected -ne 1800 -or
                $samples[0].playbackClock -ne 'monotonic' -or $samples[0].simplifiedFrames -ne 0 -or
                ($Win32Composition -and $samples[0].playback.timing.requestedWin32Composition -ne $Win32Composition))
            {
                throw "缺少完整的 4K 全清播放记录，阶段 $phase。"
            }
            $report.playback += $samples[0]
            Assert-GpuDraws $samples[0] $samples[0].playback.drawn
        }
        Invoke-ValidationTool 'scrub' 'dotnet' @($probe,'--uhd','--scrub-range','4','--full','--rounds=30','--no-wait')
        $report.scrub = Read-WindowSamples 'scrub' 'drag-summary'
        $rounds = @(Read-WindowSamples 'scrub' 'drag')
        if ($rounds.Count -ne 30 -or $report.scrub.rounds -ne 30 -or
            $report.scrub.emptyRounds -ne 0 -or $report.scrub.workerStartsDuringMove -ne 0)
        {
            throw '4K 拖动缺少完整中间帧或脚本进程发生重启。'
        }
        foreach ($round in $rounds)
        {
            if ($round.moves -ne 120 -or $round.outputDivisor -ne 1) { throw '4K 拖动次数或分辨率不符。' }
            Assert-GpuDraws $round $round.drawn
        }
    }
    $report.passed = $true
}
catch
{
    $report.error = $_.Exception.Message
    throw
}
finally
{
    foreach ($key in $previous.Keys)
    {
        [Environment]::SetEnvironmentVariable($key, $previous[$key])
    }
    Pop-Location
    $report | ConvertTo-Json -Depth 14 | Set-Content "$run/report.json" -Encoding utf8NoBOM
    Write-Host "验收报告 $run/report.json"
}
