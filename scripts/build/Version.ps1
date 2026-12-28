function Test-NanoVideoReleaseTag
{
    param([string] $Tag)
    if ($Tag -cnotmatch '\Arel/(beta|stable)/((?:0|[1-9][0-9]{0,4})(?:\.(?:0|[1-9][0-9]{0,4})){3})\z') { return $false }
    return !@($Matches[2].Split('.') | Where-Object { [int]$_ -gt 65534 }).Count
}

function Get-NanoVideoBuildVersion
{
    param([string] $RepositoryRoot, [string] $Tag, [string] $Version, [switch] $Force, [switch] $RequireRelease)
    if ($Force -and !$Tag) { throw '测试包需要显式提供 -Tag。' }
    if ($Tag -and !(Test-NanoVideoReleaseTag $Tag))
    {
        throw "无效标签 $Tag，需使用 rel/beta/x.y.z.n 或 rel/stable/x.y.z.n，每段为 0–65534。"
    }
    if ($Version -and !(Test-NanoVideoReleaseTag "rel/stable/$Version")) { throw "-Version 必须为四段版本号，每段为 0–65534。" }
    $sha = ''
    $count = 0
    $selected = ''
    $required = $RequireRelease -or $Tag -or $Version
    $git = @('-C', $RepositoryRoot)
    if ((Test-Path -LiteralPath "$RepositoryRoot/.git") -and (Find-NanoVideoCommand git))
    {
        $sha = Invoke-CheckedTool git ($git + @('rev-parse', '--verify', 'HEAD'))
        if ((Invoke-CheckedTool git ($git + @('rev-parse', '--is-shallow-repository'))) -eq 'false')
        {
            $count = [int](Invoke-CheckedTool git ($git + @('rev-list', '--count', $sha)))
            if ($count -lt 1 -or $count -gt 65534) { throw "Git 构建号 $count 超出 1–65534。" }
            $headTags = (Invoke-CheckedTool git ($git + @('tag', '--points-at', $sha))) -split '\r?\n'
            $valid = @($headTags | Where-Object { Test-NanoVideoReleaseTag $_ })
            if ($Tag)
            {
                if ($Tag -cnotin $valid)
                {
                    if (!$Force) { throw "标签 $Tag 未指向当前 HEAD。" }
                    if (Invoke-CheckedTool git ($git + @('tag', '--list', $Tag))) { throw "标签 $Tag 指向其他提交。" }
                }
                $selected = $Tag
            }
            elseif ($valid.Count -gt 1) { throw 'HEAD 有多个发布标签，请用 -Tag 明确选择。' }
            elseif ($valid.Count -eq 1) { $selected = $valid[0] }
            elseif ($required) { throw '当前 HEAD 没有符合规则的发布标签。' }
        }
        elseif ($required) { throw '发布需要完整的 Git 历史，不能使用浅克隆。' }
    }
    elseif ($required) { throw '发布需要具备完整历史的 Git 仓库。' }
    $channel = 'dev'
    $base = '0.1.0'
    $sequence = 0
    if ($selected)
    {
        $parts = $selected.Split('/')
        if ($Version -and $Version -cne $parts[2]) { throw "-Version $Version 与 $selected 不匹配。" }
        $channel = $parts[1]
        $number = [version]$parts[2]
        $base = $number.ToString(3)
        $sequence = $number.Revision
    }
    $product = switch ($channel)
    {
        'stable' { $base }
        'beta' { "$base-beta.$sequence" }
        default { "$base-dev" }
    }
    return [pscustomobject]@{
        GitSha = $sha
        ReleaseTag = $selected
        Channel = $channel
        ReleaseSequence = $sequence
        BuildNumber = $count
        BaseVersion = $base
        ProductVersion = $product
        AssemblyVersion = "$base.0"
        FileVersion = "$base.$count"
        IsTestPackage = [bool]$Force
    }
}

function Get-NanoVideoVersionArguments
{
    param([object] $BuildVersion)
    @("-p:Version=$($BuildVersion.ProductVersion)", "-p:InformationalVersion=$($BuildVersion.ProductVersion)",
        "-p:AssemblyVersion=$($BuildVersion.AssemblyVersion)", "-p:FileVersion=$($BuildVersion.FileVersion)",
        '-p:IncludeSourceRevisionInInformationalVersion=false')
}
