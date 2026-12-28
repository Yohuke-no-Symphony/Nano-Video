#Requires -Version 7.2

function Get-NanoVideoSdkBuildEnvironment
{
    param([string] $RepositoryRoot, [object] $HostInfo, [hashtable] $Manifest, [string] $Name, [string] $Work)
    $prefixes = @($Manifest.packages[$Name].dependencies | ForEach-Object { Get-NanoVideoProjectSdkRoot $RepositoryRoot $HostInfo $_ })
    $pkgDirectories = @($prefixes | ForEach-Object { Join-Path $_ 'lib/pkgconfig'; Join-Path $_ 'share/pkgconfig' })
    $empty = Join-Path $Work 'empty-pkgconfig'
    [IO.Directory]::CreateDirectory($empty) | Out-Null
    $xcrun = Find-NanoVideoCommand 'xcrun'
    $cc = Invoke-NanoVideoCommand $xcrun @('--find', 'clang') $RepositoryRoot
    $cxx = Invoke-NanoVideoCommand $xcrun @('--find', 'clang++') $RepositoryRoot
    $sdk = Invoke-NanoVideoCommand $xcrun @('--sdk', 'macosx', '--show-sdk-path') $RepositoryRoot
    if ($cc.ExitCode -ne 0 -or $cxx.ExitCode -ne 0 -or $sdk.ExitCode -ne 0)
    {
        throw 'The selected Apple toolchain cannot resolve clang/clang++.'
    }
    return @{
        CC = $cc.Output.Trim(); CXX = $cxx.Output.Trim(); SDKROOT = $sdk.Output.Trim(); MACOSX_DEPLOYMENT_TARGET = $Manifest.minimumMacOS
        PKG_CONFIG = Find-NanoVideoCommand 'pkg-config'; PKG_CONFIG_PATH = ''
        PKG_CONFIG_SYSROOT_DIR = ''; DYLD_LIBRARY_PATH = ''; DYLD_FALLBACK_LIBRARY_PATH = ''
        PKG_CONFIG_LIBDIR = (@($empty) + $pkgDirectories) -join [IO.Path]::PathSeparator
        CMAKE_PREFIX_PATH = $prefixes -join [IO.Path]::PathSeparator
        CPATH = ''; LIBRARY_PATH = ''; CFLAGS = "-mmacosx-version-min=$($Manifest.minimumMacOS)"
        CXXFLAGS = "-mmacosx-version-min=$($Manifest.minimumMacOS)"; LDFLAGS = "-mmacosx-version-min=$($Manifest.minimumMacOS)"
    }
}

function Invoke-NanoVideoSdkCmake
{
    param([string] $Source, [string] $Build, [string] $Stage, [string[]] $Options, [hashtable] $Environment, [object] $HostInfo, [hashtable] $Manifest, [int] $Jobs,
        [switch] $SkipInstall)
    $cmake = Find-NanoVideoCommand 'cmake'
    $architecture = if ($HostInfo.Architecture -eq 'Arm64') { 'arm64' } else { 'x86_64' }
    $prefixes = $Environment.CMAKE_PREFIX_PATH -split [IO.Path]::PathSeparator
    $arguments = @('-S', $Source, '-B', $Build, '-G', 'Ninja', '-DCMAKE_BUILD_TYPE=Release',
        "-DCMAKE_MAKE_PROGRAM=$(Find-NanoVideoCommand 'ninja')", "-DCMAKE_C_COMPILER=$($Environment.CC)", "-DCMAKE_CXX_COMPILER=$($Environment.CXX)",
        "-DCMAKE_INSTALL_PREFIX=$Stage", '-DCMAKE_INSTALL_LIBDIR=lib', "-DCMAKE_OSX_DEPLOYMENT_TARGET=$($Manifest.minimumMacOS)",
        "-DCMAKE_OSX_ARCHITECTURES=$architecture", '-DCMAKE_POSITION_INDEPENDENT_CODE=ON', '-DCMAKE_POLICY_VERSION_MINIMUM=3.5',
        '-DCMAKE_FIND_USE_PACKAGE_REGISTRY=OFF', '-DCMAKE_FIND_USE_SYSTEM_PACKAGE_REGISTRY=OFF',
        '-DCMAKE_FIND_USE_CMAKE_ENVIRONMENT_PATH=OFF', "-DCMAKE_PREFIX_PATH=$($prefixes -join ';')") + $Options
    Invoke-NanoVideoSdkCommand $cmake $arguments $Source $Environment
    Invoke-NanoVideoSdkCommand $cmake @('--build', $Build, '--parallel', "$Jobs") $Source $Environment
    if (!$SkipInstall)
    {
        Invoke-NanoVideoSdkCommand $cmake @('--install', $Build) $Source $Environment
    }
}

