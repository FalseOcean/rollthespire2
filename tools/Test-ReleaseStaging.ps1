#Requires -Version 7.0
<#
.SYNOPSIS
Compare staged RT2 release files with an explicitly selected candidate receipt.
.DESCRIPTION
Reads the downloads, release-notes and workshop-candidate directories without uploading,
extracting archives or executing the packaged assembly or project. Checks embedded resources
against the source ZIP's explicit RT2 declarations. The optional ApprovedChannelCopy
JSON maps deliberate copy variants (for example "github.en") to ordered strings.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PublicationDirectory,
    [Parameter(Mandatory)][string]$CandidateReceipt,
    [string]$ApprovedChannelCopy
)

$ErrorActionPreference = 'Stop'
$publication = (Resolve-Path -LiteralPath $PublicationDirectory).Path
$candidate = Get-Content -LiteralPath $CandidateReceipt -Raw -Encoding utf8 | ConvertFrom-Json -AsHashtable
$version = $candidate.version
if ($version -cnotmatch '^\d+\.\d+\.\d+$' -or $candidate.sourceCommit -cnotmatch '^[0-9a-fA-F]{40}$') {
    throw 'Candidate receipt must identify a release version and full source commit.'
}
$modName = "RolltheSpire2-$version.zip"
$sourceName = "RolltheSpire2-$version-source.zip"
$dllName = 'RolltheSpire2.dll'
$manifestName = 'RolltheSpire2.json'
$sumName = 'SHA256SUMS.txt'
$modMembers = [ordered]@{
    'RolltheSpire2/RolltheSpire2.dll' = $dllName
    'RolltheSpire2/RolltheSpire2.json' = $manifestName
    'INSTALL.txt' = 'INSTALL.txt'
    'LICENSE' = 'LICENSE'
    'THIRD_PARTY_NOTICES.md' = 'THIRD_PARTY_NOTICES.md'
}
foreach ($name in $modName, $sourceName) {
    if ($candidate.packages[$name] -notmatch '^[0-9a-f]{64}$') { throw "Candidate package SHA-256 missing: $name" }
}
foreach ($name in $modMembers.Values) {
    if ($candidate.workshopContent[$name] -notmatch '^[0-9a-f]{64}$') { throw "Candidate Workshop SHA-256 missing: $name" }
}
foreach ($name in $candidate.workshopContent.Keys) {
    if ($name -cnotmatch '^[A-Za-z0-9_-][A-Za-z0-9_.-]*$' -or $candidate.workshopContent[$name] -notmatch '^[0-9a-f]{64}$') {
        throw "Invalid candidate Workshop file or SHA-256: $name"
    }
}

$copy = @{}
if ($ApprovedChannelCopy) {
    $copy = Get-Content -LiteralPath $ApprovedChannelCopy -Raw -Encoding utf8 | ConvertFrom-Json -AsHashtable
    if ($copy -isnot [System.Collections.IDictionary]) { throw 'Approved channel copy must be a JSON object.' }
    foreach ($key in $copy.Keys) {
        if ($key -cnotmatch '^(github|workshopChangelog|workshopHome)\.(en|zh)$' -or $copy[$key] -isnot [array] -or
            $copy[$key].Count -eq 0 -or @($copy[$key] | Where-Object { $_ -isnot [string] -or -not $_.Trim() }).Count) {
            throw "Invalid approved channel copy: $key"
        }
    }
}

$failures = [Collections.Generic.List[string]]::new()
function Test-Area([string]$AreaLabel, [scriptblock]$Check) {
    try { & $Check }
    catch { $failures.Add("${AreaLabel}: $($_.Exception.Message)") }
}

function Assert-Equal($Expected, $Actual, [string]$What) {
    if ($Expected -cne $Actual) { throw "$What differs (expected '$Expected', found '$Actual')." }
}

function Assert-Members($Expected, $Actual) {
    $difference = Compare-Object -ReferenceObject @($Expected) -DifferenceObject @($Actual) -CaseSensitive
    if ($difference) {
        $members = ($difference | ForEach-Object { "$($_.SideIndicator) $($_.InputObject)" }) -join ', '
        throw "File set differs (<= missing, => extra): $members"
    }
}

