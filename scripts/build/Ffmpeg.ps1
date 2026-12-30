function Get-NanoVideoCheck
{
    param([string] $Id, [string] $Status, [string] $Detail, [string] $Package = '', [string] $Manager = '')
    [pscustomobject]@{ Id = $Id; Status = $Status; Detail = $Detail; Package = $Package; Manager = $Manager }
}

function Get-NanoVideoMediaToolCheck
{
    param(
        [string] $Name,
        [string] $RepositoryRoot,
        [object] $Toolchain,
        [string] $Package,
        [string] $Manager,
        [string] $FilePath
    )
    $command = if ($FilePath) { $FilePath } else { Find-NanoVideoCommand $Name }
    if (!$command)
    {
        return Get-NanoVideoCheck $Name 'Missing' "Requires $Name $($Toolchain.version) on PATH." $Package $Manager
    }

    try
    {
        $result = Invoke-NanoVideoCommand $command @('-version') $RepositoryRoot
    }
    catch
    {
        return Get-NanoVideoCheck $Name 'Invalid' "Could not execute $command. $($_.Exception.Message)"
    }

    if ($result.ExitCode -ne 0)
    {
        return Get-NanoVideoCheck $Name 'Invalid' "$command -version failed (exit $($result.ExitCode)). $($result.Output)"
    }

    $programVersion = [regex]::Match($result.Output, "(?m)^\s*$([regex]::Escape($Name))\s+version\s+(\S+)").Groups[1].Value
    if ($programVersion -cnotin $Toolchain.acceptedVersionStrings)
    {
        return Get-NanoVideoCheck $Name 'Invalid' "Requires an accepted $Name $($Toolchain.version) build from the toolchain manifest; found '$programVersion' via $command. Existing tools are not automatically upgraded or downgraded."
    }

    foreach ($library in $Toolchain.libraries.PSObject.Properties)
    {
        $version = [regex]::Match($result.Output,
            "(?m)^\s*$([regex]::Escape($library.Name))\s+(\d+)\.\s*(\d+)\.\s*(\d+)\s*/\s*(\d+)\.\s*(\d+)\.\s*(\d+)\s*$")
        if (!$version.Success)
        {
            return Get-NanoVideoCheck $Name 'Invalid' "$command did not report compiled/runtime $($library.Name) versions."
        }

        $compiled = "$($version.Groups[1].Value).$($version.Groups[2].Value).$($version.Groups[3].Value)"
        $runtime = "$($version.Groups[4].Value).$($version.Groups[5].Value).$($version.Groups[6].Value)"
        if ($compiled -cne $library.Value -or $runtime -cne $library.Value)
        {
            return Get-NanoVideoCheck $Name 'Invalid' "$command requires $($library.Name) $($library.Value); compiled $compiled, runtime $runtime. Existing tools are not automatically upgraded or downgraded."
        }
    }

    Get-NanoVideoCheck $Name 'Ready' "$programVersion with locked library versions via $command"
}

