# 大抽屉 构建脚本
#   .\build.ps1 run                    直接运行（Debug）
#   .\build.ps1 build                  编译 Release
#   .\build.ps1 publish                框架依赖发布到 dist\
#   .\build.ps1 installer              自包含单文件发布（首次需联网还原 runtime pack）

param(
    [Parameter(Position = 0)]
    [ValidateSet('run', 'build', 'publish', 'installer')]
    [string]$Task = 'run'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$proj = Join-Path $root 'src\BigDrawer\BigDrawer.csproj'
$dist = Join-Path $root 'dist'

if (-not (Test-Path $proj)) {
    throw "找不到项目文件：$proj"
}

$env:DOTNET_NOLOGO = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'

# 沙箱 / CI 环境里把 CLI 状态落在仓库内，避免写用户目录失败
if ($env:DSH_SANDBOX -eq '1' -or $env:BIGDRAWER_ISOLATED_TOOLCHAIN -eq '1') {
    $env:DOTNET_CLI_HOME = Join-Path $root '.toolchain'
    $env:NUGET_PACKAGES = Join-Path $root '.toolchain\nuget'
}

switch ($Task) {
    'run' {
        dotnet run --project $proj
    }
    'build' {
        dotnet build $proj -c Release
    }
    'publish' {
        dotnet publish $proj -c Release -o $dist
        # 便携标记：有了它，索引数据会写到程序目录的 data\ 下，整个文件夹可整体拷走
        Set-Content -Path (Join-Path $dist 'portable.flag') -Encoding UTF8 `
            -Value '便携模式：索引保存在本目录的 data\ 子目录'
        Write-Host "输出目录：$dist（便携版，数据在 $dist\data）" -ForegroundColor Green
    }
    'installer' {
        dotnet publish $proj -c Release -r win-x64 --self-contained true `
            -p:PublishSingleFile=true `
            -p:EnableCompressionInSingleFile=true `
            -p:IncludeNativeLibrariesForSelfExtract=true `
            -p:DebugType=none `
            -o (Join-Path $root 'dist-standalone')
        Write-Host "输出目录：$(Join-Path $root 'dist-standalone')" -ForegroundColor Green
    }
}