function Copy-NanoVideoSdkLicense
{
    param([string] $Source, [string] $Stage, [string] $Name)
    $destination = Join-Path $Stage "share/licenses/$Name"
    foreach ($file in Get-ChildItem -LiteralPath $Source -File -Recurse | Where-Object { $_.Name -match '^(LICENSE|LICENCE|COPYING|COPYRIGHT|NOTICE|PATENTS)([._-].*)?$' })
    {
        $relative = [IO.Path]::GetRelativePath($Source, $file.FullName)
        $target = Join-Path $destination $relative
        [IO.Directory]::CreateDirectory((Split-Path $target)) | Out-Null
        Copy-Item -LiteralPath $file.FullName -Destination $target
    }
}

function Get-NanoVideoMsvcRuntimeBinaryInfo
{
    param([string] $Path)
    $stream = [IO.File]::OpenRead($Path)
    try
    {
        $reader = [IO.BinaryReader]::new($stream)
        if ($stream.Length -lt 64 -or $reader.ReadUInt16() -ne 0x5a4d)
        {
            throw "Invalid Windows runtime PE header: $Path"
        }
        $stream.Position = 60
        $header = $reader.ReadUInt32()
        if ($header + 26L -gt $stream.Length)
        {
            throw "Invalid Windows runtime PE header: $Path"
        }
        $stream.Position = $header
        if ($reader.ReadUInt32() -ne 0x00004550)
        {
            throw "Invalid Windows runtime PE signature: $Path"
        }
        $machine = $reader.ReadUInt16()
        $stream.Position = $header + 24
        $optionalMagic = $reader.ReadUInt16()
        $architecture = if ($machine -eq 0x8664 -and $optionalMagic -eq 0x20b) { 'x64' } else { "PE-$machine" }
        $version = [Diagnostics.FileVersionInfo]::GetVersionInfo($Path)
        return [pscustomobject]@{
            Architecture = $architecture
            Version = [version]::new($version.FileMajorPart, $version.FileMinorPart, $version.FileBuildPart, $version.FilePrivatePart).ToString()
        }
    }
    finally
    {
        $stream.Dispose()
    }
}