function Get-NanoVideoFfmpegSdkCheck
{
    param([string] $Root, [string] $RepositoryRoot, [string] $Platform, [object] $Toolchain)
    foreach ($library in $Toolchain.libraries.PSObject.Properties)
    {
        $directory = Join-Path $Root "include/$($library.Name)"
        $header = Join-Path $directory 'version.h'
        if (!(Test-Path -LiteralPath $header -PathType Leaf))
        {
            return Get-NanoVideoCheck 'FfmpegSdk' 'Invalid' "Missing development header: $header. A CLI-only FFmpeg installation is insufficient."
        }

        $source = Get-Content -LiteralPath $header -Raw
        $majorHeader = Join-Path $directory 'version_major.h'
        if (Test-Path -LiteralPath $majorHeader -PathType Leaf)
        {
            $source += "`n" + (Get-Content -LiteralPath $majorHeader -Raw)
        }
        $macroPrefix = $library.Name.ToUpperInvariant()
        $parts = foreach ($part in @('MAJOR', 'MINOR', 'MICRO'))
        {
            [regex]::Match($source, "(?m)^\s*#define\s+$($macroPrefix)_VERSION_$part\s+(\d+)\s*$").Groups[1].Value
        }
        $version = $parts -join '.'
        if ($version -cne $library.Value)
        {
            return Get-NanoVideoCheck 'FfmpegSdk' 'Invalid' "$($library.Name) headers are '$version'; requires $($library.Value). Existing SDKs are not automatically replaced."
        }

        $name = $library.Name.Substring(3)
        $publicHeader = if ($name -eq 'avutil') { 'frame.h' } else { "$name.h" }
        if (!(Test-Path -LiteralPath (Join-Path $directory $publicHeader) -PathType Leaf))
        {
            return Get-NanoVideoCheck 'FfmpegSdk' 'Invalid' "Incomplete $($library.Name) development headers at $directory."
        }

        if ($Platform -eq 'Windows')
        {
            $importLibraries = @("lib/lib$name.dll.a", "lib/$name.lib")
            if (!@($importLibraries | Where-Object { Test-Path -LiteralPath (Join-Path $Root $_) -PathType Leaf }).Count)
            {
                return Get-NanoVideoCheck 'FfmpegSdk' 'Invalid' "Missing $name import library in $Root/lib. Select the shared development package."
            }
            $runtime = Join-Path $Root "bin/$name-$($parts[0]).dll"
        }
        else
        {
            $runtime = Join-Path $Root "lib/lib$name.dylib"
        }
        if (!(Test-Path -LiteralPath $runtime -PathType Leaf))
        {
            return Get-NanoVideoCheck 'FfmpegSdk' 'Invalid' "Missing FFmpeg runtime library: $runtime."
        }
    }

    $suffix = if ($Platform -eq 'Windows') { '.exe' } else { '' }
    $ffmpeg = Join-Path $Root "bin/ffmpeg$suffix"
    try
    {
        $decoder = Invoke-NanoVideoCommand $ffmpeg @('-hide_banner', '-h', 'decoder=libdav1d') $RepositoryRoot
    }
    catch
    {
        return Get-NanoVideoCheck 'FfmpegSdk' 'Invalid' "Cannot inspect software AV1 decoder libdav1d in the selected SDK: $($_.Exception.Message)"
    }
    if ($decoder.ExitCode -ne 0 -or $decoder.Output -notmatch '(?m)^Decoder\s+libdav1d\s+\[')
    {
        return Get-NanoVideoCheck 'FfmpegSdk' 'Invalid' 'The selected SDK requires software AV1 decoder libdav1d. Hardware-only AV1 registration cannot provide software fallback. Run install-dependency.ps1 to prepare the locked project SDK, or select a compatible SDK with -FfmpegRoot.'
    }

    Get-NanoVideoCheck 'FfmpegSdk' 'Ready' "$($Toolchain.version) development headers, link libraries, tool runtime versions and software AV1/libdav1d at $Root"
}

function Assert-NanoVideoToolDirectory
{
    param([string] $Bin, [object] $Toolchain)
    $suffix = if ($IsWindows) { '.exe' } else { '' }
    foreach ($name in 'ffmpeg', 'ffprobe')
    {
        $check = Get-NanoVideoMediaToolCheck -Name $name -RepositoryRoot $Bin -Toolchain $Toolchain -FilePath "$Bin/$name$suffix"
        if ($check.Status -ne 'Ready') { throw $check.Detail }
    }
    $encoders = Invoke-CheckedTool "$Bin/ffmpeg$suffix" @('-hide_banner', '-encoders')
    foreach ($required in 'libx264', 'libx265', 'libvpx', 'libvpx-vp9', 'libsvtav1', 'prores_ks', 'aac', 'libopus', 'pcm_s16le')
    {
        if ($encoders -notmatch "(?m)^\s*[VA]\S{5}\s+$required\s") { throw "FFmpeg 缺少软件编码器 $required。" }
    }
    $prores = Invoke-CheckedTool "$Bin/ffmpeg$suffix" @('-hide_banner', '-h', 'encoder=prores_ks')
    if ($prores -notmatch '\byuva444p10le\b' -or $prores -notmatch '\b4444xq\b' -or $prores -notmatch '\balpha_bits\b')
    {
        throw 'FFmpeg 的 prores_ks 缺少 ProRes 4444 XQ 或透明通道支持。'
    }
    $muxers = Invoke-CheckedTool "$Bin/ffmpeg$suffix" @('-hide_banner', '-muxers')
    foreach ($required in 'nut', 'mp4', 'matroska', 'webm', 'mov', 'opus', 'wav')
    {
        if ($muxers -notmatch "(?m)^\s*E\s+$required\s") { throw "FFmpeg 缺少封装器 $required。" }
    }
}

function Assert-NanoVideoFfmpeg
{
    param([string] $Root, [string] $RepositoryRoot, [object] $HostInfo)
    $toolchain = Get-Content -LiteralPath "$RepositoryRoot/native/ffmpeg-toolchain.json" -Raw | ConvertFrom-Json
    if ($toolchain.version -ne (Get-NanoVideoDependencyManifest).packages.ffmpeg.version)
    {
        throw 'FFmpeg SDK 和 ABI 清单版本不一致。'
    }
    $check = Get-NanoVideoFfmpegSdkCheck $Root $RepositoryRoot $HostInfo.Platform $toolchain
    if ($check.Status -ne 'Ready') { throw "$($check.Detail) 请运行 ./install-dependency.ps1 或指定 -FfmpegRoot。" }
    Assert-NanoVideoToolDirectory "$Root/bin" $toolchain
}
