<#
.SYNOPSIS
    打包成 self-contained 單一 exe,現場電腦不需要安裝 .NET Runtime。

.DESCRIPTION
    產出的資料夾整包複製到現場電腦就能跑。內容:
        LuckyDraw.exe       單一執行檔(含 .NET Runtime)
        Data\摸彩名單.xlsx  必要檔案,現場請換成真正的名單
    其餘檔案(獎項清單、中獎總表、設定.ini)會在第一次啟動時自動產生。

.PARAMETER OutputDirectory
    輸出位置。預設是專案底下的 publish\。

.PARAMETER ParticipantsFile
    要一起帶過去的人員名單。預設用 Data\摸彩名單.xlsx。

.EXAMPLE
    .\publish.ps1
    .\publish.ps1 -OutputDirectory D:\尾牙抽獎
#>
[CmdletBinding()]
param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'publish'),
    [string]$ParticipantsFile = (Join-Path $PSScriptRoot 'Data\摸彩名單.xlsx')
)

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'LuckyDraw.App\LuckyDraw.App.csproj'

Write-Host '=== 1. 執行測試 ===' -ForegroundColor Cyan
dotnet test (Join-Path $PSScriptRoot 'LuckyDraw.Core.slnf') --nologo
if ($LASTEXITCODE -ne 0) { throw '測試沒過,停止發布。' }

Write-Host "`n=== 2. 清空輸出資料夾 ===" -ForegroundColor Cyan
if (Test-Path $OutputDirectory) { Remove-Item $OutputDirectory -Recurse -Force }
New-Item -ItemType Directory -Path $OutputDirectory | Out-Null
Write-Host "  $OutputDirectory"

Write-Host "`n=== 3. 發布 self-contained 單一 exe ===" -ForegroundColor Cyan
# PublishSingleFile        打包成一個 exe
# SelfContained            內含 .NET Runtime,現場不必安裝
# IncludeNativeLibrariesForSelfExtract
#                          QuestPDF 依賴的 SkiaSharp 是原生 dll,不設這個會散落在 exe 旁邊
# PublishReadyToRun        預先編譯,啟動比較快(現場不想等)
# 不使用 PublishTrimmed:WPF 大量依賴反射,裁剪會在執行期炸掉
dotnet publish $project `
    --configuration Release `
    --runtime win-x64 `
    --self-contained true `
    --output $OutputDirectory `
    --nologo `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:PublishReadyToRun=true `
    -p:DebugType=none `
    -p:SatelliteResourceLanguages=zh-Hant
if ($LASTEXITCODE -ne 0) { throw '發布失敗。' }

Write-Host "`n=== 4. 準備 Data 資料夾 ===" -ForegroundColor Cyan
$dataDirectory = Join-Path $OutputDirectory 'Data'
New-Item -ItemType Directory -Path $dataDirectory -Force | Out-Null

if (Test-Path $ParticipantsFile) {
    Copy-Item $ParticipantsFile (Join-Path $dataDirectory '摸彩名單.xlsx') -Force
    Write-Host "  已放入人員名單: $ParticipantsFile"
} else {
    Write-Warning "  找不到人員名單 $ParticipantsFile,現場啟動前必須自己放一份到 Data\ 底下"
}

Write-Host "`n=== 5. 附上操作手冊 ===" -ForegroundColor Cyan
# 說明文件只有一份來源(docs\操作手冊.md),不在這裡重寫一遍,免得兩邊對不上
$manual = Join-Path $PSScriptRoot 'docs\操作手冊.md'
if (Test-Path $manual) {
    Copy-Item $manual (Join-Path $OutputDirectory '操作手冊.md') -Force
    Write-Host "  操作手冊.md"
} else {
    Write-Warning "  找不到 $manual"
}

Write-Host "`n=== 完成 ===" -ForegroundColor Green
Get-ChildItem $OutputDirectory -Recurse -File | ForEach-Object {
    $relative = $_.FullName.Substring($OutputDirectory.Length + 1)
    '  {0,-32} {1,8:N1} MB' -f $relative, ($_.Length / 1MB)
}
Write-Host "`n把整個 $OutputDirectory 資料夾複製到現場電腦,執行 LuckyDraw.App.exe 即可。" -ForegroundColor Green
