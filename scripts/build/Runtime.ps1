function Get-MacLibraryReferences
{
    param([string] $Path)
    $commands = Invoke-CheckedTool otool @('-arch', 'arm64', '-l', $Path)
    $pattern = '(?m)^\s*cmd LC_(?:LOAD|LOAD_WEAK|REEXPORT|LAZY_LOAD|LOAD_UPWARD)_DYLIB\s+cmdsize \d+\s+name (.+?) \(offset \d+\)'
    foreach ($entry in [regex]::Matches($commands, $pattern))
    {
        $reference = $entry.Groups[1].Value
        if ($reference -notmatch '^/(usr/lib|System)/') { $reference }
    }
}

function Copy-MacMediaRuntime
{
    param([string[]] $Binaries, [string] $Sdk, [string] $Destination)
    $pending = [Collections.Generic.Queue[string]]::new()
    $seen = @{}
    foreach ($path in $Binaries) { $pending.Enqueue($path) }
    while ($pending.Count)
    {
        $source = $pending.Dequeue()
        $name = [IO.Path]::GetFileName($source)
        if ($seen.ContainsKey($name))
        {
            if ($source -cne $seen[$name]) { Assert-MatchingFile $source $seen[$name] }
            continue
        }
        $seen[$name] = $source
        $target = [IO.Path]::GetFullPath("$Destination/$name")
        if ($source -cne $target) { [IO.File]::Copy($source, $target, $true) }
        $null = Invoke-CheckedTool chmod @('u+wx', $target)
        $null = Invoke-CheckedTool lipo @($target, '-verify_arch', 'arm64')
        $changes = @()
        if ($name.EndsWith('.dylib')) { $changes += @('-id', "@loader_path/$name") }
        foreach ($reference in Get-MacLibraryReferences $source)
        {
            $leaf = [IO.Path]::GetFileName($reference)
            $parent = Split-Path $source
            $dependency = $reference.Replace('@loader_path', $parent).Replace('@executable_path', $parent).Replace('@rpath', "$Sdk/lib")
            if (![IO.File]::Exists($dependency)) { $dependency = "$Sdk/lib/$leaf" }
            Assert-NonemptyFile $dependency
            $dependencyFile = Get-Item -LiteralPath $dependency
            if ($dependencyFile.LinkTarget) { $dependencyFile = $dependencyFile.ResolveLinkTarget($true) }
            $leaf = $dependencyFile.Name
            $pending.Enqueue($dependencyFile.FullName)
            if ($reference -cne "@loader_path/$leaf") { $changes += @('-change', $reference, "@loader_path/$leaf") }
        }
        $commands = Invoke-CheckedTool otool @('-l', $target)
        foreach ($match in [regex]::Matches($commands, '(?s)cmd LC_RPATH\s+cmdsize \d+\s+path (/.*?) \(offset \d+\)'))
        {
            $changes += @('-delete_rpath', $match.Groups[1].Value)
        }
        if ($changes.Count) { $null = Invoke-CheckedTool install_name_tool ($changes + $target) }
        $null = Invoke-CheckedTool codesign @('--force', '--sign', '-', '--timestamp=none', $target)
    }
}

function Get-WindowsImports
{
    param([string] $Path)
    $reader = [Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($Path))
    try
    {
        if ($reader.PEHeaders.CorHeader) { return }
        if ($reader.PEHeaders.CoffHeader.Machine -ne 'Amd64') { throw "需要 Windows x64 原生文件 $Path" }
        $table = $reader.PEHeaders.PEHeader.ImportTableDirectory
        if (!$table.Size) { return }
        $imports = $reader.GetSectionData($table.RelativeVirtualAddress).GetReader(0, $table.Size)
        while ($imports.RemainingBytes -ge 20)
        {
            $imports.Offset += 12
            $address = $imports.ReadInt32()
            if (!$address) { break }
            $imports.Offset += 4
            $data = $reader.GetSectionData($address).GetReader()
            while ($data.ReadByte() -ne 0) { }
            $length = $data.Offset - 1
            $data.Offset = 0
            $name = $data.ReadUTF8($length)
            if ($name -notmatch '^[a-z0-9_+.-]+$') { throw "无效的导入名 $name 来自 $Path。" }
            if ($name -match '^(api-ms-win-|ext-ms-win-)') { continue }
            if ($name -notmatch '^(vcruntime|msvcp\d|concrt|vccorlib|libstdc|libgcc|libwinpthread|av(codec|util|format|device|filter)-|sw(scale|resample)-)' -and
                [IO.File]::Exists([IO.Path]::Combine([Environment]::SystemDirectory, $name))) { continue }
            $name
        }
    }
    finally { $reader.Dispose() }
}