function Read-ZipBytes($Archive, [string]$Name) {
    $entries = @($Archive.Entries | Where-Object FullName -CEQ $Name)
    if ($entries.Count -ne 1) { throw "Expected one ZIP entry: $Name" }
    $stream = $entries[0].Open()
    $memory = [IO.MemoryStream]::new()
    try {
        $stream.CopyTo($memory)
        return ,$memory.ToArray()
    } finally {
        $stream.Dispose()
        $memory.Dispose()
    }
}

function Read-ZipText($Archive, [string]$Name) {
    [Text.UTF8Encoding]::new($false, $true).GetString((Read-ZipBytes $Archive $Name)).TrimStart([char]0xfeff)
}

function Read-Notes([string]$Json) {
    $blocks = ($Json | ConvertFrom-Json -AsHashtable).Blocks
    $indices = @(for ($i = 0; $i -lt $blocks.Count; $i++) {
        if ($blocks[$i].Type -ceq 'Heading' -and $blocks[$i].ReleaseVersion -ceq $version) { $i }
    })
    if ($indices.Count -ne 1) { throw "Expected one release section for $version." }
    # A release ends at the next version heading, regardless of its layout.
    $lines = [Collections.Generic.List[string]]::new()
    $bullets = [Collections.Generic.List[string]]::new()
    for ($i = $indices[0] + 1; $i -lt $blocks.Count; $i++) {
        $block = $blocks[$i]
        if ($block.Type -ceq 'Heading' -and $block.ReleaseVersion) { break }
        if ($block.Type -ceq 'BulletList') {
            if (-not $block.Items) { throw "Empty list in release $version." }
            foreach ($item in $block.Items) {
                $bullets.Add($item)
                $lines.Add($item)
            }
        } elseif ($block.Type -cin 'Paragraph', 'Callout', 'Heading') {
            $lines.Add($block.Text)
        } else { throw "Unexpected block in release ${version}: $($block.Type)." }
    }
    if (-not $lines.Count -or $lines.Exists({ param($line) [string]::IsNullOrWhiteSpace($line) })) {
        throw "Missing text in release $version."
    }
    @{ Lines = $lines.ToArray(); Bullets = $bullets.ToArray() }
}

function Read-AssemblyRelease([byte[]]$Bytes) {
    $stream = [IO.MemoryStream]::new($Bytes, $false)
    $pe = [System.Reflection.PortableExecutable.PEReader]::new($stream)
    try {
        $metadata = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
        $directory = $pe.PEHeaders.CorHeader.ResourcesDirectory
        $resources = $pe.GetSectionData($directory.RelativeVirtualAddress)
        $info = @{
            Version = $metadata.GetAssemblyDefinition().Version.ToString(3)
            Resources = [Collections.Generic.Dictionary[string,byte[]]]::new([StringComparer]::Ordinal)
        }
        foreach ($handle in $metadata.ManifestResources) {
            $resource = $metadata.GetManifestResource($handle)
            $name = $metadata.GetString($resource.Name)
            if (-not $resource.Implementation.IsNil) { throw "Resource is not embedded: $name" }
            $offset = [int]$resource.Offset
            $blob = $resources.GetReader($offset, $directory.Size - $offset)
            $data = $blob.ReadBytes($blob.ReadInt32())
            if (-not $info.Resources.TryAdd($name, $data)) { throw "Duplicate DLL resource: $name" }
            if ($name -cmatch '^RolltheSpire2\.Texts\.(en|zh)\.DeveloperNotes\.release\.json(\.gz)?$') {
                $language = $Matches[1]
                $payload = [IO.MemoryStream]::new($data, $false)
                if ($Matches[2]) { $payload = [IO.Compression.GZipStream]::new($payload, [IO.Compression.CompressionMode]::Decompress) }
                $reader = [IO.StreamReader]::new($payload, [Text.UTF8Encoding]::new($false, $true), $false)
                try { $info[$language] = $reader.ReadToEnd().TrimStart([char]0xfeff) }
                finally { $reader.Dispose() }
            }
        }
        foreach ($handle in $metadata.TypeDefinitions) {
            $type = $metadata.GetTypeDefinition($handle)
            if ($metadata.GetString($type.Namespace) -cne 'RolltheSpire2.Compatibility' -or
                $metadata.GetString($type.Name) -cne 'RuntimeVersionCompatibility') { continue }
            foreach ($fieldHandle in $type.GetFields()) {
                $field = $metadata.GetFieldDefinition($fieldHandle)
                $name = $metadata.GetString($field.Name)
                if ($name -cnotin 'SupportedStableVersion', 'SupportedBetaVersion') { continue }
                $constant = $metadata.GetConstant($field.GetDefaultValue())
                $info[$name] = [Text.Encoding]::Unicode.GetString($metadata.GetBlobBytes($constant.Value))
            }
        }
        $info
    } finally {
        $pe.Dispose()
        $stream.Dispose()
    }
}

