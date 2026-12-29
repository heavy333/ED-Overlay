[CmdletBinding()]
param([string]$Cache=(Join-Path $PSScriptRoot '.local/native'))
$ErrorActionPreference='Stop'
$ProgressPreference='SilentlyContinue'
$root=(New-Item -ItemType Directory -Force -Path $Cache).FullName
$output=Join-Path $PSScriptRoot 'vendor/ocr'
# Maintainer build only. Build the Windows x64 raw-pixel OCR runtime entirely from pinned releases.
# No toolchain or downloaded archives are necessary to run ED Overlay.
$sources=@{
    'leptonica-1.87.0.tar.gz'=@('https://github.com/DanBloomberg/leptonica/releases/download/1.87.0/leptonica-1.87.0.tar.gz','c73363397f96eb1295602bf44d708a994ad42046c791bf03ea0505d829bdb6a7')
    'ninja-win.zip'=@('https://github.com/ninja-build/ninja/releases/download/v1.13.2/ninja-win.zip','07fc8261b42b20e71d1720b39068c2e14ffcee6396b76fb7a795fb460b78dc65')
    'cmake-4.5.2-windows-x86_64.zip'=@('https://github.com/Kitware/CMake/releases/download/v4.5.2/cmake-4.5.2-windows-x86_64.zip','146cb18047db605762c0ac1297fc52236d6d03ac0b866a40bbd680534d96d01d')
    'llvm-mingw-20261215-ucrt-x86_64.zip'=@('https://github.com/mstorsjo/llvm-mingw/releases/download/20261215/llvm-mingw-20261215-ucrt-x86_64.zip','3a8a99a53ba23f48e8f9c41214e3170a97aeb1b0b7d9dd2eb4e2c514669a2797')
    'tesseract-5.5.6.tar.gz'=@('https://codeload.github.com/tesseract-ocr/tesseract/tar.gz/refs/tags/5.5.6','0344A7F4DEE60CB59AA3898537DB71E704657E7ED5D1AB3D4ABF21F15C8A6CDD')
    'eng.traineddata'=@('https://raw.githubusercontent.com/tesseract-ocr/tessdata_fast/4.1.0/eng.traineddata','7D4322BD2A7749724879683FC3912CB542F19906C83BCC1A52132556427170B2')
}
foreach ($entry in $sources.GetEnumerator()) {
    $file=Join-Path $root $entry.Key
    if (!(Test-Path -LiteralPath $file)) {
        Invoke-WebRequest -UseBasicParsing -Uri $entry.Value[0] -TimeoutSec 600 -OutFile $file
    }
    if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $entry.Value[1]) {
        throw "Archive verification failed for $file"
    }
    if ($entry.Key -eq 'eng.traineddata') { continue }
    $target=$entry.Key -replace '\.zip$|\.tar\.gz$',''
    if ($entry.Key -eq 'ninja-win.zip') { $target='ninja.exe' }
    if (!(Test-Path -LiteralPath (Join-Path $root $target))) {
        tar.exe -xf $file -C $root
        if ($LASTEXITCODE -ne 0) {throw "Could not extract $file"}
    }
}
$process=[System.Diagnostics.Process]::GetCurrentProcess()
$priority=$process.PriorityClass
$oldPath=$env:PATH
$originalCC=$env:CC
$originalCXX=$env:CXX
$originalJobs=$env:CMAKE_BUILD_PARALLEL_LEVEL
Push-Location -LiteralPath $root
try {
    $llvm=Join-Path $root 'llvm-mingw-20261215-ucrt-x86_64/bin'
    $env:PATH="$root;$llvm;$root/cmake-4.5.2-windows-x86_64/bin;$env:PATH"
    $env:CC="x86_64-w64-mingw32-clang"
    $env:CXX="x86_64-w64-mingw32-clang++"
    $env:CMAKE_BUILD_PARALLEL_LEVEL="2"
    $ErrorActionPreference='Stop'
    $srcRoot=$root.Replace('\','/')
    $flags=@('-G','Ninja','-DCMAKE_BUILD_TYPE=Release',"-DCMAKE_INSTALL_PREFIX=$root/deps","-DCMAKE_C_FLAGS_RELEASE=-O2 -DNDEBUG `"-ffile-prefix-map=$srcRoot=.`"","-DCMAKE_CXX_FLAGS_RELEASE=-O2 -DNDEBUG -D_USE_MATH_DEFINES -DTESSERACT_DISABLE_DEBUG_FONTS `"-ffile-prefix-map=$srcRoot=.`"",'-DCMAKE_SHARED_LINKER_FLAGS=-static -s -Wl,--no-insert-timestamp','-DCMAKE_EXE_LINKER_FLAGS=-static -s -Wl,--no-insert-timestamp')
    $lept=@('-DSW_BUILD=OFF','-DBUILD_SHARED_LIBS=OFF','-DBUILD_PROG=OFF','-DENABLE_ZLIB=OFF','-DENABLE_PNG=OFF','-DENABLE_GIF=OFF','-DENABLE_JPEG=OFF','-DENABLE_TIFF=OFF','-DENABLE_WEBP=OFF','-DENABLE_OPENJPEG=OFF')
    $ocrFlags=@('-DBUILD_SHARED_LIBS=ON','-DBUILD_TRAINING_TOOLS=OFF','-DGRAPHICS_DISABLED=ON','-DDISABLE_TIFF=ON','-DDISABLE_CURL=ON','-DDISABLE_ARCHIVE=ON','-DENABLE_PRECOMPILED_HEADERS=ON','-DENABLE_NATIVE=OFF','-DENABLE_CCACHE=OFF','-DENABLE_NINJA_POOL=OFF',"-DCMAKE_PREFIX_PATH=$root/deps")
    [System.Diagnostics.Process]::GetCurrentProcess().PriorityClass='BelowNormal'
    cmake.exe -S leptonica-1.87.0 -B build-lept @flags @lept *> leptonica-config.log
    if($LASTEXITCODE -ne 0){Get-Content leptonica-config.log -Tail 30;throw 'Native build failed'}
    cmake.exe --build build-lept --target install --parallel 2 *> leptonica-build.log
    if($LASTEXITCODE -ne 0){Get-Content leptonica-build.log -Tail 32;throw 'Native build failed'}
    cmake.exe -S tesseract-5.5.6 -B build-ocr @flags @ocrFlags *> ocr-config.log
    if($LASTEXITCODE -ne 0){Get-Content ocr-config.log -Tail 30;throw 'Native build failed'}
    cmake.exe --build build-ocr --target libtesseract --parallel 2 *> ocr-build.log
    if($LASTEXITCODE -ne 0){Get-Content ocr-build.log -Tail 30;throw 'Native build failed'}
    $dll='build-ocr/bin/libtesseract55.dll'
    $info=llvm-readobj.exe --coff-imports --coff-exports $dll
    if ($LASTEXITCODE -or !($info -match 'Name: TessBaseAPIInit5')) {throw 'Expected Tesseract C API not found'}
    $other=$info | Where-Object {$_ -match 'Name: .*\.dll$' -and $_ -notmatch 'Name: (KERNEL32|api-ms-win-crt-[\w-]+)\.dll$'}
    if ($other) {throw "Unexpected dependencies $other"}
    if (llvm-strings.exe $dll | Select-String -SimpleMatch -Pattern $srcRoot) {throw 'Host build path embedded in library'}
    $licenses=Join-Path $output 'licenses'
    $null=New-Item -ItemType Directory -Force -Path $licenses
    Copy-Item -LiteralPath $dll -Destination (Join-Path $output 'edoverlay-ocr.dll') -Force
    Copy-Item -LiteralPath 'eng.traineddata' -Destination $output -Force
    Copy-Item -LiteralPath 'tesseract-5.5.6/LICENSE' -Destination (Join-Path $licenses 'Tesseract-and-tessdata.txt') -Force
    Copy-Item -LiteralPath 'leptonica-1.87.0/leptonica-license.txt' -Destination $licenses -Force
    Copy-Item -LiteralPath "$llvm/../LICENSE.TXT" -Destination (Join-Path $licenses 'LLVM-runtime.txt') -Force
    foreach ($file in @('COPYING','COPYING.MinGW-w64-runtime.txt','COPYING.MinGW-w64.txt','COPYING.winpthreads.txt')) {
        Copy-Item -LiteralPath "$llvm/../x86_64-w64-mingw32/share/mingw32/$file" -Destination $licenses -Force
    }
    Get-FileHash -LiteralPath (Join-Path $output 'edoverlay-ocr.dll')
} finally {
    Pop-Location
    $env:PATH=$oldPath
    $env:CC=$originalCC
    $env:CXX=$originalCXX
    $env:CMAKE_BUILD_PARALLEL_LEVEL=$originalJobs
    $process.PriorityClass=$priority
}
