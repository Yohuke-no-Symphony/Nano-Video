function Invoke-NanoVideoNativeBuild
{
    param([object] $Environment, [string] $Configuration, [int] $Jobs)
    $root = "$script:RepositoryRoot/artifacts/native/$($Environment.Rid)/$Configuration"
    $build = "$root/build"
    $manifest = Get-NanoVideoDependencyManifest
    $sdk = $Environment.Sdk
    $cache = @('-G', 'Ninja', "-DCMAKE_BUILD_TYPE=$Configuration", "-DFFMPEG_ROOT=$sdk", "-DCMAKE_INSTALL_PREFIX=$root",
        '-DBUILD_TESTING=ON', '-DNV_BUILD_DECODER=ON', '-DNV_BUILD_ENCODER=ON')
    if ($IsMacOS)
    {
        $cache += @('-DCMAKE_OSX_ARCHITECTURES=arm64', "-DCMAKE_OSX_DEPLOYMENT_TARGET=$($manifest.minimumMacOS)")
    }
    else { $cache += @('-DCMAKE_C_COMPILER=gcc', '-DCMAKE_CXX_COMPILER=g++') }
    Invoke-CheckedTool cmake (@('-S', 'native/media', '-B', $build) + $cache) -Stream
    Invoke-CheckedTool cmake @('--build', $build, '--parallel', "$Jobs") -Stream
    Invoke-CheckedTool ctest @('--test-dir', $build, '--output-on-failure', '--no-tests=error', '-C', $Configuration) -Stream
    $stage = "$build/runtime-$([guid]::NewGuid().ToString('N'))"
    try
    {
        Invoke-CheckedTool cmake @('--install', $build, '--prefix', $stage) -Stream
        $library = if ($IsMacOS) { 'libnanovideo_media.dylib' } else { 'nanovideo_media.dll' }
        $renderer = if ($IsMacOS) { 'libnanovideo_rendering.dylib' } else { 'nanovideo_rendering.dll' }
        Assert-NonemptyFile "$stage/$library"
        Assert-NonemptyFile "$stage/$renderer"
        if ($IsMacOS)
        {
            Copy-MacMediaRuntime @("$stage/$library", "$stage/$renderer") $sdk $stage
        }
        else
        {
            $compilerBin = Split-Path (Find-NanoVideoCommand 'g++')
            $runtime = @(Get-ChildItem -LiteralPath "$($Environment.Crt)/bin" -Filter '*.dll' -File | ForEach-Object FullName)
            Copy-WindowsMediaRuntime (@("$stage/$library", "$stage/$renderer") + $runtime) @("$sdk/bin", "$($Environment.Crt)/bin", $compilerBin) $stage
        }
        Copy-NanoVideoTools $Environment "$sdk/bin" "$stage/tools"
        Test-NanoVideoAbi "$stage/$library"
        $hashes = [ordered]@{}
        foreach ($file in Get-ChildItem -LiteralPath $stage -File -Recurse | Sort-Object FullName)
        {
            $key = [IO.Path]::GetRelativePath($stage, $file.FullName).Replace('\','/')
            $hashes[$key] = (Get-FileHash -LiteralPath $file.FullName).Hash
        }
        $metadata = [ordered]@{
            Rid = $Environment.Rid
            Configuration = $Configuration
            Abi = 2
            Library = $library
            Ffmpeg = $Environment.Toolchain.version
            Libraries = $Environment.Toolchain.libraries
            SdkLockSha256 = (Get-FileHash "$script:RepositoryRoot/native/sdk-dependencies.json").Hash
            Files = $hashes
        }
        foreach ($name in $hashes.Keys)
        {
            [void][IO.Directory]::CreateDirectory((Split-Path "$root/$name"))
            [IO.File]::Move("$stage/$name", "$root/$name", $true)
        }
        if ([IO.File]::Exists("$root/native-manifest.json"))
        {
            $previous = Get-Content -LiteralPath "$root/native-manifest.json" -Raw | ConvertFrom-Json -AsHashtable
            foreach ($name in $previous.Files.Keys)
            {
                if ($name -match '^(tools/)?[a-z0-9.+_-]+[.](dylib|dll)$' -and !$hashes.Contains($name) -and
                    [IO.File]::Exists("$root/$name") -and (Get-FileHash -LiteralPath "$root/$name").Hash -eq $previous.Files[$name])
                {
                    [IO.File]::Delete("$root/$name")
                }
            }
        }
        $metadata | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath "$root/native-manifest.json" -Encoding utf8NoBOM
        Write-Host "原生媒体运行时 $root"
    }
    finally
    {
        if ([IO.Directory]::Exists($stage)) { [IO.Directory]::Delete($stage, $true) }
    }
}
