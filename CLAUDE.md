# 尾牙抽獎系統 - CLAUDE.md

本文件是給 Claude Code 的專案總覽與開發規範。**內容反映的是已完成實作的現況**，不是開發前的規劃。
修改程式碼時請遵守這裡定義的規則；如果實作與本文件不一致，代表其中一邊該修正，請提出來而不要默默繞過。

---

## 專案概述

一套供公司尾牙活動使用的抽獎系統，單機執行(不架站、不連網)，現場電腦複製即可運作。
核心價值是**抽獎流程與狀態機的正確性**，視覺呈現是可替換的模組，兩者需嚴格分離。

人員名單只有「單位」「姓名」兩欄。repo 內的 `Data\摸彩名單.xlsx` 是去識別化的假資料(620 人)，
現場的真實名單**不可以 commit**，只放在現場電腦的 `Data\`。

## 技術棧

- .NET 8(`Directory.Build.props` 統一指定 `net8.0`，`LuckyDraw.App` 覆寫為 `net8.0-windows`)
- WPF(僅限 Windows，不需考慮跨平台)
- Excel 讀寫:ClosedXML
- PDF 產生:QuestPDF(Community 授權，不需連網驗證)
- 列印:`System.Drawing.Printing`(在 App 專案，見下方「列印功能」)
- 發布:self-contained 單一 .exe，現場電腦不需額外安裝 Runtime

**程式碼裡完全沒有任何網路呼叫**，所有相依套件都是純本地處理。這是刻意的，現場斷網環境必須能跑。

## 專案結構

```
LuckyDraw.sln              三個專案都在裡面(Windows 開發用)
LuckyDraw.Core.slnf        只含 Core + Tests。macOS 上請用它跑測試

Directory.Build.props      集中管理 TargetFramework 等共用設定
publish.ps1                打包成 self-contained 單一 exe
README.md                  GitHub 首頁說明(含 docs/images 的執行截圖)
.gitignore                 排除 bin/obj 與 publish/(publish/ 含真實名單副本)

/Data                      執行時讀寫的檔案(見「檔案位置」)
/docs                      操作手冊、現場排練檢查清單
/docs/images              README 用的執行截圖
```

### 為什麼拆成三個專案

`LuckyDraw.Core` **不得引用任何 WPF / Windows-only 套件**。WPF 專案必須是 `net8.0-windows`，
一旦 Core 被污染，macOS 上就無法用 `dotnet test` 驗證 Model / Service 層的邏輯。

```
LuckyDraw.Core        Model + Service，純 .NET，可在 macOS 上測試
LuckyDraw.Core.Tests  xUnit 測試，全部針對 Core
LuckyDraw.App         WPF，唯一的 Windows-only 專案
```

macOS 上跑測試:`dotnet test LuckyDraw.Core.slnf`
(直接 `dotnet test` 對 sln 會嘗試建置 WPF 專案而失敗)

---

## 架構原則(必須遵守)

採 Model / Service / View 三層分離，任何時候新增功能都要先問「這屬於哪一層」，
不要把業務邏輯寫進 View，也不要讓 Service 層碰觸任何 UI 元件。

- **Model**:純資料結構(`Participant`、`Prize`、`DrawSession`、`AnimationTiming`)，不依賴 WPF，不含任何邏輯方法
- **Service**:所有規則與狀態機，透過 interface 或 C# event 跟 View 溝通，
  絕不直接操作 UI 元件或回傳任何視覺相關的資訊(顏色、座標、動畫曲線)
- **View**:`OperatorWindow`、`DisplayWindow`、`ControlPanelView` 及動畫實作，
  只負責「怎麼呈現」，收到 Service 給的資料(名單、秒數)後自行決定畫面表現

未來若要替換視覺主題，理論上應該只需要重寫 View 層，Model 跟 Service 完全不動。

### DrawFlowService 是唯一的真相來源

操作面板與展示畫面**都只是 `DrawFlowService` 的事件訂閱者**，誰也不認識誰。

```
ControlPanelViewModel ──呼叫方法──> DrawFlowService ──發事件──> ControlPanelViewModel
                                          │                    DisplayViewModel
                                          └──> DrawService / PrizeService / ExcelService / PrintService
