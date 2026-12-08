[CmdletBinding()]
param([switch]$PreviewOnly)
$ErrorActionPreference = 'Stop'
$project = $PSScriptRoot
$workKind = if ($PreviewOnly) { 'preview' } else { 'package' }
$work = Join-Path $project ('build\' + $workKind + '-' + [Guid]::NewGuid().ToString('N'))
$dist = Join-Path $project 'dist'
New-Item -ItemType Directory -Force -Path $work | Out-Null
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path -LiteralPath (Join-Path $framework 'csc.exe'))) {
    $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
}
$csc = Join-Path $framework 'csc.exe'
$manifest = Join-Path $project 'installer\App.manifest'
$icon = Join-Path $project 'assets\cat.ico'
$compilerArgs = @('/nologo','/optimize+','/utf8output','/codepage:65001','/platform:anycpu',"/win32manifest:$manifest","/win32icon:$icon")
function Compile($arguments) {
    & $csc @compilerArgs @arguments
    if ($LASTEXITCODE -ne 0) { throw "C# compilation failed ($LASTEXITCODE)." }
}
$hostReferences = @('WPF\PresentationFramework.dll','WPF\PresentationCore.dll','WPF\WindowsBase.dll','System.Xaml.dll','System.Windows.Forms.dll','System.Drawing.dll')
$references = @($hostReferences | ForEach-Object { '/r:' + (Join-Path $framework $_) })
$hostFiles = @((Get-ChildItem -LiteralPath (Join-Path $project 'src') -Filter '*.cs' -File).FullName)
$appName = if ($PreviewOnly) { 'CatDesk-Preview.exe' } else { 'CatDesk.exe' }
$app = Join-Path $work $appName
$hostArgs = @('/target:winexe','/main:CatInWindows.Program',"/out:$app")
if ($PreviewOnly) { $hostArgs += '/define:CATDESK_PREVIEW' }
Compile ($hostArgs + $references + $hostFiles + @(Join-Path $project 'installer\PetInfo.cs'))
$gifDir = Join-Path $project 'output\generated-cat-gifs\gifs'
$clips = @(Get-ChildItem -LiteralPath $gifDir -Filter '*.gif' -File | Sort-Object Name)
if ($clips.Count -ne 17) { throw "Expected 17 numbered GIFs in $gifDir." }
for ($i = 0; $i -lt $clips.Count; $i++) {
    $prefix = '{0:D2}' -f ($i+1)
    if (-not $clips[$i].Name.StartsWith($prefix, [StringComparison]::Ordinal) -or $clips[$i].Length -eq 0) {
        throw "Missing or empty GIF $prefix in $gifDir."
    }
}
$assets = [ordered]@{'assets/cat.ico'=$icon}
foreach ($clip in $clips) { $assets['assets/gifs/'+$clip.Name] = $clip.FullName }
$directions = @('01-N','02-NE','03-E','04-SE','05-S','06-SW','07-W','08-NW')
for ($i = 0; $i -lt $directions.Count; $i++) {
    $from = $directions[$i]
    $next = $directions[($i + 1) % 8]
    $previous = $directions[($i + 7) % 8]
    foreach ($relative in @("gaze/gaze-$from.gif", "transitions/turn-$from-to-$next.gif", "transitions/turn-$from-to-$previous.gif")) {
        $path = Join-Path $gifDir $relative
        if (-not [IO.File]::Exists($path) -or (Get-Item -LiteralPath $path).Length -eq 0) {
            throw "Missing or empty GIF: $path"
        }
        $assets["assets/gifs/$relative"] = $path
    }
}
if ($PreviewOnly) {
    $preview = Join-Path $project 'output\CatDesk-Preview'
    New-Item -ItemType Directory -Force -Path (Join-Path $preview 'assets\gifs') | Out-Null
    $files = [ordered]@{}
    foreach ($pair in $assets.GetEnumerator()) { $files[$pair.Key] = $pair.Value }
    $files[$appName] = $app
    foreach ($pair in $files.GetEnumerator()) {
        $target = Join-Path $preview $pair.Key
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
        $exists = [IO.File]::Exists($target)
        if ($exists -and (Get-FileHash -LiteralPath $target).Hash -eq (Get-FileHash -LiteralPath $pair.Value).Hash) { continue }
        $staged = Join-Path $work ([IO.Path]::GetRandomFileName())
        [IO.File]::Copy($pair.Value,$staged)
        if ($exists) { [IO.File]::Replace($staged,$target,(Join-Path $work ([IO.Path]::GetRandomFileName()))) }
        else { [IO.File]::Move($staged,$target) }
    }
    Write-Output (Join-Path $preview $appName)
    return
}

