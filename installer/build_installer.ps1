param(
    [ValidateSet('All', 'Lite', 'Offline')]
    [string]$Edition = 'All',
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'

$installerDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent $installerDir
$proj = Join-Path $root 'src\BigDrawer\BigDrawer.csproj'
$ico = Join-Path $root 'src\BigDrawer\Assets\app.ico'
$setupCs = Join-Path $installerDir 'SetupProgram.cs'
$outDir = Join-Path $root '安装包'

$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$fwDir = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$dotnet = 'C:\Program Files\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

if (-not (Test-Path $csc)) {
    throw "未找到 .NET Framework 4.x 编译器：$csc"
}

New-Item -ItemType Directory -Force -Path $outDir | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem

function Build-Uninstaller {
    param([string]$TargetPath)
    & $csc /nologo /target:winexe /optimize+ /define:UNINSTALLER /codepage:65001 /platform:anycpu `
        /win32icon:"$ico" `
        /r:"$fwDir\System.Windows.Forms.dll" `
        /r:"$fwDir\System.Drawing.dll" `
        /out:"$TargetPath" `
        "$setupCs"
    if ($LASTEXITCODE -ne 0) {
        throw "编译 Uninstall.exe 失败（退出码 $LASTEXITCODE）"
    }
}

if ($Edition -eq 'All' -or $Edition -eq 'Lite') {
    Write-Host '=== 构建轻量在线版（自动补齐 .NET 8 运行环境）==='
    $stagingLite = Join-Path $installerDir 'staging-lite'
    $payloadLite = Join-Path $installerDir 'payload-lite.zip'
    $outLite = Join-Path $outDir '叠页-Setup-1.0.0-轻量在线版.exe'

    if (Test-Path $stagingLite) { Remove-Item -Recurse -Force $stagingLite }
    if (Test-Path $payloadLite) { Remove-Item -Force $payloadLite }
    New-Item -ItemType Directory -Force -Path $stagingLite | Out-Null

    & $dotnet publish $proj -c $Configuration -o $stagingLite --no-restore --nologo
    if ($LASTEXITCODE -ne 0) { throw "轻量版 dotnet publish 失败（退出码 $LASTEXITCODE）" }
    Remove-Item -Force -ErrorAction SilentlyContinue (Join-Path $stagingLite 'portable.flag'), (Join-Path $stagingLite '*.pdb')

    Build-Uninstaller -TargetPath (Join-Path $stagingLite 'Uninstall.exe')

    [System.IO.Compression.ZipFile]::CreateFromDirectory(
        $stagingLite,
        $payloadLite,
        [System.IO.Compression.CompressionLevel]::Optimal,
        $false
    )

    & $csc /nologo /target:winexe /optimize+ /codepage:65001 /platform:anycpu `
        /win32icon:"$ico" `
        /resource:"$payloadLite,payload.zip" `
        /r:"$fwDir\System.dll" `
        /r:"$fwDir\System.Windows.Forms.dll" `
        /r:"$fwDir\System.Drawing.dll" `
        /r:"$fwDir\System.IO.Compression.dll" `
        /r:"$fwDir\System.IO.Compression.FileSystem.dll" `
        /out:"$outLite" `
        "$setupCs"
    if ($LASTEXITCODE -ne 0) { throw "编译轻量在线版安装包失败（退出码 $LASTEXITCODE）" }

    Remove-Item -Recurse -Force -ErrorAction SilentlyContinue $stagingLite
    Remove-Item -Force -ErrorAction SilentlyContinue $payloadLite

    $infoLite = Get-Item $outLite
    Write-Host ("LITE_EXE={0} ({1} bytes / {2:F1} KB)" -f $infoLite.FullName, $infoLite.Length, ($infoLite.Length / 1024.0))
}

if ($Edition -eq 'All' -or $Edition -eq 'Offline') {
    Write-Host ''
    Write-Host '=== 构建离线完整版（内置 .NET 8 桌面运行环境）==='
    $stagingOff = Join-Path $installerDir 'staging-offline'
    $payloadOff = Join-Path $installerDir 'payload-offline.zip'
    $outOff = Join-Path $outDir '叠页-Setup-1.0.0-离线完整版.exe'

    if (Test-Path $stagingOff) { Remove-Item -Recurse -Force $stagingOff }
    if (Test-Path $payloadOff) { Remove-Item -Force $payloadOff }
    New-Item -ItemType Directory -Force -Path $stagingOff | Out-Null

    & $dotnet publish $proj -c $Configuration -r win-x64 --self-contained true `
        -p:PublishSingleFile=true `
        -p:EnableCompressionInSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=none `
        -p:DebugSymbols=false `
        --no-restore --nologo `
        -o $stagingOff
    if ($LASTEXITCODE -ne 0) { throw "离线完整版 dotnet publish 失败（退出码 $LASTEXITCODE）" }
    Remove-Item -Force -ErrorAction SilentlyContinue (Join-Path $stagingOff 'portable.flag'), (Join-Path $stagingOff '*.pdb')

    Build-Uninstaller -TargetPath (Join-Path $stagingOff 'Uninstall.exe')

    # BigDrawer.exe 已通过 EnableCompressionInSingleFile=true 内部压缩，直接 Stored 打包解压更快
    [System.IO.Compression.ZipFile]::CreateFromDirectory(
        $stagingOff,
        $payloadOff,
        [System.IO.Compression.CompressionLevel]::NoCompression,
        $false
    )

    & $csc /nologo /target:winexe /optimize+ /define:SELF_CONTAINED /codepage:65001 /platform:anycpu `
        /win32icon:"$ico" `
        /resource:"$payloadOff,payload.zip" `
        /r:"$fwDir\System.dll" `
        /r:"$fwDir\System.Windows.Forms.dll" `
        /r:"$fwDir\System.Drawing.dll" `
        /r:"$fwDir\System.IO.Compression.dll" `
        /r:"$fwDir\System.IO.Compression.FileSystem.dll" `
        /out:"$outOff" `
        "$setupCs"
    if ($LASTEXITCODE -ne 0) { throw "编译离线完整版安装包失败（退出码 $LASTEXITCODE）" }

    Remove-Item -Recurse -Force -ErrorAction SilentlyContinue $stagingOff
    Remove-Item -Force -ErrorAction SilentlyContinue $payloadOff

    $infoOff = Get-Item $outOff
    Write-Host ("OFFLINE_EXE={0} ({1} bytes / {2:F2} MB)" -f $infoOff.FullName, $infoOff.Length, ($infoOff.Length / 1048576.0))
}