```

單螢幕懸浮模式與雙螢幕模式**共用同一個 `DrawFlowService` 實例**，因此兩種模式的行為不可能分岔。

> 如果你發現自己需要寫「把資料從操作面板同步到展示畫面」的程式碼，代表分層寫錯了。
> 正確做法是讓 Service 發事件，兩邊各自訂閱。

`DrawFlowService` 的五個事件:

| 事件 | 何時 | 帶什麼 |
|---|---|---|
| `PrizeProgressChanged` | 新增獎項、獎項抽完 | 目前獎項、下一個獎項、完整清單 |
| `CandidatesDrawn` | F2 抽出候選人 | 獎項、候選人名單 |
| `CandidatesReplaced` | F4 缺席重抽 | 補抽後名單、**被作廢者**、**新遞補者** |
| `WinnersConfirmed` | F3 確認 | 獎項、中獎者 |
| `PresentationReset` | 按「回到準備畫面」 | 目前進度(不改變任何抽獎狀態) |

事件只回傳「發生什麼事 + 牽涉到誰」，沒有任何顏色、座標、曲線。

---

## 核心業務規則

### 狀態表示

用 `const char` 而非 enum，直接對應 Excel 儲存格內容，避免額外的字串轉換映射層:

```csharp
public static class DrawStatus
{
    public const char NotDrawn = 'N';   // 未抽
    public const char Won = 'Y';        // 抽中
    public const char Cancelled = 'C';  // 取消(缺席作廢)
}
```

`Participant` 有兩個獨立狀態欄位:`MainStatus`(原抽獎)、`BonusStatus`(加碼場次)，
兩者互不影響，各自獨立跑自己的卡池。

### 檔案位置

所有檔案都在 `Data\` 資料夾。位置由 `AppPaths.ResolveDataDirectory` 決定，優先順序:

1. 啟動參數 `--data <資料夾>`
2. **執行檔旁邊已經有 `Data` 資料夾就用它**(發布之後的情境)
3. 從執行檔往上找到 `.sln` 所在的專案根目錄，用其下的 `Data`(開發情境)
4. 都找不到就用執行檔旁的 `Data`

> 第 2 順位必須排在第 3 之前。否則把發布結果放在專案資料夾底下(例如 `LuckyDraw\publish\`)時，
> 往上會找到專案的 `.sln`，資料就寫進專案的 `Data\` 而不是 exe 旁邊，整包複製到現場之後會變成空的。

| 檔案 | 說明 |
|---|---|
| `Data\摸彩名單.xlsx` | **必要檔案**。欄位:單位、姓名、抽獎狀態、加碼狀態 |
| `Data\獎項清單.xlsx` | 欄位:順序、名稱、數量、是否加碼場次、是否完成、排除已中獎者 |
| `Data\中獎總表.xlsx` | 欄位:獎項、單位、姓名、簽收 |
| `Data\設定.ini` | 展示標題(`標題=`)與螢幕模式覆寫(`強制單螢幕=`)。由 `AppSettings` 讀取,不存在時自動產生帶說明的預設檔 |
| `Data\中獎名單\` | 每個獎項一份，含留白的「簽收」欄，可直接列印 |
| `Data\列印\` | 開啟列印時產生的 PDF |
| `Data\背景音樂\` | 背景音樂,檔名 `01`~`99` 依序輪播(見「音樂」) |
| `Data\得獎音效\` | 得獎音效,只播編號最小的一個 |

欄名全部使用中文，集中定義在 `ExcelSchema`，讀寫共用同一份定義。

### 資料與隱私(repo 放在 GitHub，內容一律視為公開)

- repo 內 `Data\` 的名單、獎項、中獎名單、標題**全部是虛構的假資料**。假姓名與真實名單逐一比對過，沒有重複
- **真實名單絕對不可以 commit**。辦活動時把真實名單放在現場電腦的 `Data\`，或用 `--data` 指向 repo 以外的資料夾
- `publish.ps1` 會把 `Data\摸彩名單.xlsx` 一起打包進 `publish\`，所以 `publish/` 在 `.gitignore` 裡
- 測試資料、程式註解、截圖裡也不可以出現真實姓名。新增測試時請用明顯的假名(例如「王小明」)
- 要更新 README 截圖時，先確認 `Data\` 裡是假資料再啟動程式

### 檔案存在性規則

- **人員名單 Excel:必要檔案。系統啟動時檢查，不存在就阻擋執行**，拋出明確錯誤訊息後 `Shutdown(1)`
- **獎項 Excel、中獎總表、設定.ini:允許不存在**，系統偵測到沒有就自動產生一份帶欄位標題的空白檔，不視為錯誤

人員名單只有「單位」「姓名」兩欄時(現場的原始檔就是這樣)，狀態欄一律視為 `N`，
第一次確認獎項時會自動補上兩個狀態欄。

### 獎項排序規則

- `Prize.Order` 數值越大，獎項越晚抽(越大獎)
- 系統維護「目前進度」= 已完成獎項中最大的 `Order` 值(沒有任何完成獎項則為 0)
- **新增獎項永遠插入在「目前進度 + 1」的位置**，原本排在此之後(含)的獎項全部 `Order + 1` 往後挪。
  不需要區分「已抽過/還沒抽過」兩種情境，這是同一條規則

> 這條規則的直接後果:**連續新增兩個獎項 A、B，B 會排在 A 前面**(進度沒推進，兩者算出的插入位置相同)。
> 這是預期行為，測試有釘住它。

### 獎項檔案回寫時機(重要，不可寫成即時回寫)

- 現場新增獎項時，**只更新記憶體中的清單並觸發畫面即時顯示**，**絕對不要在新增當下寫檔案**
- 檔案回寫只發生在兩個時機:(1) 當下獎項確認完成時、(2) 操作視窗的手動「更新獎項檔案」按鈕
- 目的是避免抽獎進行中頻繁寫檔造成檔案鎖定或效能問題

> `PrizeService` 的建構式與欄位**完全碰不到 `IExcelService`** —— 這條規則靠結構保證，
> 而不是靠紀律。有一個 reflection 測試釘住它。

### 抽獎與缺席重抽流程

1. `DrawService.DrawCandidates` 從對應狀態欄位(`MainStatus` 或 `BonusStatus`，依 `Prize.IsBonusRound` 決定)
   為 `NotDrawn` 的池子隨機抽出指定人數，進入 `DrawSession.PendingWinners`(**此時尚未寫入任何狀態**)
2. 主持人現場核對，缺席者在操作視窗勾選 → 該人狀態立即寫入 `Cancelled`
   (這是唯一在「待確定」階段就會寫狀態的動作)→ 系統從卡池補抽等量人數加入 `PendingWinners`
3. 重複步驟 2 直到全員到場
4. 按下確認 → 見下方「確認流程」

**卡池只從 `NotDrawn` 狀態抽取，取消(缺席)的人不會回到卡池，也不會被重複抽中。**
補抽時也必須排除仍留在待確定名單中的人(他們狀態仍是 `NotDrawn`)，否則同一個人會領兩份獎。

### 確認流程(兩段式)

確認分成兩個方法，UI 端必須分開呼叫。`Confirm()` 只是依序呼叫兩者的便利方法，
給測試與不在乎畫面延遲的情境用，操作面板不要用它:

**`ConfirmWinners()`** —— 跑在 UI 執行緒
1. `PendingWinners` 全部寫入 `Won`
2. `MarkCompleted(prize)` 推進獎項進度(只改記憶體)
3. 發出 `WinnersConfirmed` + `PrizeProgressChanged` 事件

**`PersistConfirmedResult()`** —— 可以丟到背景執行緒，**不觸發任何事件**
1. 產出該獎項中獎 Excel
2. 依開關決定是否列印
3. 回寫人員名單的抽獎狀態
4. 回寫獎項清單檔案
5. 回傳警告清單(任何一步失敗都不中斷其他步驟)

> **為什麼要拆**:如果檔案 IO 與列印都跑完才發事件，現場會看到「按下確認 → 卡住一兩秒 → 才變金色」。
> 拆開之後畫面在 300ms 內就轉金，檔案在背景寫。
>
> **`MarkCompleted` 必須留在前半段**:它會觸發 `PrizeProgressChanged`，
> 而事件訂閱者會去動 `ObservableCollection`，在背景執行緒動它會直接拋跨執行緒例外。
>
> 寫檔期間呼叫端(`ControlPanelViewModel`)會把所有按鈕變灰，避免有人在檔案還沒寫完就開始下一輪。

**人員狀態必須落地。** 否則程式中途重開，已中獎與已作廢的人會全部回到卡池，
而獎項清單卻記得那個獎抽完了 —— 下一輪就會抽到同一個人。

### 加碼場次規則

- 加碼是**獨立的一組狀態欄位**(`BonusStatus`)，不是新增列或新表格
- 加碼場次的 `Prize.IsBonusRound = true`，並有 `ExcludeMainWinners` 開關(可在操作視窗的 DataGrid 手動切換)，
  決定加碼池子要不要排除原抽獎已中獎者。**不要寫死這個規則，必須是可切換的**
- `ExcludeMainWinners` 只排除 `MainStatus == Won` 的人，缺席作廢(`Cancelled`)者仍在加碼池中

### 隨機亂數來源

抽獎的隨機邏輯使用 `System.Security.Cryptography.RandomNumberGenerator`(透過 `IRandomSource` 介面注入)，
避免用一般 `Random` 或取巧的 GUID 排序被質疑抽獎公正性。

抽取演算法是 partial Fisher-Yates:抽出後把尾端元素填補到空位，保證每次抽取都是均勻分布。

`IRandomSource` 抽成 interface **只為了讓抽獎邏輯可以用決定性的假亂數做單元測試**，
正式執行一律使用 `CryptoRandomSource`。

### 列印功能(可選，非必要流程)

- `PrintService.IsPrintEnabled` 預設 `false`，現場視需求開啟(操作面板的 CheckBox)
- 呼叫端一律呼叫 `TryPrintIfEnabled`，**不要在呼叫端寫 if/else 判斷開關狀態**

  > `TryPrintIfEnabled` 回傳的是**警告清單**而不是 `bool`，所以呼叫端只有一行
  > `warnings.AddRange(...)`，連判斷「有沒有警告」的 `if` 都不需要。
  > `DrawFlowService` 裡沒有任何讀取 `IsPrintEnabled` 的程式碼(只有一行說明這件事的註解)。

- 列印失敗(印表機異常等)只回報警告，**絕不能讓例外往上拋、中斷抽獎流程**。
  中獎名單 Excel 的正確產生是唯一不可退讓的底線，列印是錦上添花

#### 不要用「PDF 應用程式的 print 動詞」列印

Windows 上 `.pdf` 的檔案關聯很不可靠。Edge 註冊的 `MSEdgePDF` 只有 `open` / `runas` 兩個動詞，
**根本沒有 `print`**，送印會直接失敗並丟出「沒有任何應用程式與此操作的指定檔案有關聯」。

正確做法(已實作):`PrintService` 用 QuestPDF 把文件逐頁轉成 200 DPI 點陣圖，
交給 `IDocumentPrinter`；App 專案的 `WindowsRasterPrinter` 用 `PrintDocument` 直接畫到印表機。
只要有一台有效的印表機就能印，不依賴任何第三方軟體。PDF 仍會留在 `Data\列印\` 供事後補印。

`IDocumentPrinter` 抽成 interface 是為了讓「印表機不存在」可以測試，
也讓 Core 不必依賴任何平台專屬的列印 API(`System.Drawing.Printing` 在 App 專案)。

> QuestPDF 的 `CheckIfAllTextGlyphsAreAvailable` 必須關閉。它預設會在缺字時拋例外 ——
> 現場 Windows 有微軟正黑體沒問題，但 macOS / CI 沒有，那等於讓字型問題有機會中斷抽獎。

> 現場的預設印表機必須是**實體印表機**。設成「Microsoft Print to PDF」的話，
> 按下確認時會跳出存檔對話框並卡住操作面板。

### 音樂(可選，非必要流程)

- `Data\背景音樂\` 程式一開就依檔名 `01`~`99` 輪播，播完最後一首回到第一首；
  `Data\得獎音效\` 只播編號最小的一個。不符合兩位數編號或格式(`.mp3`/`.wav`/`.wma`/`.m4a`)的檔案一律忽略。
  資料夾是空的就不播，不算錯誤。兩個資料夾啟動時自動建立
- 「播哪個檔案」是 `MusicLibrary`(Core，有單元測試)，播放是 App 的 `MusicPlayer`(WPF `MediaPlayer`)。
  每首播完都重新掃描資料夾，所以下一首用「排序位置」找、不用清單索引 —— 現場臨時增刪檔案也接得上
- 得獎音效在**名單揭曉、放煙火的那一刻**播(`DisplayWindow.CandidatesRevealed`)，缺席重抽與確認都不重播。
  播放時背景音樂暫停，播完從暫停處接著播，兩個聲音不疊在一起
- 操作面板的「播放背景音樂」開關只管背景音樂，得獎音效照常播
- 播放失敗只透過 `IBackgroundMusic.PlaybackFailed` 顯示在狀態列並跳下一首，**不中斷抽獎**；
  整個資料夾都播不了就停下，不無限重試
- 正在播的那首檔案會被鎖住，現場無法覆蓋；其他檔案(含得獎音效，只在播放時開啟)可以直接換

> **啟動流程裡不可以直接跳模態對話框。** `OnStartup` 還沒跑完時，`MediaPlayer` 就算已經呼叫 `Play()` 也不會出聲，
> 要等對話框被關掉。所以快捷鍵註冊失敗的提示用 `Dispatcher.BeginInvoke(ApplicationIdle)` 延後顯示。
> 已經在播的音樂不受之後跳出的對話框影響。

> 驗證聲音時不要只靠耳朵：用 Windows Core Audio 的工作階段計量器(`IAudioMeterInformation`)讀這個行程的峰值，
> 測試音檔用不同音量，就能從峰值分辨正在播哪個檔案、背景音樂有沒有暫停。

### 動畫秒數規則(Service 層職責，不是 View 層)

`AnimationTimingService` 依人數回傳秒數參數，基準值:

| 人數區間 | 總秒數 | 頭部緩衝 | 尾部緩衝 |
|---|---|---|---|
| 1 人 | 11秒 | 3秒 | 3秒 |
| 2~4 人 | 8.5秒 | 2秒 | 2秒 |
| 5~10 人 | 8秒 | 1.5秒 | 1.5秒 |
| 11 人以上 | 8秒 | 1秒 | 1秒 |

**單筆間隔一律是「(總秒數 − 頭 − 尾) ÷ 人數」**，四個區間共用同一條公式。

> ⚠ **秒數區間與聚合方式的區間刻意不同，這不是 bug。**
> 秒數是 Service 職責(`1 / 2-4 / 5-10 / 11+`)，
> 聚合排列是 View 職責(`1 / 2 / 3-7 / 8-12 / 13+`)。
> 兩者各自依自己的考量調整，不需要對齊。

### 螢幕模式與操作介面

操作控制邏輯**不綁死在特定視窗**，而是可抽換宿主的 `ControlPanelView`(UserControl):

- 啟動時用 `System.Windows.Forms.Screen.AllScreens` 偵測螢幕數量
- `>= 2`(雙螢幕，預設):`ControlPanelView` 放進獨立的 `OperatorWindow`(主螢幕)，
  `DisplayWindow` 全螢幕投影到副螢幕，只做純展示不含任何操作元件
- `== 1`(單螢幕，自動降級):`ControlPanelView` 改為懸浮疊加面板蓋在 `DisplayWindow` 上，
  半透明背景，預設隱藏，用 F1 或 Esc 切換顯示/隱藏

**不要為單螢幕與雙螢幕各寫一套操作邏輯**，兩種模式共用同一個 `ControlPanelView` 實例類型，
只是宿主容器不同。`ControlPanelView` 與兩個 ViewModel **都不認識任何 `Window` 型別**，
訊息一律透過注入的 `IUserDialog` 發出。

強制單螢幕的兩種方式(優先序:參數 > 設定檔):
- 啟動參數 `--single-screen`
- `Data\設定.ini` 的「強制單螢幕=是」

> `DisplayWindow` 的 `WindowState` **不可以在 XAML 裡設成 `Maximized`**。
> 一開始就最大化的視窗會忽略後續的 `Left`/`Top`，結果永遠停在主螢幕。
> 正確順序:先定位 → `Show()` → 才 `Maximized`。
> 另外 `Screen.Bounds` 是實體像素、WPF 的 `Left`/`Top` 是 DPI 無關單位，必須換算。

### 快捷鍵設計(現場找不到滑鼠游標的應急防呆)

用 Windows 全域熱鍵註冊(P/Invoke `RegisterHotKey`)，不依賴 WPF 視窗內的 `KeyDown` 事件，
避免現場焦點意外切到其他視窗時按鍵失效。

**快捷鍵只在對應的流程狀態下才生效，其他狀態按下無反應。**
這件事靠的是「熱鍵與按鈕走同一個 `ICommand.CanExecute`」，不是另外寫一份狀態判斷。

- `F2`:開始抽獎 — 僅在「待命，尚未抽獎」狀態下生效
- `F3`:確認 — 僅在「待確定名單存在**且無人勾選缺席**」狀態下生效
- `F4`:重抽 — 僅在「已勾選缺席者」狀態下生效
- `F1`:切換 `ControlPanelView` 顯示/隱藏 — **只在單螢幕模式註冊**

> **`Esc` 沒有做成全域熱鍵**，只在 `DisplayWindow` 的 `KeyDown` 處理。
> 全域攔截 Esc 會讓整台機器上其他程式的 Esc 全部失效，代價太大。
> 焦點跑掉時仍有全域的 F1 可以救。

**熱鍵註冊失敗不拋例外**(那個鍵可能被其他程式佔用)，但必須跳出提示告訴現場人員改用滑鼠
(提示延到啟動完成後才顯示，見「音樂」)。
現場排練時看到這個提示要當場處理。

待確定名單的缺席勾選，額外支援純鍵盤操作:方向鍵移動選取，空白鍵切換該筆是否標記缺席。

### 視覺呈現規則(View 層職責)

- 主題:90 年代復古風(高飽和霓虹色、深色背景)+ 姓名流動畫
- 背景常駐姓名飄流(從名單隨機取樣 150 位)，抽獎時降低透明度到 0.28 但**繼續飄動**
- 候選人全部定位後放一場煙火(3.2 秒、12 發)，期間姓名流淡到 0，放完再淡回 0.28。
  新一輪抽獎、確認、回到準備畫面都會先收掉還在放的煙火
- 煙火刻意不用粒子，只用數十個 `Ellipse` + `ScaleTransform`/Opacity 動畫(交給合成執行緒、不掛 Effect)，
  現場機器才扛得住。綻放區 `y 430~820`，光圈擴到最大時上緣仍在標題區(y < 258)之下
- 最底層放活動 logo(`LuckyDraw.App\Assets\logo.png`)，900×900、`Opacity=0.06`
- 展示視窗用 `Viewbox` 包住根容器，設計基準 1920x1080，自動等比適配其他 16:9 解析度

#### 依人數的五種聚合呈現

| 人數 | 排列 | 卡片 / 字級 |
|---|---|---|
| 1 | 單獨慢速回彈到中央 | 700×300 / 108px |
| 2 | 逐一聚合，兩張並排 | 480×220 / 72px |
| 3~7 | 扇形(水平均分 + 拋物線抬升) | 220×104 / 38px |
| 8~12 | 圓形環繞(實為橢圓) | 220×104 / 38px |
| 13+ | 網格飛入 | 220×104 / 38px |

- **扇形不是真正的圓弧**。圓弧的水平跨度由半徑與角度決定，人一多卡片必定重疊。
  改成先保證水平不重疊，再加上弧度。
- **圓形是橢圓**。正圓要放得下 12 張 220px 卡片，半徑得超過 430，但舞台只有 660 高。
  橫向拉寬(rx=650)、縱向壓扁(ry=248)之後才不重疊。12 是上限。
- 網格超過可用寬度時，每 **3 秒**自動翻頁循環；也可以手動拖捲軸，
  手動捲動之後暫停自動輪播 **8 秒**。

#### 重抽只抽換被作廢的人

`CandidatesReplaced` 事件已經把 `Cancelled` 和 `Newcomers` 分好了。
View 層維護「槽位」(卡片 / 人 / 位置三個平行清單)，被作廢者淡出脫隊，
遞補者飛進**他原本的位置**，其他人完全不動。全程約 1.5 秒。

> 整批重播完整聚合動畫要 8~11 秒，現場核對名單時每重抽一次就等一次，很拖。
> 只有在畫面與名單對不上時才退回重播完整動畫(寧可慢，不能演錯人)。

#### 確認時就地轉金

確認只是把結果寫進檔案，現場不需要再看一次完整的聚合動畫。
直接把畫面上現有的卡片就地轉成金色 + 一次 0.36 秒的放大脈衝，接著進入呼吸感。

> 判斷「畫面上是不是同一批人」要用**集合比較而非順序比較** ——
> 缺席重抽會把新人塞進被作廢者的槽位，畫面順序因此和 Service 名單順序不同，但人是同一批。

#### 姓名裡的括號註記

現場資料的姓名帶有「(值班)」「(夜診)」等後綴。那是狀態標註不是名字的一部分，
跟姓名同樣大小會把卡片撐爆、還會被截斷。View 層用 regex 拆出來，用小標籤呈現。

#### 角落裝飾

沿著角落的兩條邊各長出一條臂(「⌐」形)，中間的對角線區域**刻意留空**，
才不會蓋到中央的得獎名單。尺寸隨「沿臂往外的距離」遞減。

> 中央舞台佔 `x 100~1820, y 250~910`。改動角落裝飾的尺寸或臂厚時，
> 必須重新驗算它能碰到的最內側座標，確保落在舞台之外。

---

## 檔案結構

```
/LuckyDraw.Core
    /Models
        Participant.cs  Prize.cs  DrawSession.cs  AnimationTiming.cs  DrawStatus.cs
    /Services
        DrawService.cs              純函數式的抽獎邏輯,不持有 session
        PrizeService.cs             獎項清單與 Order 維護,絕不寫檔
        DrawFlowService.cs          流程協調者 + 唯一真相來源,發事件給兩個畫面
        DrawFlowEvents.cs           上述事件的 EventArgs
        ExcelService.cs             所有 Excel 讀寫
        ExcelSchema.cs              中文欄名的單一來源
        PrintService.cs             QuestPDF 產生 PDF + 點陣圖,送給 IDocumentPrinter
        AnimationTimingService.cs   依人數回傳秒數
        AppPaths.cs                 Data 資料夾解析
        MusicLibrary.cs             音樂檔的命名規則、排序與輪播順序(不碰播放器)
        IExcelService.cs  IPrintService.cs  IRandomSource.cs  PrizesChangedEventArgs.cs

