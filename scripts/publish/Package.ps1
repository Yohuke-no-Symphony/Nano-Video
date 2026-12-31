. "$PSScriptRoot/../build/CompilerSdk.ps1"
. "$PSScriptRoot/Verify.ps1"
. "$PSScriptRoot/Licenses.ps1"
. "$PSScriptRoot/Mac.ps1"
. "$PSScriptRoot/NsisInstaller.ps1"
. "$PSScriptRoot/WindowsInstaller.ps1"

function Publish-NanoVideo
{
    param([object] $Environment, [object] $BuildVersion, [string] $OutputDirectory, [string] $Configuration,
        [int] $Jobs, [string] $ToolsDirectory, [string] $SigningIdentity, [switch] $Release, [object] $Installer)
    $rid = $Environment.Rid
    $product = $BuildVersion.ProductVersion
    $name = "NanoVideo-$rid"
    $manifestName = "$name.manifest.json"
    $target = if ($OutputDirectory) { $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory) }
        elseif ($Release) { "$script:RepositoryRoot/artifacts/releases/$rid/$([DateTime]::UtcNow.ToString('yyyyMMdd-HHmmssfffZ'))-$([guid]::NewGuid().ToString('N').Substring(0,8))" }
        else { "$script:RepositoryRoot/artifacts/releases" }
    foreach ($file in $name, "$name.zip", $manifestName, "NanoVideo-$product-$rid.dmg", "NanoVideo-$product-$rid-setup.exe", "NanoVideo-$product-$rid-setup.exe.sig.json")
    {
        if (Test-Path -LiteralPath "$target/$file") { throw "发布目标已存在，请选择新的 -OutputDirectory。$target/$file" }
    }
    if ($ToolsDirectory)
    {
        $bin = (Resolve-Path -LiteralPath $ToolsDirectory).ProviderPath
        if ([IO.Directory]::Exists("$bin/bin")) { $bin = "$bin/bin" }
        Assert-NanoVideoToolDirectory $bin $Environment.Toolchain
    }
    $compilerSdk = Get-NanoVideoCompilerSdk $rid
    $sdkArchive = Save-NanoVideoCompilerSdk $compilerSdk
    Invoke-NanoVideoNativeBuild $Environment $Configuration $Jobs
    $work = Join-Path $target ('.publish-' + [guid]::NewGuid().ToString('N'))
    $ready = "$work/ready"
    $folder = "$ready/$name"
    $bundle = "$folder/NanoVideo.app"
    $payload = if ($IsMacOS) { "$bundle/Contents/MacOS" } else { $folder }
    $resources = if ($IsMacOS) { "$bundle/Contents/Resources" } else { $folder }
    $moved = [Collections.Generic.List[string]]::new()
    try
    {
        [void][IO.Directory]::CreateDirectory($payload)
        $managed = Join-Path $work 'managed'
        $common = @('-c', $Configuration, '-r', $rid, '--artifacts-path', $managed, '-m:1', '--self-contained','true','--disable-build-servers',
            '-p:PublishSingleFile=false','-p:PublishTrimmed=false','-p:PublishAot=false','-p:DebugSymbols=false','-p:DebugType=None') +
            (Get-NanoVideoVersionArguments $BuildVersion)
        foreach ($module in 'Desktop','Export.Worker','Scripting')
        {
            $stage = "$work/$module"
            Invoke-CheckedTool dotnet (@('publish', "src/NanoVideo.$module/NanoVideo.$module.csproj", '-o', $stage) + $common) -Stream
            Merge-NanoVideoPayload $stage $payload
        }
        # Resolve ASP.NET Core and desktop runtimes separately to prevent overwrites when merging files.
        Invoke-CheckedTool dotnet (@('publish', 'src/NanoVideo.Mcp/NanoVideo.Mcp.csproj', '-o', "$work/Mcp") + $common) -Stream
        Merge-NanoVideoPayload "$work/Mcp" "$payload/mcp"
        Test-NanoVideoResources $payload
        $native = Test-NanoVideoNativeManifest $payload $Environment $Configuration
        if ($ToolsDirectory)
        {
            [IO.Directory]::Delete("$payload/tools", $true)
            Copy-NanoVideoTools $Environment $bin "$payload/tools"
            foreach ($key in @($native.Files.Keys)) { if ($key.StartsWith('tools/')) { $native.Files.Remove($key) } }
        }
        Copy-NanoVideoLicenses $Environment $resources $managed
        if ($IsMacOS) { Initialize-NanoVideoBundle $bundle $BuildVersion }
        Test-NanoVideoPlatform $payload $Environment $SigningIdentity
        Copy-NanoVideoCompilerSdk $compilerSdk $sdkArchive $payload $resources $SigningIdentity
        if ($IsMacOS) { Set-NanoVideoMacSignature $bundle $SigningIdentity -Nested }
        foreach ($key in @($native.Files.Keys)) { $native.Files[$key] = (Get-FileHash -LiteralPath "$payload/$key").Hash }
        if ($ToolsDirectory)
        {
            $tools = Get-NanoVideoFileMap "$payload/tools"
            foreach ($key in $tools.Keys) { $native.Files["tools/$key"] = $tools[$key] }
        }
        $native | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath "$payload/native-manifest.json" -Encoding utf8NoBOM
        if ($IsMacOS)
        {
            Set-NanoVideoMacSignature "$payload/native-manifest.json" $SigningIdentity
            Set-NanoVideoMacSignature $bundle $SigningIdentity
            $null = Invoke-CheckedTool codesign @('--verify', '--deep', '--strict', $bundle)
        }
        Test-NanoVideoManagedPayload $payload $BuildVersion
        Test-NanoVideoOfflineExport $payload
        $archive = "$folder.zip"
        if ($IsMacOS)
        {
            $null = Invoke-CheckedTool ditto @('-c', '-k', '--sequesterRsrc', '--keepParent', $bundle, $archive)
            if ($Release) { New-NanoVideoDmg $bundle "$ready/NanoVideo-$product-$rid.dmg" $work }
        }
        else
        {
            [IO.Compression.ZipFile]::CreateFromDirectory($folder, $archive, [IO.Compression.CompressionLevel]::Optimal, $true)
            if ($Release)
            {
                $options = if ($Installer.Name -eq 'nano') { @{ NanoInstallerCompiler = $Installer.Path; Tag = $BuildVersion.ReleaseTag } }
                    else { @{ NsisCompiler = $Installer.Path } }
                $null = New-NanoVideoWindowsInstaller -RepositoryRoot $script:RepositoryRoot -PayloadDirectory $payload -PublishDirectory $ready -ProductVersion $product -FileVersion $BuildVersion.FileVersion -RuntimeIdentifier $rid @options
            }
        }
        Assert-NonemptyFile $archive
        $manifest = [ordered]@{ SchemaVersion = 1; RuntimeIdentifier = $rid; Configuration = $Configuration }
        foreach ($property in $BuildVersion.PSObject.Properties) { $manifest[$property.Name] = $property.Value }
        $manifest.Native = $native
        $manifest.CompilerSdk = $compilerSdk
        $manifest.Dependencies = Get-Content "$resources/licenses/nuget/packages.json" -Raw | ConvertFrom-Json -AsHashtable
        if ($Installer) { $manifest.Installer = @{ Name = $Installer.Name; Version = $Installer.Version } }
        $manifest.Files = Get-NanoVideoFileMap $ready
        $manifest | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath "$ready/$manifestName" -Encoding utf8NoBOM
        Test-NanoVideoPackage $ready $manifestName
        foreach ($entry in Get-ChildItem -LiteralPath $ready)
        {
            $destination = Join-Path $target $entry.Name
            if ($entry.PSIsContainer) { [IO.Directory]::Move($entry.FullName, $destination) }
            else { [IO.File]::Move($entry.FullName, $destination) }
            $moved.Add($destination)
        }
        Write-Host "发布已校验 $target/$manifestName"
    }
    catch
    {
        foreach ($path in $moved) { Move-Item -LiteralPath $path -Destination $ready }
        throw
    }
    finally
    {
        if ([IO.Directory]::Exists($work)) { [IO.Directory]::Delete($work, $true) }
    }
}