function Invoke-NanoVideoSdkRecipe
{
    param([string] $RepositoryRoot, [object] $HostInfo, [hashtable] $Manifest, [string] $Name, [string] $Work, [string] $Stage, [int] $Jobs)
    $package = $Manifest.packages[$Name]
    if ($HostInfo.Platform -eq 'Windows')
    {
        $source = $Manifest.sources[$package.windows.source]
        $archive = Get-NanoVideoSdkArchive $source $RepositoryRoot
        $root = Expand-NanoVideoSdkArchive $archive (Join-Path $Work 'extracted') $package.windows.archiveRoot
        if ($Name -eq 'msvc-runtime')
        {
            $destination = [IO.Directory]::CreateDirectory((Join-Path $Stage 'bin')).FullName
            foreach ($entry in Get-ChildItem -LiteralPath $root -File -Filter '*.dll')
            {
                Copy-Item -LiteralPath $entry.FullName -Destination $destination
            }
            Copy-NanoVideoSdkLicense (Join-Path $PSScriptRoot '../publish/licenses/msvc-runtime') $Stage $Name
            return
        }
        foreach ($entry in Get-ChildItem -LiteralPath $root -Force)
        {
            Copy-Item -LiteralPath $entry.FullName -Destination $Stage -Recurse -Force
        }
        Copy-NanoVideoSdkLicense (Join-Path $Work 'extracted') $Stage $package.windows.source
        return
    }

    $sources = @{}
    foreach ($id in $package.sources)
    {
        $archive = Get-NanoVideoSdkArchive $Manifest.sources[$id] $RepositoryRoot
        $sources[$id] = Expand-NanoVideoSdkArchive $archive (Join-Path $Work "sources/$id")
    }
    $source = $sources[$Name]
    $environment = Get-NanoVideoSdkBuildEnvironment $RepositoryRoot $HostInfo $Manifest $Name $Work
    $build = Join-Path $Work 'build'
    switch ($package.recipe)
    {
        'configure'
        {
            $options = @("--prefix=$Stage", '--enable-shared')
            $options += '--disable-cli'
            Invoke-NanoVideoSdkCommand (Find-NanoVideoCommand 'bash') (@((Join-Path $source 'configure')) + $options) $source $environment
            Invoke-NanoVideoSdkCommand (Find-NanoVideoCommand 'make') @("-j$Jobs") $source $environment
            Invoke-NanoVideoSdkCommand (Find-NanoVideoCommand 'make') @('install') $source $environment
        }
        'libvpx'
        {
            $target = if ($HostInfo.Architecture -eq 'Arm64') { 'arm64-darwin23-gcc' } else { 'x86_64-darwin23-gcc' }
            $options = @("--prefix=$Stage", "--target=$target", '--enable-shared', '--disable-static', '--enable-pic',
                '--enable-vp8', '--enable-vp9', '--enable-vp9-highbitdepth', '--disable-examples', '--disable-tools',
                '--disable-docs', '--disable-unit-tests', '--disable-install-srcs')
            Invoke-NanoVideoSdkCommand (Find-NanoVideoCommand 'bash') (@((Join-Path $source 'configure')) + $options) $source $environment
            Invoke-NanoVideoSdkCommand (Find-NanoVideoCommand 'make') @("-j$Jobs") $source $environment
            Invoke-NanoVideoSdkCommand (Find-NanoVideoCommand 'make') @('install') $source $environment
        }
        'x265'
        {
            $high = Join-Path $Work 'build-10bit'
            $main = Join-Path $Work 'build-8bit'
            $cmakeSource = Join-Path $source 'source'
            Invoke-NanoVideoSdkCmake $cmakeSource $high $Stage @('-DHIGH_BIT_DEPTH=ON', '-DEXPORT_C_API=OFF', '-DENABLE_SHARED=OFF', '-DENABLE_CLI=OFF') $environment $HostInfo $Manifest $Jobs -SkipInstall
            [IO.Directory]::CreateDirectory($main) | Out-Null
            Copy-Item -LiteralPath (Join-Path $high 'libx265.a') -Destination (Join-Path $main 'libx265_main10.a')
            Invoke-NanoVideoSdkCmake $cmakeSource $main $Stage @('-DENABLE_SHARED=ON', '-DENABLE_CLI=OFF', '-DLINKED_10BIT=ON',
                '-DEXTRA_LIB=x265_main10.a', "-DEXTRA_LINK_FLAGS=-L$main") $environment $HostInfo $Manifest $Jobs
        }
        'ffmpeg'
        {
            $options = @("--prefix=$Stage") + $package.configureOptions + @(
                "--cc=$($environment.CC)", "--cxx=$($environment.CXX)", "--pkg-config=$($environment.PKG_CONFIG)",
                "--extra-cflags=-mmacosx-version-min=$($Manifest.minimumMacOS)", "--extra-ldflags=-mmacosx-version-min=$($Manifest.minimumMacOS)")
            Invoke-NanoVideoSdkCommand (Find-NanoVideoCommand 'bash') (@((Join-Path $source 'configure')) + $options) $source $environment
            Invoke-NanoVideoSdkCommand (Find-NanoVideoCommand 'make') @("-j$Jobs") $source $environment
            Invoke-NanoVideoSdkCommand (Find-NanoVideoCommand 'make') @('install') $source $environment
        }
        'dav1d'
        {
            $meson = Find-NanoVideoCommand 'meson'
            $options = @('setup', $build, $source, "--prefix=$Stage", '--libdir=lib', '--buildtype=release', '--wrap-mode=nodownload',
                '-Ddefault_library=shared', '-Dbitdepths=8,16', '-Denable_asm=true', '-Denable_tools=false',
                '-Denable_tests=false', '-Denable_examples=false', '-Denable_docs=false', '-Dxxhash_muxer=disabled')
            Invoke-NanoVideoSdkCommand $meson $options $source $environment
            Invoke-NanoVideoSdkCommand $meson @('compile', '-C', $build, '-j', "$Jobs") $source $environment
            Invoke-NanoVideoSdkCommand $meson @('install', '-C', $build, '--no-rebuild') $source $environment
        }
        'cmake'
        {
            $options = switch ($Name)
            {
                'svt-av1' { @('-DBUILD_SHARED_LIBS=ON', '-DBUILD_APPS=OFF', '-DBUILD_TESTING=OFF', '-DNATIVE=OFF',
                    '-DREPRODUCIBLE_BUILDS=ON') }
                'opus' { @('-DOPUS_BUILD_SHARED_LIBRARY=ON', '-DOPUS_BUILD_TESTING=OFF', '-DOPUS_BUILD_PROGRAMS=OFF',
                    '-DOPUS_INSTALL_PKG_CONFIG_MODULE=ON', '-DOPUS_INSTALL_CMAKE_CONFIG_MODULE=ON') }
                default { throw "Unsupported CMake SDK: $Name." }
            }
            Invoke-NanoVideoSdkCmake $source $build $Stage $options $environment $HostInfo $Manifest $Jobs
        }
        default { throw "Unknown SDK recipe: $($package.recipe)." }
    }
    foreach ($id in $sources.Keys)
    {
        Copy-NanoVideoSdkLicense $sources[$id] $Stage $id
    }
}

