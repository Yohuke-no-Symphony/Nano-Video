function Get-NanoVideoCompilerSdk
{
    param([ValidateSet('win-x64','osx-arm64')][string] $Rid)
    $lock = Get-Content -LiteralPath "$PSScriptRoot/compiler-sdk.json" -Raw | ConvertFrom-Json -AsHashtable
    $global = Get-Content -LiteralPath "$script:RepositoryRoot/global.json" -Raw | ConvertFrom-Json
    $version = $lock.version
    $item = $lock.archives[$Rid]
    $extension = if ($Rid -eq 'win-x64') { 'zip' } else { 'tar.gz' }
    $name = "dotnet-sdk-$version-$Rid.$extension"
    if (!(Test-NanoVideoSdkVersion $version $global.sdk.version) -or $item.sha512 -notmatch '^[a-fA-F0-9]{128}$' -or
        $item.url -cne "https://builds.dotnet.microsoft.com/dotnet/Sdk/$version/$name")
    {
        throw "无效的内置 .NET SDK 版本或下载信息 $version $Rid"
    }
    return [ordered]@{ version = $version; rid = $Rid; url = $item.url; sha512 = $item.sha512 }
}

function Save-NanoVideoCompilerSdk
{
    param([Collections.IDictionary] $Sdk, [string] $Cache = "$script:RepositoryRoot/.dependencies/downloads")
    [void][IO.Directory]::CreateDirectory($Cache)
    $file = Join-Path $Cache ([IO.Path]::GetFileName($Sdk.url))
    if ([IO.File]::Exists($file) -and (Get-FileHash -LiteralPath $file -Algorithm SHA512).Hash -eq $Sdk.sha512)
    {
        return $file
    }
    $download = "$file.$([guid]::NewGuid().ToString('N')).tmp"
    try
    {
        Invoke-WebRequest -Uri $Sdk.url -OutFile $download -MaximumRetryCount 2
        if ((Get-FileHash -LiteralPath $download -Algorithm SHA512).Hash -ne $Sdk.sha512)
        {
            throw "内置 .NET SDK SHA-512 摘要不符 $($Sdk.url)"
        }
        [IO.File]::Move($download, $file, $true)
        return $file
    }
    finally { [IO.File]::Delete($download) }
}

function Copy-NanoVideoCompilerSdk
{
    param([Collections.IDictionary] $Sdk, [string] $Archive, [string] $Payload, [string] $Resources, [string] $SigningIdentity)
    if ($Sdk.rid -ne (Get-NanoVideoRuntimeIdentifier) -or (Get-FileHash -LiteralPath $Archive -Algorithm SHA512).Hash -ne $Sdk.sha512)
    {
        throw "内置 .NET SDK 平台或 SHA-512 摘要不符 $Archive"
    }
    $directory = Join-Path $Resources 'dotnet'
    if (Test-Path -LiteralPath $directory) { throw "内置 .NET SDK 目标已存在 $directory" }
    [void][IO.Directory]::CreateDirectory($directory)
    if ($IsMacOS)
    {
        $null = Invoke-CheckedTool tar @('-xzf', $Archive, '-C', $directory)
        # Sign actual Mach-O code, including the host, apphosts, tools and shared libraries.
        $candidates = Invoke-CheckedTool find @($directory, '-type', 'f', '(', '-name', '*.dylib', '-o', '-perm', '-100', ')', '-print0')
        foreach ($path in $candidates.Split([char]0, [StringSplitOptions]::RemoveEmptyEntries))
        {
            if ((Invoke-CheckedTool file @('-b', $path)) -match 'Mach-O')
            {
                Set-NanoVideoMacSignature $path $SigningIdentity
                $null = Invoke-CheckedTool codesign @('--verify', '--strict', $path)
            }
        }
    }
    else
    {
        [IO.Compression.ZipFile]::ExtractToDirectory($Archive, $directory)
    }
    $version = $Sdk.version
    $suffix = if ($IsWindows) { '.exe' } else { '' }
    foreach ($path in "dotnet$suffix", "sdk/$version/MSBuild.dll", "sdk/$version/Roslyn/bincore/csc.dll",
        'LICENSE.txt', 'ThirdPartyNotices.txt')
    {
        Assert-NonemptyFile "$directory/$path"
    }
    $probe = Invoke-NanoVideoCommand "$directory/dotnet$suffix" @('--list-sdks') $directory @{
        DOTNET_ROOT = $directory; DOTNET_MULTILEVEL_LOOKUP = '0'; DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    }
    if ($probe.ExitCode -ne 0 -or !$probe.Output.StartsWith("$version [")) { throw "内置 SDK 版本不符 $($probe.Output)" }
    $Sdk | ConvertTo-Json | Set-Content -LiteralPath "$Payload/compiler-sdk.json" -Encoding utf8NoBOM
}
