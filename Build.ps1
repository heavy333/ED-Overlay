#requires -Version 7.0
[CmdletBinding()]
param(
    [string]$Destination=(Join-Path $PSScriptRoot 'output'),
    [switch]$NoRestore,
    [switch]$CheckBundle
)
$ErrorActionPreference='Stop'
if (!$IsWindows -or ![Environment]::Is64BitProcess) {throw 'Use 64-bit PowerShell 7 on Windows.'}
$destination=(New-Item -ItemType Directory -Force -Path $Destination).FullName
$stage=(New-Item -ItemType Directory -Path (Join-Path $PSScriptRoot ('.local/release-'+[Guid]::NewGuid().ToString('N'))) -Force).FullName
$bundle=Join-Path $stage 'ED-Overlay-win-x64'
$portable=Join-Path $Destination 'ED-Overlay-win-x64'
$zip=Join-Path $Destination 'ED-Overlay-win-x64.zip'
$sourceZip=Join-Path $Destination 'ED-Overlay-source.zip'
$target='net10.0-windows10.0.19041.0/win-x64'

function Invoke-DotnetStep {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) {throw "dotnet $($args[0]) failed ($LASTEXITCODE)"}
}

Push-Location -LiteralPath $PSScriptRoot
try {
    if (!(Test-Path -LiteralPath 'vendor/ocr/edoverlay-ocr.dll')) {throw 'Run Build-Ocr.ps1 or use the complete source package.'}
    if (!$NoRestore) {
        Invoke-DotnetStep restore EDOverlay.slnx '-p:SelfContained=true' --configfile NuGet.Config --locked-mode --verbosity minimal '-m:1'
    }
    Invoke-DotnetStep build EDOverlay.slnx '-m:1' --no-restore '-p:SelfContained=true' -c Release '-p:UseSharedCompilation=false' --verbosity minimal
    & "./EDOverlay.Tests/bin/Release/$target/EDOverlay.Tests.exe"
    if ($LASTEXITCODE -ne 0) {throw 'ED Overlay offline checks failed.'}
    Invoke-DotnetStep publish EDOverlay/EDOverlay.csproj -c Release -r win-x64 --self-contained true --no-restore '-m:1' '-p:UseSharedCompilation=false' '-p:DebugType=None' '-p:DebugSymbols=false' -o $bundle

    $licenses=Join-Path $bundle 'licenses'
    $assets=Get-Content 'EDOverlay/obj/project.assets.json' -Raw | ConvertFrom-Json -AsHashtable
    $deps=$assets.project.frameworks.Values | ForEach-Object {$_.downloadDependencies}
    foreach ($name in @('microsoft.netcore.app.runtime.win-x64','microsoft.windowsdesktop.app.runtime.win-x64')) {
        $version=($deps | Where-Object name -eq $name).version.Split(',')[0].TrimStart('[')
        $pack=$assets.packageFolders.Keys | ForEach-Object {Join-Path $_ "$name/$version"} |
            Where-Object {Test-Path -LiteralPath $_} | Select-Object -First 1
        if (!$pack) {throw "Could not locate notices for $name"}
        $files=Get-ChildItem -LiteralPath $pack -File | Where-Object Name -Match '^(?:LICENSE(?:\.txt)?|THIRD-PARTY-NOTICES\.txt)$'
        if (!$files) {throw "Missing notices in $pack"}
        foreach ($notice in $files) {
            Copy-Item -LiteralPath $notice.FullName -Destination (Join-Path $licenses "$name-$($notice.Name)")
        }
    }
    Copy-Item -LiteralPath 'README.md','LICENSE','ThirdPartyNotices.txt' -Destination $bundle
    $images=Get-Item -LiteralPath 'docs/menu.png','docs/guide.png'
    $docDir=New-Item -ItemType Directory -Path (Join-Path $bundle 'docs')
    Copy-Item -LiteralPath $images.FullName -Destination $docDir.FullName
    if (!(Test-Path -LiteralPath (Join-Path $bundle 'EDOverlay.exe'))) {throw 'Executable missing.'}
    if ((Get-ChildItem -LiteralPath $bundle -File -Filter '*.dll').Count) {throw 'Expected standalone executable.'}
    if ($CheckBundle) {
        $check=Start-Process -FilePath (Join-Path $bundle 'EDOverlay.exe') -ArgumentList '--self-check' -WorkingDirectory $stage -WindowStyle Hidden -Wait -PassThru
        if ($check.ExitCode -ne 0) {throw "Published application self-check failed with code $($check.ExitCode)"}
        Write-Host 'Published application self-check passed.'
    }

    $binaryZip=Join-Path $stage 'ED-Overlay-win-x64.zip'
    [IO.Compression.ZipFile]::CreateFromDirectory($bundle,$binaryZip,[IO.Compression.CompressionLevel]::Optimal,$true)
    $codeZip=Join-Path $stage 'ED-Overlay-source.zip'
    $archive=[IO.Compression.ZipFile]::Open($codeZip,[IO.Compression.ZipArchiveMode]::Create)
    try {
        # Only known source types, bundled OCR and license files. No tests' local images, journals or settings.
        $files=Get-Item -LiteralPath @('Build.ps1','Build-Ocr.ps1','Directory.Build.props','EDOverlay.slnx','NuGet.Config','.gitignore','.gitattributes','README.md','LICENSE','ThirdPartyNotices.txt')
        $files+=$images
        $files+=Get-ChildItem -LiteralPath 'EDOverlay','EDOverlay.Tests' -File -Recurse |
            Where-Object {$_.FullName -notmatch '[\\/](?:bin|obj)[\\/]' -and $_.Name -match '(?:\.(?:cs|xaml|csproj|manifest|ico)|^packages\.lock\.json)$'}
        $files+=Get-Item -LiteralPath 'vendor/ocr/eng.traineddata','vendor/ocr/edoverlay-ocr.dll'
        $files+=Get-ChildItem -LiteralPath 'vendor/ocr/licenses' -File
        foreach ($file in $files | Sort-Object FullName) {
            $entry=[IO.Path]::GetRelativePath($PSScriptRoot,$file.FullName).Replace('\','/')
            $null=[IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$file.FullName,"ED-Overlay/$entry")
        }
    } finally { $archive.Dispose() }

    $null=New-Item -ItemType Directory -Force -Path $portable
    foreach($part in Get-ChildItem -LiteralPath $bundle) {
        Copy-Item -LiteralPath $part.FullName -Destination $portable -Recurse -Force
    }
    Copy-Item -LiteralPath $binaryZip -Destination $zip -Force
    Copy-Item -LiteralPath $codeZip -Destination $sourceZip -Force
    $hashes=Get-FileHash -LiteralPath @((Join-Path $portable 'EDOverlay.exe'),$zip,$sourceZip) -Algorithm SHA256
    $hashes | ForEach-Object {"$($_.Hash.ToLowerInvariant())  $([IO.Path]::GetRelativePath($destination,$_.Path).Replace('\','/'))"} |
        Set-Content -LiteralPath (Join-Path $destination 'ED-Overlay-SHA256.txt') -Encoding ascii
    Write-Host "Release and source packages written to $destination"
} finally {
    Pop-Location
    # This directory was created above with its own GUID. Leave the user's output
    # directory, cache, source tree and previous releases alone.
    $base=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '.local'))
    $full=[IO.Path]::GetFullPath($stage)
    if ([IO.Path]::GetDirectoryName($full) -eq $base -and
        [IO.Path]::GetFileName($full) -match '^release-[a-f0-9]{32}$' -and
        !(Get-Item -LiteralPath $full).LinkType) {
        Remove-Item -LiteralPath $full -Recurse -Force
    }
}
