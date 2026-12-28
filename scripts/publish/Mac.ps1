function Initialize-NanoVideoBundle
{
    param([string] $Bundle, [object] $Version)
    $minimum = (Get-NanoVideoDependencyManifest).minimumMacOS
    @"
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>CFBundleIdentifier</key><string>org.nanovideo.desktop</string>
  <key>CFBundleName</key><string>NanoVideo</string>
  <key>CFBundleDisplayName</key><string>NanoVideo</string>
  <key>CFBundleExecutable</key><string>NanoVideo.Desktop</string>
  <key>CFBundleIconFile</key><string>NanoVideo.icns</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>$($Version.BaseVersion)</string>
  <key>CFBundleVersion</key><string>$($Version.BuildNumber)</string>
  <key>LSMinimumSystemVersion</key><string>$minimum</string>
  <key>NSHighResolutionCapable</key><true/>
</dict></plist>
"@ | Set-Content -LiteralPath "$Bundle/Contents/Info.plist" -Encoding utf8NoBOM
    $null = Invoke-CheckedTool plutil @('-lint', "$Bundle/Contents/Info.plist")
    $icon = "$script:RepositoryRoot/src/NanoVideo.Desktop/Assets/AppIcon.png"
    $archive = [IO.BinaryWriter]::new([IO.File]::Create("$Bundle/Contents/Resources/NanoVideo.icns"))
    $raster = "$(Split-Path $Bundle)/icon.png"
    try
    {
        $archive.Write([Text.Encoding]::ASCII.GetBytes('icns'))
        $archive.Write([int]0)
        $size = 16
        foreach ($type in 'icp4','icp5','icp6','ic07','ic08','ic09','ic10')
        {
            $null = Invoke-CheckedTool sips @('-Z', "$size", $icon, '--out', $raster)
            $bytes = [IO.File]::ReadAllBytes($raster)
            $archive.Write([Text.Encoding]::ASCII.GetBytes($type))
            $archive.Write([Net.IPAddress]::HostToNetworkOrder([int]($bytes.Length + 8)))
            $archive.Write($bytes)
            $size *= 2
        }
        [void]$archive.Seek(4, [IO.SeekOrigin]::Begin)
        $archive.Write([Net.IPAddress]::HostToNetworkOrder([int]$archive.BaseStream.Length))
    }
    finally
    {
        $archive.Dispose()
        [IO.File]::Delete($raster)
    }
}

function Set-NanoVideoMacSignature
{
    param([string] $Target, [string] $Identity, [switch] $Nested)
    $options = @('--force', '--sign', $Identity)
    if ($Nested) { $options += '--deep' }
    if ($Identity -eq '-') { $options += '--timestamp=none' }
    $null = Invoke-CheckedTool codesign ($options + $Target)
}

function New-NanoVideoDmg
{
    param([string] $Bundle, [string] $Image, [string] $Work)
    $stage = [IO.Directory]::CreateDirectory("$Work/image").FullName
    $mount = [IO.Directory]::CreateDirectory("$Work/mounted").FullName
    $null = Invoke-CheckedTool ditto @('--rsrc', '--extattr', '--acl', $Bundle, "$stage/NanoVideo.app")
    $null = Invoke-CheckedTool ln @('-s', '/Applications', "$stage/Applications")
    $null = Invoke-CheckedTool hdiutil @('create', '-srcfolder', $stage, '-volname', 'NanoVideo', '-format', 'UDZO', $Image)
    $null = Invoke-CheckedTool hdiutil @('verify', $Image)
    $null = Invoke-CheckedTool hdiutil @('attach', '-readonly', '-nobrowse', '-mountpoint', $mount, $Image)
    try
    {
        $null = Invoke-CheckedTool codesign @('--verify', '--deep', '--strict', "$mount/NanoVideo.app")
        Assert-MatchingFile "$Bundle/Contents/Info.plist" "$mount/NanoVideo.app/Contents/Info.plist"
        Assert-MatchingFile "$Bundle/Contents/MacOS/native-manifest.json" "$mount/NanoVideo.app/Contents/MacOS/native-manifest.json"
        if ((Get-Item -LiteralPath "$mount/Applications").LinkTarget -ne '/Applications') { throw 'DMG 的 Applications 链接异常。' }
    }
    finally
    {
        $null = Invoke-CheckedTool hdiutil @('detach', $mount)
    }
}