function Copy-WindowsMediaRuntime
{
    param([string[]] $Binaries, [string[]] $Search, [string] $Destination)
    $pending = [Collections.Generic.Queue[string]]::new()
    $seen = @{}
    foreach ($path in $Binaries) { $pending.Enqueue($path) }
    while ($pending.Count)
    {
        $source = $pending.Dequeue()
        $name = [IO.Path]::GetFileName($source)
        if ($seen.ContainsKey($name)) { continue }
        $seen[$name] = $true
        $target = [IO.Path]::GetFullPath("$Destination/$name")
        if ($target -ne [IO.Path]::GetFullPath($source)) { [IO.File]::Copy($source, $target, $true) }
        foreach ($dependency in Get-WindowsImports $target)
        {
            $path = $Search | ForEach-Object { Join-Path $_ $dependency } | Where-Object { [IO.File]::Exists($_) } | Select-Object -First 1
            if (!$path) { throw "$name 缺少依赖 $dependency。" }
            $pending.Enqueue($path)
        }
    }
}

function Test-NanoVideoAbi
{
    param([string] $Library)
    # Both entry points take no arguments and return 32-bit integers. Direct calls avoid Add-Type dependencies on host reference assemblies.
    $probe = [Reflection.Emit.DynamicMethod]::new('NanoVideoAbiProbe', [int], [type[]]@([IntPtr]))
    $il = $probe.GetILGenerator()
    $il.Emit([Reflection.Emit.OpCodes]::Ldarg_0)
    $il.EmitCalli([Reflection.Emit.OpCodes]::Calli, [Runtime.InteropServices.CallingConvention]::Cdecl, [int], [type]::EmptyTypes)
    $il.Emit([Reflection.Emit.OpCodes]::Ret)
    $call = $probe.CreateDelegate([Func[IntPtr,int]])

    $handle = [Runtime.InteropServices.NativeLibrary]::Load([IO.Path]::GetFullPath($Library), [object].Assembly,
        [Runtime.InteropServices.DllImportSearchPath]::UseDllDirectoryForDependencies -bor
        [Runtime.InteropServices.DllImportSearchPath]::System32)
    try
    {
        foreach ($entry in 'nv_media_abi_version','nv_media_check_runtime')
        {
            $address = [Runtime.InteropServices.NativeLibrary]::GetExport($handle, $entry)
            $expected = if ($entry -eq 'nv_media_abi_version') { 2 } else { 0 }
            $actual = $call.Invoke($address)
            if ($actual -ne $expected) { throw "$Library 的 $entry 返回 $actual，与预期 $expected 不匹配。" }
        }
    }
    finally { [Runtime.InteropServices.NativeLibrary]::Free($handle) }
}

function Copy-NanoVideoTools
{
    param([object] $Environment, [string] $Bin, [string] $Destination)
    [void][IO.Directory]::CreateDirectory($Destination)
    if ($IsMacOS)
    {
        Copy-MacMediaRuntime @("$Bin/ffmpeg", "$Bin/ffprobe") $Environment.Sdk $Destination
    }
    else
    {
        Copy-WindowsMediaRuntime @("$Bin/ffmpeg.exe", "$Bin/ffprobe.exe") @($Bin, "$($Environment.Sdk)/bin", "$($Environment.Crt)/bin") $Destination
    }
    Assert-NanoVideoToolDirectory $Destination $Environment.Toolchain
}
