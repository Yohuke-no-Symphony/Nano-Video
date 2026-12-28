#Requires -Version 7.2

function ConvertTo-NanoVideoNsisLiteral
{
    param([Parameter(Mandatory)][AllowEmptyString()][string] $Value, [switch] $CompileTime)
    if ($Value -match '[\x00-\x1f]') { throw 'NSIS strings cannot contain control characters.' }
    if ($Value.Contains('${')) { throw 'NSIS paths cannot contain preprocessor references.' }
    if ($CompileTime) { return $Value.Replace('"', '$\"') }
    return $Value.Replace('$', '$$').Replace('"', '$\"')
}

function Invoke-NanoVideoNsisCompiler
{
    param([string] $RepositoryRoot, [string] $Payload, [string] $OutputFile, [string] $ProductVersion,
        [string] $FileVersion, [string] $ScriptPath, [string] $Icon, [string] $License, [string] $NsisCompiler)
    $staging = Split-Path -Path $OutputFile -Parent
    $entries = @(Get-ChildItem -LiteralPath $Payload -Recurse -Force)
    if (@($entries | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count -or
        ((Get-Item -LiteralPath $Payload).Attributes -band [IO.FileAttributes]::ReparsePoint))
    {
        throw 'Windows installer payload cannot contain symbolic links or reparse points.'
    }
    $files = @($entries | Where-Object { !$_.PSIsContainer } | Sort-Object FullName)
    $paths = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($entry in $entries)
    {
        $relative = [IO.Path]::GetRelativePath($Payload, $entry.FullName).Replace('\', '/')
        if (!$paths.Add($relative)) { throw "Duplicate Windows installer path: $relative" }
    }

    $include = Join-Path $staging 'payload.nsh'
    $lines = [Collections.Generic.List[string]]::new()
    $lines.Add('!macro NanoVideoInstallFiles')
    foreach ($directory in $entries | Where-Object PSIsContainer | Sort-Object FullName)
    {
        $relative = [IO.Path]::GetRelativePath($Payload, $directory.FullName).Replace('/', '\')
        $lines.Add('CreateDirectory "$INSTDIR\' + (ConvertTo-NanoVideoNsisLiteral $relative) + '"')
    }
    foreach ($file in $files)
    {
        $relativeDirectory = [IO.Path]::GetRelativePath($Payload, $file.DirectoryName).Replace('/', '\')
        $target = if ($relativeDirectory -eq '.') { '$INSTDIR' } else { '$INSTDIR\' + (ConvertTo-NanoVideoNsisLiteral $relativeDirectory) }
        $lines.Add("SetOutPath `"$target`"")
        $lines.Add('File "/oname=' + (ConvertTo-NanoVideoNsisLiteral $file.Name) + '" "' + (ConvertTo-NanoVideoNsisLiteral $file.FullName -CompileTime) + '"')
    }
    $lines.Add('!macroend')
    $lines.Add('!macro NanoVideoCheckInstalledFiles')
    foreach ($file in $files)
    {
        $relative = [IO.Path]::GetRelativePath($Payload, $file.FullName).Replace('/', '\')
        $lines.Add('!insertmacro NanoVideoCheckFile "$INSTDIR\' + (ConvertTo-NanoVideoNsisLiteral $relative) + '"')
    }
    $lines.Add('!macroend')
    $lines.Add('!macro NanoVideoUninstallFiles')
    foreach ($file in $files)
    {
        $relative = [IO.Path]::GetRelativePath($Payload, $file.FullName).Replace('/', '\')
        $target = '$INSTDIR\' + (ConvertTo-NanoVideoNsisLiteral $relative)
        $lines.Add("Delete `"$target`"")
        $lines.Add('!insertmacro NanoVideoCheckDelete')
    }
    foreach ($directory in $entries | Where-Object PSIsContainer | Sort-Object { $_.FullName.Length } -Descending)
    {
        $relative = [IO.Path]::GetRelativePath($Payload, $directory.FullName).Replace('/', '\')
        $lines.Add('RMDir "$INSTDIR\' + (ConvertTo-NanoVideoNsisLiteral $relative) + '"')
    }
    $lines.Add('!macroend')
    [IO.File]::WriteAllLines($include, $lines, [Text.UTF8Encoding]::new($false))
    $definitions = [ordered]@{
        NANOVIDEO_PRODUCT_VERSION = $ProductVersion
        NANOVIDEO_FILE_VERSION = $FileVersion
        NANOVIDEO_OUTPUT_FILE = $OutputFile
        NANOVIDEO_ICON_FILE = (Resolve-Path -LiteralPath $Icon).ProviderPath
        NANOVIDEO_LICENSE_FILE = (Resolve-Path -LiteralPath $License).ProviderPath
        NANOVIDEO_PAYLOAD_INCLUDE = $include
        NANOVIDEO_ESTIMATED_SIZE = [math]::Ceiling(($files | Measure-Object Length -Sum).Sum / 1024)
    }
    $configuration = Join-Path $staging 'configuration.nsh'
    $content = foreach ($entry in $definitions.GetEnumerator())
    {
        '!define ' + $entry.Key + ' "' + (ConvertTo-NanoVideoNsisLiteral ([string]$entry.Value) -CompileTime) + '"'
    }
    [IO.File]::WriteAllLines($configuration, [string[]]$content, [Text.UTF8Encoding]::new($false))
    $option = if ($IsWindows) { '/' } else { '-' }
    Invoke-CheckedTool $NsisCompiler @("$($option)NOCD", "$($option)WX", "$($option)V3", "$($option)INPUTCHARSET",
        'UTF8', "$($option)DNANOVIDEO_CONFIG_FILE=$configuration", $ScriptPath) -Stream
}