function Test-NanoVideoPreparedSdk
{
    param([string] $Root, [string] $RepositoryRoot, [object] $HostInfo, [hashtable] $Manifest, [string] $Name, [switch] $SkipRuntime)
    $package = $Manifest.packages[$Name]
    Assert-NanoVideoSdkReceipt $Root $RepositoryRoot $HostInfo $Name
    $required = if ($HostInfo.Platform -eq 'Windows') { $package.windows.requiredFiles } else { $package.requiredFiles }
    foreach ($file in $required)
    {
        if (!(Test-Path -LiteralPath (Join-Path $Root $file) -PathType Leaf))
        {
            throw "Incomplete prepared SDK $Name`: missing $file."
        }
    }
    if ($Name -eq 'msvc-runtime')
    {
        foreach ($file in $required | Where-Object { $_.EndsWith('.dll', [StringComparison]::OrdinalIgnoreCase) })
        {
            $path = Join-Path $Root $file
            $info = Get-NanoVideoMsvcRuntimeBinaryInfo $path
            if ($info.Architecture -ne 'x64' -or $info.Version -ne "$($package.version).0")
            {
                throw "Prepared MSVC runtime requires x64 version $($package.version).0: $path."
            }
        }
    }
    elseif ($Name -eq 'ffmpeg' -and !$SkipRuntime)
    {
        Assert-NanoVideoFfmpeg $Root $RepositoryRoot $HostInfo
    }
    elseif ($Name -in @('dav1d', 'libvpx', 'svt-av1', 'opus'))
    {
        $module = switch ($Name) { 'libvpx' { 'vpx' } 'svt-av1' { 'SvtAv1Enc' } default { $Name } }
        $pc = Get-Content -LiteralPath (Join-Path $Root "lib/pkgconfig/$module.pc") -Raw
        if ($pc -notmatch ('(?m)^Version:\s*' + [regex]::Escape($package.version) + '\s*$'))
        {
            throw "Prepared $Name does not match the locked version."
        }
    }
}