/LuckyDraw.Core.Tests           xUnit 測試
    DrawServiceTests.cs  PrizeServiceTests.cs  DrawFlowServiceTests.cs
    ExcelServiceTests.cs  PrintServiceTests.cs  AnimationTimingServiceTests.cs
    AppPathsTests.cs  MusicLibraryTests.cs  TestDoubles.cs

/LuckyDraw.App
    App.xaml.cs                     啟動流程:載入檔案 → 決定螢幕模式 → 組裝視窗與熱鍵
    /Assets
        logo.png                    展示畫面最底層的活動 logo(通用圖,非任何機構)
    /Startup
        AppSettings.cs              讀寫 Data\設定.ini(標題、強制單螢幕)
        ScreenModeResolver.cs       參數 > 設定檔 > 螢幕數量
    /Infrastructure
        GlobalHotKeyService.cs      P/Invoke RegisterHotKey
        HotKeyRouter.cs             熱鍵 → ICommand.CanExecute → Execute
        WindowsRasterPrinter.cs     點陣圖直送印表機(Windows-only)
        MusicPlayer.cs              背景音樂輪播 + 得獎音效(WPF MediaPlayer),IBackgroundMusic
        IUserDialog.cs              讓 ViewModel 不必碰 MessageBox
        ObservableObject.cs  RelayCommand.cs   手寫的最小 MVVM,不引入套件
    /ViewModels
        ControlPanelViewModel.cs  DisplayViewModel.cs  CandidateItem.cs
    /Views
        OperatorWindow.xaml         雙螢幕模式的操作面板宿主
        DisplayWindow.xaml          全螢幕展示(單螢幕模式時也承載懸浮面板)
        ControlPanelView.xaml       可抽換宿主的操作面板
        OutlinedText.cs             金邊簍空的標題文字(TextBlock 做不出只描邊的字)
        /Animations
            BackgroundFlowLayer.cs      姓名飄流
            CenterAggregationLayer.cs   五種聚合排列 + 重抽抽換 + 就地轉金
            DecorationLayer.cs          霓虹燈管 + 角落像素裝飾
            FireworksLayer.cs           候選人定位後的煙火
            NeonPalette.cs              色盤與設計基準常數
