#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet('videotoolbox', 'qsv', 'nvenc', 'amf', 'intel_mf')]
    [string] $Backend,
    [string] $OutputDirectory,
    [switch] $NoBuild
)

$ErrorActionPreference = 'Stop'
$Backend = $Backend.ToLowerInvariant()
if (!(($IsMacOS -and $Backend -eq 'videotoolbox') -or ($IsWindows -and $Backend -ne 'videotoolbox')))
{
    throw "当前系统无法测试 $Backend。"
}
$destination = if ($OutputDirectory) { [IO.Path]::GetFullPath($OutputDirectory) } else { [IO.Path]::GetTempPath() }
$run = Join-Path $destination "nv-gpu-$Backend-$([guid]::NewGuid().ToString('N'))"
$previous = @{}
$variables = @{
    NANOVIDEO_TEST_GPU_BACKEND = $Backend
    NANOVIDEO_GPU_PIPELINE = '1'
    NANOVIDEO_GPU_TEST_DIRECTORY = $run
}
Push-Location "$PSScriptRoot/../.."
try
{
    foreach ($key in $variables.Keys)
    {
        $previous[$key] = [Environment]::GetEnvironmentVariable($key)
        [Environment]::SetEnvironmentVariable($key, $variables[$key])
    }
    $arguments = @('test', 'Tests/NanoVideo.Export.Tests/NanoVideo.Export.Tests.csproj',
        '-c', 'Release', '--filter', 'FullyQualifiedName~GpuWorkerExportTests', '--logger', 'console;verbosity=normal')
    if ($NoBuild) { $arguments += '--no-build' }
    if ($OutputDirectory) { Write-Host "验收工程、视频与性能记录保存在 $run" }
    & dotnet @arguments
    if ($LASTEXITCODE -ne 0) { throw "硬件渲染验收失败，dotnet test 退出码 $LASTEXITCODE。" }
    $profiles = @(Get-ChildItem -LiteralPath $run -Filter 'export-*.json' -File -Recurse)
    if ($profiles.Count -ne 4) { throw "预期得到 4 份 Worker 记录，实际得到 $($profiles.Count) 份。" }
    foreach ($profile in $profiles)
    {
        $data = Get-Content -LiteralPath $profile.FullName -Raw | ConvertFrom-Json
        $data | Select-Object @{n='Case';e={$profile.Directory.Parent.Name}},
            encoder, writtenFrames, gpuFrames, gpuVideoFrames, cpuVideoFrames,
            uploadedBytes, readbackBytes, framesFps, workerFps, gpuFallbackReason
    }
}
finally
{
    foreach ($key in $previous.Keys)
    {
        [Environment]::SetEnvironmentVariable($key, $previous[$key])
    }
    Pop-Location
    if (!$OutputDirectory -and (Test-Path -LiteralPath $run))
    {
        Remove-Item -LiteralPath $run -Recurse -Force
    }
}
