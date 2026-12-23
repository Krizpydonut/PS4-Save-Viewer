$ErrorActionPreference = "Stop"

$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$ToolsDir = "D:\PS4\fakeusbsave\Tools"
$LlvmBin = Join-Path $ToolsDir "llvm\bin"
$Clang = Join-Path $LlvmBin "clang.exe"
$Lld = Join-Path $LlvmBin "ld.lld.exe"
$ObjCopy = Join-Path $LlvmBin "llvm-objcopy.exe"
$ReadObj = Join-Path $LlvmBin "llvm-readobj.exe"

$BuildDir = Join-Path $Root "build"
New-Item -ItemType Directory -Force -Path $BuildDir | Out-Null

$CFlags = @(
    "--target=x86_64-pc-freebsd12-elf",
    "-fPIC",
    "-O2",
    "-Wall",
    "-Wextra",
    "-Wno-unused-parameter",
    "-ffreestanding",
    "-fno-builtin",
    "-mno-red-zone",
    "-fno-stack-protector",
    "-fno-asynchronous-unwind-tables",
    "-fno-jump-tables"
)

& $Clang @CFlags -c -o (Join-Path $BuildDir "start.o") (Join-Path $Root "src\start.S")
if ($LASTEXITCODE -ne 0) { throw "Failed compiling start.S" }

& $Clang @CFlags -c -o (Join-Path $BuildDir "payload.o") (Join-Path $Root "src\payload.c")
if ($LASTEXITCODE -ne 0) { throw "Failed compiling payload.c" }

$ElfPath = Join-Path $BuildDir "ps4_save_decrypt.elf"
& $Lld -m elf_x86_64 -pie -Bsymbolic -T (Join-Path $Root "payload.ld") -o $ElfPath (Join-Path $BuildDir "start.o") (Join-Path $BuildDir "payload.o")
if ($LASTEXITCODE -ne 0) { throw "Failed linking payload ELF" }

Write-Output "--- Relocation Check ---"
& $ReadObj --relocs $ElfPath

Write-Output "--- Undefined Symbols Check ---"
& $ReadObj --symbols $ElfPath | Select-String "Undefined"

$BinPath = Join-Path $BuildDir "ps4_save_decrypt.bin"
& $ObjCopy -O binary $ElfPath $BinPath
if ($LASTEXITCODE -ne 0) { throw "Failed extracting binary payload" }

$AppAssetDir = Join-Path (Split-Path -Parent $Root) "PS4SaveViewer.App\Assets"
New-Item -ItemType Directory -Force -Path $AppAssetDir | Out-Null
$TargetAsset = Join-Path $AppAssetDir "ps4_save_decrypt.bin"
Copy-Item -Force $BinPath $TargetAsset

$Bytes = [System.IO.File]::ReadAllBytes($TargetAsset)
Write-Output ("BUILT_OK size=" + $Bytes.Length + " path=" + $TargetAsset)