New-Item -ItemType Directory -Force -Path $dist | Out-Null
$packageRefs = @('System.IO.Compression.dll','System.Windows.Forms.dll','System.Drawing.dll') | ForEach-Object { '/r:' + (Join-Path $framework $_) }
$packageSources = @((Join-Path $project 'installer\Package.cs'), (Join-Path $project 'src\StartupShortcut.cs'), (Join-Path $project 'src\InteractionClips.cs'))
$setupSource = Join-Path $project 'installer\Setup.cs'
$uninstaller = Join-Path $work 'Uninstall.exe'
Compile (@('/target:winexe','/define:MAINTENANCE',"/out:$uninstaller") + $packageRefs + $packageSources + @($setupSource))
Add-Type -AssemblyName System.IO.Compression
$archive = Join-Path $work 'payload.zip'
$file = [IO.File]::Open($archive, [IO.FileMode]::CreateNew)
try {
    $zip = [IO.Compression.ZipArchive]::new($file,[IO.Compression.ZipArchiveMode]::Create,$true)
    try {
        $entries = [ordered]@{'CatDesk.exe'=$app; 'Uninstall.exe'=$uninstaller}
        foreach ($asset in $assets.GetEnumerator()) { $entries[$asset.Key] = $asset.Value }
        foreach ($pair in $entries.GetEnumerator()) {
            $entry = $zip.CreateEntry($pair.Key,[IO.Compression.CompressionLevel]::Optimal)
            $entry.LastWriteTime = [DateTimeOffset]::new(2026,1,1,0,0,0,[TimeSpan]::Zero)
            $inFile = [IO.File]::OpenRead($pair.Value)
            try {
                $outFile = $entry.Open()
                try { $inFile.CopyTo($outFile) } finally { $outFile.Dispose() }
            } finally { $inFile.Dispose() }
        }
    } finally { $zip.Dispose() }
} finally { $file.Dispose() }
$setup = Join-Path $work 'CatDesk-Setup.exe'
Compile (@('/target:winexe',"/out:$setup","/resource:$archive,payload.zip") + $packageRefs + $packageSources + @($setupSource))
$smoke = Join-Path $work 'Smoke.exe'
Compile (@('/target:exe',"/out:$smoke") + $packageRefs + $packageSources + @(Join-Path $project 'installer\Smoke.cs'))
& $smoke $work $setup $gifDir
if ($LASTEXITCODE -ne 0) { throw "Installation verification failed ($LASTEXITCODE)." }
$bundle = Join-Path $work 'CatDesk-Windows.zip'
$file = [IO.File]::Open($bundle,[IO.FileMode]::CreateNew)
try {
    $zip = [IO.Compression.ZipArchive]::new($file,[IO.Compression.ZipArchiveMode]::Create,$true)
    try {
        $entry = $zip.CreateEntry('CatDesk-Setup.exe',[IO.Compression.CompressionLevel]::Optimal)
        $stream = $entry.Open()
        try {
            $inputFile = [IO.File]::OpenRead($setup)
            try { $inputFile.CopyTo($stream) } finally { $inputFile.Dispose() }
        } finally { $stream.Dispose() }
    } finally { $zip.Dispose() }
} finally { $file.Dispose() }
$output = Join-Path $dist 'CatDesk-Setup.exe'
[IO.File]::Copy($setup,$output,$true)
[IO.File]::Copy($bundle,(Join-Path $dist 'CatDesk-Windows.zip'),$true)
[IO.File]::Copy($clips[8].FullName,(Join-Path $dist 'CatDesk-Preview.gif'),$true)
Write-Output $output
