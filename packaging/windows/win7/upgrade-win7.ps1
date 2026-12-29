# Agent2API Windows 7 升级脚本（兼容 PowerShell 2.0）
# 用途：把新版程序文件替换到旧安装目录，完整保留 data 目录中的账号、数据库、密钥和已安装插件。
param(
    [string]$TargetDir = "",
    [switch]$NoStart
)

$ErrorActionPreference = "Stop"
if (-not $PSScriptRoot) { $PSScriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path }

# 1. 定位旧安装目录
if (-not $TargetDir) {
    if (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'data\agent2api.db')) {
        $TargetDir = $PSScriptRoot
    } else {
        foreach ($proc in Get-WmiObject Win32_Process -Filter "Name='agent2api-server.exe'") {
            if ($proc.ExecutablePath -and -not $proc.ExecutablePath.StartsWith($PSScriptRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
                $cand = Split-Path -Parent $proc.ExecutablePath
                if (Test-Path -LiteralPath (Join-Path $cand 'data\agent2api.db')) { $TargetDir = $cand; break }
            }
        }
        if (-not $TargetDir) {
            $common = 'C:\Users\admin\Desktop\Agent2API-Win7-SP1-x86\agent2api-server-win7-x86'
            if (Test-Path -LiteralPath (Join-Path $common 'agent2api-server.exe')) { $TargetDir = $common }
        }
    }
}
if (-not $TargetDir) {
    Write-Host "未找到旧安装目录。请手动指定：" -ForegroundColor Yellow
    Write-Host '  UPGRADE.bat "D:\你的旧目录\agent2api-server-win7-x86"'
    exit 1
}
$TargetDir = [IO.Path]::GetFullPath($TargetDir).TrimEnd('\')
$sourceExe = Join-Path $PSScriptRoot 'agent2api-server.exe'
if (-not (Test-Path -LiteralPath $sourceExe -PathType Leaf)) { throw "当前目录不是完整新版包，缺少 $sourceExe" }
if (-not (Test-Path -LiteralPath (Join-Path $TargetDir 'agent2api-server.exe') -PathType Leaf)) {
    throw "目标目录不是有效的旧安装目录（缺少 agent2api-server.exe）：$TargetDir"
}

Write-Host "旧安装目录：$TargetDir"
$inPlace = ([IO.Path]::GetFullPath($PSScriptRoot).TrimEnd('\') -ieq $TargetDir)

# 2. 停止运行中的旧进程或 Windows 服务
$svc = Get-WmiObject Win32_Service -Filter "Name='Agent2API'" -ErrorAction SilentlyContinue
$svcInTarget = $false
if ($null -ne $svc -and $svc.PathName -and $svc.PathName.IndexOf($TargetDir, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
    $svcInTarget = $true
    if ($svc.State -eq 'Running') {
        Write-Host "→ 正在停止服务 Agent2API…"
        Stop-Service -Name 'Agent2API' -ErrorAction Stop
    }
}
foreach ($proc in Get-WmiObject Win32_Process -Filter "Name='agent2api-server.exe'") {
    if ($proc.ExecutablePath -and $proc.ExecutablePath.StartsWith($TargetDir + '\', [StringComparison]::OrdinalIgnoreCase)) {
        Write-Host "→ 正在停止运行中的进程 PID $($proc.ProcessId)…"
        Stop-Process -Id $proc.ProcessId -Force -ErrorAction SilentlyContinue
    }
}
Start-Sleep -Seconds 3

# 3. 备份数据与旧主程序（只复制副本，原数据保留不动）
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$backupDir = Join-Path (Split-Path -Parent $TargetDir) ("Agent2API-backup-" + $stamp)
New-Item -ItemType Directory -Force -Path $backupDir | Out-Null
$srcData = Join-Path $TargetDir 'data'
if (Test-Path -LiteralPath $srcData) {
    Write-Host "→ 正在备份账号数据到 $backupDir\data（原数据不会删除）…"
    Copy-Item -LiteralPath $srcData -Destination (Join-Path $backupDir 'data') -Recurse -Force
}
Copy-Item -LiteralPath (Join-Path $TargetDir 'agent2api-server.exe') -Destination $backupDir -Force
Write-Host "→ 备份完成：$backupDir"

# 4. 替换程序文件，绝不触碰 data 目录
function Invoke-WithRetry([scriptblock]$Action, [string]$What) {
    for ($i = 1; $i -le 5; $i++) {
        try {
            & $Action
            return
        } catch {
            if ($i -eq 5) { throw }
            Write-Host ("  " + $What + " 暂时未就绪，第 " + $i + " 次重试…") -ForegroundColor Yellow
            Start-Sleep -Seconds 2
        }
    }
}

Write-Host "→ 正在写入新版程序文件…"
if (-not $inPlace) {
    $dstExe = Join-Path $TargetDir 'agent2api-server.exe'
    Invoke-WithRetry { Copy-Item -LiteralPath $sourceExe -Destination $dstExe -Force -ErrorAction Stop } "替换主程序"
    $shim = Join-Path $PSScriptRoot 'api-ms-win-core-winrt-error-l1-1-0.dll'
    if (Test-Path -LiteralPath $shim) { Copy-Item -LiteralPath $shim -Destination $TargetDir -Force }
    $newUi = Join-Path $PSScriptRoot 'ui'
    if (Test-Path -LiteralPath $newUi) {
        $targetUi = Join-Path $TargetDir 'ui'
        if (Test-Path -LiteralPath $targetUi) {
            Invoke-WithRetry {
                Remove-Item -LiteralPath $targetUi -Recurse -Force -ErrorAction SilentlyContinue
                if (Test-Path -LiteralPath $targetUi) {
                    cmd.exe /c ("rd /s /q `"" + $targetUi + "`"") 2>$null
                }
                if (Test-Path -LiteralPath $targetUi) { throw "旧 ui 目录暂未删除成功" }
            } "清理旧界面目录"
        }
        Copy-Item -LiteralPath $newUi -Destination $targetUi -Recurse -Force
    }
}
foreach ($f in @('START.bat', 'INSTALL-SERVICE.bat', 'UNINSTALL-SERVICE.bat', 'install-service.ps1', 'upgrade-win7.ps1', 'UPGRADE.bat', 'Agent2API-Upgrade.exe', 'README-Win7.txt', 'Agent2API.exe', 'WebView2Loader.dll')) {
    $p = Join-Path $PSScriptRoot $f
    if (Test-Path -LiteralPath $p) { Copy-Item -LiteralPath $p -Destination $TargetDir -Force }
}

Write-Host "✅ 升级完成，账号数据与已安装插件均已保留。" -ForegroundColor Green

# 5. 按原方式重新启动
if (-not $NoStart) {
    if ($svcInTarget) {
        Write-Host "→ 正在启动服务 Agent2API…"
        Start-Service -Name 'Agent2API'
    } else {
        Write-Host "→ 正在通过 START.bat 启动新版服务…"
        Start-Process -FilePath (Join-Path $TargetDir 'START.bat') -WorkingDirectory $TargetDir
    }
}
Write-Host "如浏览器仍打开着旧面板，请按 Ctrl+F5 强制刷新一次。"