# Interpret only RT2's literal paths, directory globs and known gzip transforms.
# Never load MSBuild, resolve imports or run code supplied by the source archive.
function Get-DeclaredResources($Archive, [string]$Root) {
    $xml = Read-ZipText $Archive "$($Root)RolltheSpire2.csproj"
    $settings = [Xml.XmlReaderSettings]::new()
    $settings.DtdProcessing = [Xml.DtdProcessing]::Prohibit
    $settings.XmlResolver = $null
    $reader = [Xml.XmlReader]::Create([IO.StringReader]::new($xml), $settings)
    $project = [Xml.XmlDocument]::new()
    try { $project.Load($reader) } finally { $reader.Dispose() }
    $namespaces = $project.SelectNodes('/Project/PropertyGroup/RootNamespace')
    if ($namespaces.Count -ne 1 -or $namespaces[0].InnerText -cnotmatch '^[\w.]+$' -or
        $namespaces[0].HasAttribute('Condition') -or $namespaces[0].ParentNode.HasAttribute('Condition')) {
        throw 'Expected one unconditional literal RootNamespace.'
    }
    $namespace = $namespaces[0].InnerText

    $files = [Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
    foreach ($entry in $Archive.Entries) {
        if (-not $entry.Name -or -not $entry.FullName.StartsWith($Root, [StringComparison]::Ordinal)) { continue }
        $path = $entry.FullName.Substring($Root.Length)
        if (-not $files.TryAdd($path, $entry)) { throw "Duplicate source ZIP entry: $path" }
    }
    $expected = [Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
    foreach ($item in $project.SelectNodes('//EmbeddedResource | //_Rt2CostReference | //_Rt2Text')) {
        $include = $item.GetAttribute('Include').Replace('\', '/')
        $logical = $item.GetAttribute('LogicalName')
        $gzip = $item.LocalName -cin '_Rt2CostReference', '_Rt2Text'
        if ($item.ParentNode.ParentNode -ne $project.DocumentElement -or $item.ParentNode.LocalName -cne 'ItemGroup' -or
            $item.ParentNode.HasAttribute('Condition') -or $item.HasChildNodes -or
            $item.SelectSingleNode('@*[name()!="Include" and name()!="LogicalName" and name()!="WithCulture"]') -or
            $item.GetAttribute('WithCulture') -cnotin '', 'false' -or
            $logical -cnotmatch '^[\w.-]*(?:%\(Filename\)%\(Extension\))?$' -or
            $include -cnotmatch '^(?<dir>(?:[\w.-]+/)*)(?<tree>\*\*/)?(?<leaf>\*\.[\w.-]+|[\w.-]+)$') {
            throw "Unsupported resource declaration: $($item.OuterXml)"
        }
        $pattern = '^' + [regex]::Escape($Matches.dir)
        if ($Matches.tree) { $pattern += '(?:[^/]+/)*' }
        $pattern += [regex]::Escape($Matches.leaf).Replace('\*', '[^/]*') + '$'
        $paths = @($files.Keys -cmatch $pattern)
        # Wildcards can silently yield nothing in both an incomplete checkout and its DLL.
        if (-not $paths.Count) { $failures.Add("Source resource declarations: No source ZIP files match $include") }
        foreach ($path in $paths) {
            $entry = $files[$path]
            $name = if ($logical) { $logical.Replace('%(Filename)%(Extension)', $entry.Name) }
                    elseif ($item.LocalName -ceq '_Rt2Text') {
                        $folder = $path.Substring(0, $path.Length - $entry.Name.Length).Replace('/', '.').Replace('-', '_')
                        "$namespace.$folder$($entry.Name).gz"
                    }
                    else { "$namespace." + $path.Replace('/', '.') }
            if (-not $expected.TryAdd($name, @{ Entry = $entry; Gzip = $gzip })) {
                throw "Duplicate declared resource: $name"
            }
        }
    }
    if (-not $expected.Count) { throw 'No explicit resource declarations found.' }
    $expected
}

function Test-EmbeddedResources($Archive, [string]$Root, $Actual) {
    $expected = Get-DeclaredResources $Archive $Root
    foreach ($name in $expected.Keys) {
        Test-Area "Embedded resource $name" {
            $item = $expected[$name]
            if (-not $Actual.ContainsKey($name)) { throw "Missing from DLL ($($item.Entry.FullName))." }
            $sourceStream = $item.Entry.Open()
            $embedded = [IO.MemoryStream]::new($Actual[$name], $false)
            try {
                # The build compresses cost tables and localized texts. Already packed
                # inputs (.br, .hist.gz, .signatures.gz) are embedded byte for byte.
                if ($item.Gzip) { $embedded = [IO.Compression.GZipStream]::new($embedded, [IO.Compression.CompressionMode]::Decompress) }
                $sourceHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($sourceStream))
                $dllHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($embedded))
                Assert-Equal $sourceHash $dllHash "$($item.Entry.FullName) SHA-256"
            } finally {
                $embedded.Dispose()
                $sourceStream.Dispose()
            }
        }
    }
    foreach ($name in $Actual.Keys) {
        if (-not $expected.ContainsKey($name)) { $failures.Add("Embedded resource $($name): Not declared by source ZIP.") }
    }
}

function Assert-Items([string[]]$Expected, [string[]]$Actual, [string]$Label = 'Bullet') {
    Assert-Equal $Expected.Count $Actual.Count "$Label count"
    for ($i = 0; $i -lt $Expected.Count; $i++) {
        Assert-Equal $Expected[$i].Trim() $Actual[$i].Trim() "$Label $($i + 1)"
    }
}

function Assert-ChannelItems([string]$Channel, [string]$Language, [string]$Body) {
    $key = "$Channel.$Language"
    $expected = $gameNotes[$Language].Bullets
    if ($copy.Contains($key)) {
        $expected = $copy[$key]
    } else {
        $offset = 0
        foreach ($line in $gameNotes[$Language].Lines) {
            $text = $line.Trim()
            $at = $Body.IndexOf($text, $offset, [StringComparison]::Ordinal)
            if ($at -lt 0) { throw "Missing or out-of-order text for ${key}: $text" }
            $offset = $at + $text.Length
        }
    }
    $items = @([regex]::Matches($Body, '(?m)^[ \t]*(?:[-*][ \t]+|\[\*\][ \t]*)([^\r\n]+)') |
        ForEach-Object { $_.Groups[1].Value })
    Assert-Items $expected $items
}

function Get-Section([string]$Text, [string]$Heading, [string]$NextHeading) {
    $pattern = "(?ms)^$Heading[ \t]*\r?\n(.*?)(?=^$NextHeading|\z)"
    $matches = [regex]::Matches($Text, $pattern)
    if ($matches.Count -ne 1) { throw 'Expected one current release section.' }
    $matches[0].Groups[1].Value
}

function Assert-Support([string]$Text, [string]$Language) {
    $pattern = if ($Language -ceq 'zh') {
        '正式版\s+\*{0,2}(?<stable>\d+\.\d+\.\d+)\*{0,2}\s*(?:与|和)\s*(?:公开)?测试版\s+\*{0,2}(?<beta>\d+\.\d+\.\d+)'
    } else {
        '\bstable\s+\*{0,2}(?<stable>\d+\.\d+\.\d+)\*{0,2}\s+and\s+(?:public\s+)?beta\s+\*{0,2}(?<beta>\d+\.\d+\.\d+)'
    }
    $claim = [regex]::Matches($Text, $pattern)
    if ($claim.Count -ne 1) { throw 'Expected one stable/beta compatibility statement.' }
    Assert-Equal $assembly.SupportedStableVersion $claim[0].Groups['stable'].Value 'Stable game version'
    Assert-Equal $assembly.SupportedBetaVersion $claim[0].Groups['beta'].Value 'Beta game version'
}

$downloads = Join-Path $publication 'downloads'
$workshop = Join-Path $publication 'workshop-candidate'
$notes = Join-Path $publication 'release-notes'
$actualHashes = @{}
foreach ($name in $modName, $sourceName, $sumName) {
    Test-Area "Download $name" {
        $actualHashes[$name] = (Get-FileHash -LiteralPath (Join-Path $downloads $name)).Hash
        if ($candidate.packages.Contains($name)) {
            Assert-Equal $candidate.packages[$name].ToUpperInvariant() $actualHashes[$name] 'Candidate SHA-256'
        }
    }
}
Test-Area 'Download checksum list' {
    $sums = @{}
    foreach ($line in Get-Content -LiteralPath (Join-Path $downloads $sumName) -Encoding utf8) {
        if (-not $line.Trim()) { continue }
        if ($line -notmatch '^(?<hash>[0-9a-f]{64})[ \t]+\*?(?<file>[^\\/]+)$') { throw 'Malformed SHA256SUMS entry.' }
        $name = $Matches.file
        if ($sums.ContainsKey($name)) { throw "Duplicate checksum: $name" }
        $sums[$name] = $Matches.hash.ToUpperInvariant()
    }
    Assert-Members @($modName, $sourceName) $sums.Keys
    foreach ($name in $modName, $sourceName) { Assert-Equal $actualHashes[$name] $sums[$name] "$name SHA-256" }
}

Test-Area 'Workshop staged item ID' {
    Assert-Equal '3755166888' (Get-Content -LiteralPath (Join-Path $workshop 'mod_id.txt') -Raw).Trim() 'Item ID'
}
$payload = Join-Path $workshop 'content'
Test-Area 'Workshop staged file set' {
    $files = @(Get-ChildItem -LiteralPath $payload -Recurse -Force -File | ForEach-Object {
        [IO.Path]::GetRelativePath($payload, $_.FullName).Replace('\', '/')
    })
    $expected = @($candidate.workshopContent.Keys | ForEach-Object { "RolltheSpire2/$_" })
    Assert-Members $expected $files
}
foreach ($name in $candidate.workshopContent.Keys) {
    Test-Area "Workshop staged $name" {
        $actual = (Get-FileHash -LiteralPath (Join-Path $payload "RolltheSpire2/$name")).Hash
        Assert-Equal $candidate.workshopContent[$name].ToUpperInvariant() $actual 'Candidate SHA-256'
    }
}

$archives = @{}
try {
    foreach ($name in $modName, $sourceName) {
        Test-Area "Read archive $name" { $archives[$name] = [IO.Compression.ZipFile]::OpenRead((Join-Path $downloads $name)) }
    }
    if ($archives.ContainsKey($modName)) {
        $mod = $archives[$modName]
        $source = $archives[$sourceName]
        $sourceRoot = 'RolltheSpire2/'
        Test-Area 'Manual ZIP file set' {
            Assert-Members $modMembers.Keys @($mod.Entries | Where-Object Name | ForEach-Object FullName)
        }
        foreach ($entry in $modMembers.GetEnumerator()) {
            Test-Area "Manual ZIP $($entry.Value)" {
                $bytes = Read-ZipBytes $mod $entry.Key
                $actual = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
                Assert-Equal $candidate.workshopContent[$entry.Value].ToUpperInvariant() $actual 'Candidate SHA-256'
            }
        }
        $gameNotes = @{}
        $release = @{}
        $dllEntry = "RolltheSpire2/$dllName"
        Test-Area 'Packaged DLL and manifest' {
            $release.Assembly = Read-AssemblyRelease (Read-ZipBytes $mod $dllEntry)
            $manifest = Read-ZipText $mod "RolltheSpire2/$manifestName"
            Assert-Equal $version ($manifest | ConvertFrom-Json -AsHashtable).version 'Mod manifest version'
            Assert-Equal $version $release.Assembly.Version 'Assembly version'
            if ($source) {
                $sourceManifest = Read-ZipText $source "$sourceRoot$manifestName"
                if ($sourceManifest.Replace("`r`n", "`n") -cne $manifest.Replace("`r`n", "`n")) {
                    throw 'Public source manifest differs from the packaged manifest.'
                }
            }
        }
        if ($release.ContainsKey('Assembly')) {
            $assembly = $release.Assembly
            if ($source) {
                Test-Area 'Source resource declarations' { Test-EmbeddedResources $source $sourceRoot $assembly.Resources }
            }
            $channel = @{}
            Test-Area 'Workshop uploader metadata' {
                $channel.Uploader = Get-Content -LiteralPath (Join-Path $workshop 'workshop.json') -Raw -Encoding utf8 | ConvertFrom-Json -AsHashtable
                if (-not $channel.Uploader.description -or -not $channel.Uploader.changeNote) {
                    throw 'Workshop description and changeNote are required in the staged metadata.'
                }
            }
            Test-Area 'GitHub staged body' {
                $channel.GitHub = Get-Content -LiteralPath (Join-Path $notes "github-$version.bilingual.md") -Raw -Encoding utf8
            }
            foreach ($language in 'zh', 'en') {
                $locale = if ($language -ceq 'zh') { 'zh-CN' } else { 'en-US' }
                $heading = if ($language -ceq 'zh') { '简体中文' } else { 'English' }
                $pageHeading = if ($language -ceq 'zh') { '当前版本' } else { 'Current version' }
                Test-Area "In-game notes $language" { $gameNotes[$language] = Read-Notes $assembly[$language] }
                if (-not $gameNotes.ContainsKey($language)) { continue }
                Test-Area "Public source notes $language" {
                    if (-not $source) { return }
                    $json = Read-ZipText $source "${sourceRoot}Texts/$language/DeveloperNotes/release.json"
                    $sourceNotes = Read-Notes $json
                    Assert-Items $gameNotes[$language].Lines $sourceNotes.Lines 'Release text'
                    Assert-Items $gameNotes[$language].Bullets $sourceNotes.Bullets
                }
                Test-Area "GitHub copy $language" {
                    if (-not $channel.ContainsKey('GitHub')) { return }
                    $section = Get-Section $channel.GitHub "##[ \t]+$heading" '##[ \t]+'
                    Assert-ChannelItems github $language $section
                }
                Test-Area "Workshop changelog $locale" {
                    $note = Get-Content -LiteralPath (Join-Path $notes "workshop-$version.$locale.txt") -Raw -Encoding utf8
                    Assert-Equal "RolltheSpire2 $version" (($note.Trim() -split '\r?\n')[0].Trim()) 'Changelog heading'
                    Assert-ChannelItems workshopChangelog $language $note
                    if ($language -ceq 'en' -and $channel.Uploader) {
                        Assert-Equal ($note.Replace("`r`n", "`n").Trim()) (([string]$channel.Uploader.changeNote).Replace("`r`n", "`n").Trim()) 'Uploader changelog'
                    }
                }
                Test-Area "Workshop homepage $locale" {
                    $page = Get-Content -LiteralPath (Join-Path $notes "workshop-home.$locale.txt") -Raw -Encoding utf8
                    $section = Get-Section $page "\[h2\]$pageHeading\[/h2\]" '\[h2\]'
                    Assert-Equal "RolltheSpire2 $version" (($section.Trim() -split '\r?\n')[0].Trim()) 'Homepage version heading'
                    Assert-ChannelItems workshopHome $language ($section -split '\[/list\]', 2)[0]
                    Assert-Support $section $language
                    if ($language -ceq 'en' -and $channel.Uploader) {
                        Assert-Equal ($page.Replace("`r`n", "`n").Trim()) (([string]$channel.Uploader.description).Replace("`r`n", "`n").Trim()) 'Uploader description'
                    }
                }
                Test-Area "Public README compatibility $language" {
                    if (-not $source) { return }
                    $name = if ($language -ceq 'zh') { 'README.zh-CN.md' } else { 'README.md' }
                    Assert-Support (Read-ZipText $source "$sourceRoot$name") $language
                }
            }
        }
    }
} finally {
    foreach ($archive in $archives.Values) { $archive.Dispose() }
}

if ($failures.Count) {
    foreach ($failure in $failures) { Write-Output "FAIL $failure" }
    exit 1
}
"Release $version matches candidate $($candidate.sourceCommit): packages, $($assembly.Resources.Count) embedded resources, versions and bilingual copy."
