#Requires -Version 7.2

function Get-NanoVideoDependencyManifest
{
    $manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../../native/sdk-dependencies.json') -Raw | ConvertFrom-Json -AsHashtable
    if ($manifest.schemaVersion -ne 1)
    {
        throw 'Unsupported project SDK manifest schema.'
    }
    return $manifest
}

function Get-NanoVideoProjectSdkRoot
{
    param([string] $RepositoryRoot, [object] $HostInfo, [string] $Name)
    $manifest = Get-NanoVideoDependencyManifest
    if (!$manifest.packages.ContainsKey($Name))
    {
        throw "Unknown project SDK: $Name."
    }
    $rid = Get-NanoVideoRuntimeIdentifier -HostInfo $HostInfo
    return Join-Path $RepositoryRoot ".dependencies/$rid/$Name/$($manifest.packages[$Name].version)"
}

function ConvertTo-NanoVideoCanonicalValue
{
    param([object] $Value)
    if ($Value -is [Collections.IDictionary])
    {
        $result = [ordered]@{}
        foreach ($key in $Value.Keys | Sort-Object)
        {
            $result[$key] = ConvertTo-NanoVideoCanonicalValue $Value[$key]
        }
        return $result
    }
    if ($Value -is [Collections.IEnumerable] -and $Value -isnot [string])
    {
        $result = @($Value | ForEach-Object { ConvertTo-NanoVideoCanonicalValue $_ })
        return ,$result
    }
    return $Value
}

function Get-NanoVideoSdkFingerprint
{
    param([hashtable] $Manifest, [string] $Name, [string] $Platform)
    $packages = [ordered]@{}
    $sources = [ordered]@{}
    foreach ($dependency in Get-NanoVideoSdkInstallOrder $Manifest @($Name) $Platform)
    {
        $package = $Manifest.packages[$dependency]
        $packages[$dependency] = $package
        $sourceNames = if ($Platform -eq 'Windows') { @($package.windows.source) } else { $package.sources }
        foreach ($source in $sourceNames)
        {
            $sources[$source] = $Manifest.sources[$source]
        }
    }
    $content = ConvertTo-NanoVideoCanonicalValue @{ RecipeRevision = $Manifest.recipeRevision; MinimumMacOS = $Manifest.minimumMacOS; Packages = $packages; Sources = $sources }
    $bytes = [Text.Encoding]::UTF8.GetBytes(($content | ConvertTo-Json -Depth 20 -Compress))
    return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)).ToLowerInvariant()
}

function Test-NanoVideoInstalledSdk
{
    param([string] $Root, [hashtable] $Manifest, [string] $Name, [object] $HostInfo)
    $receiptPath = Join-Path $Root '.nanovideo-sdk.json'
    if (!(Test-Path -LiteralPath $receiptPath -PathType Leaf))
    {
        return $false
    }
    try
    {
        $receipt = Get-Content -LiteralPath $receiptPath -Raw | ConvertFrom-Json -AsHashtable
        $rid = Get-NanoVideoRuntimeIdentifier -HostInfo $HostInfo
        if ($receipt.owner -ne 'NanoVideo' -or $receipt.name -ne $Name -or $receipt.rid -ne $rid -or
            $receipt.fingerprint -ne (Get-NanoVideoSdkFingerprint $Manifest $Name $HostInfo.Platform) -or
            $receipt.installPrefix -ne [IO.Path]::GetFullPath($Root) -or !$receipt.files.Count)
        {
            return $false
        }
        foreach ($file in $receipt.files.Keys)
        {
            $path = [IO.Path]::GetFullPath((Join-Path $Root $file))
            $boundary = [IO.Path]::GetFullPath($Root) + [IO.Path]::DirectorySeparatorChar
            if (!$path.StartsWith($boundary, [StringComparison]::OrdinalIgnoreCase) -or
                !(Test-Path -LiteralPath $path -PathType Leaf) -or
                (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $receipt.files[$file])
            {
                return $false
            }
        }
        return $true
    }
    catch
    {
        return $false
    }
}

function Assert-NanoVideoSdkReceipt
{
    param([string] $Root, [string] $RepositoryRoot, [object] $HostInfo, [string] $Name)
    if (!$RepositoryRoot -or !(Test-Path -LiteralPath (Join-Path $Root '.nanovideo-sdk.json') -PathType Leaf))
    {
        return
    }
    $manifest = Get-NanoVideoDependencyManifest
    foreach ($dependency in Get-NanoVideoSdkInstallOrder $manifest @($Name) $HostInfo.Platform)
    {
        $prefix = if ($dependency -eq $Name) { $Root } else { Get-NanoVideoProjectSdkRoot $RepositoryRoot $HostInfo $dependency }
        if (!(Test-NanoVideoInstalledSdk $prefix $manifest $dependency $HostInfo))
        {
            throw "Project SDK $dependency is incomplete or its lock changed. Run install-dependency.ps1 to repair it."
        }
    }
}