```

---

## 開發與驗證

### 常用指令

```powershell
dotnet test LuckyDraw.Core.slnf        # 跑測試(macOS 也能用)
dotnet run --project LuckyDraw.App     # 開發時執行(注意:一定要 --project)
dotnet run --project LuckyDraw.App -- --single-screen
.\publish.ps1                          # 打包(會先跑測試,沒過就中止)
```

發布參數見 `publish.ps1`。重點:
- `IncludeNativeLibrariesForSelfExtract=true` —— QuestPDF 依賴的 SkiaSharp 是原生 dll，不設會散落在 exe 旁邊
- **不使用 `PublishTrimmed`** —— WPF 大量依賴反射，裁剪會在執行期才炸

### 驗證的標準

「能編譯」不等於「能動」。這個專案的每一項功能都經過實際執行驗證，不是靠推論:

- Service 層邏輯 → 單元測試 + **mutation 檢查**(植入錯誤確認測試會抓)
- Excel 讀寫 → 用完整規模的名單(600 人以上)跑，不只用自己造的小測試檔
- 視覺與動畫 → 實際啟動、截圖、用像素或 `ScrollPattern` 量測。
  自動化截圖時用 UI Automation 的 `InvokePattern` 按按鈕(全域熱鍵可能被其他程式佔用)，
  用 `PrintWindow` 擷取視窗(被其他視窗擋住也拍得到)
- 列印 → 印到「Microsoft Print to PDF」的檔案，確認資料真的走完驅動
- 斷網 → 用防火牆封鎖 exe 的進出連線，跑完整流程

改動之後請用同樣的標準驗證，特別是動畫與檔案 IO —— 那些地方單元測試守不住。

---

## 已知缺口與後續

- **「脫隊」動畫還沒做**。目前卡片是從畫面外隨機邊緣飛入，不是真的從背景那個飄流中的
  `TextBlock` 脫離。要做真脫隊，得讓 `BackgroundFlowLayer` 交出該姓名的當前座標。
  (重抽時被作廢者「往上飄走淡出」已經有一半的味道了)
- **中獎總表永遠是空的**。`EnsureWinnerMasterFileExists` 只建檔，沒有追加資料的方法。
- **確認之後不能復原**。手滑按了確認只能手動改 `Data\摸彩名單.xlsx` 的抽獎狀態與
  `Data\獎項清單.xlsx` 的是否完成，再重開程式。
- **`MarkAbsent` 不是原子的**。它先把缺席者標記 `Cancelled`，再從卡池補抽；
  若補抽時卡池不足會拋例外，但那時缺席者已經作廢、名單也已經少人。
  數百人的現場要卡池耗盡才踩得到。修法是動任何狀態前先檢查補抽池夠不夠。
