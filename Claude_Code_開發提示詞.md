# 尾牙抽獎系統 - Claude Code 分階段開發提示詞

使用方式:依序執行以下階段的提示詞,每個階段完成後先驗收確認沒問題,再進入下一階段。每個提示詞都預設 Claude Code 已經讀過 `CLAUDE.md`(專案根目錄),提示詞裡不重複貼完整規則,只點出本階段重點,細節請 Claude Code 自行參照 `CLAUDE.md`。

---

## 階段一:Model 與 Service 層核心邏輯(不含 UI)

```
請依照 CLAUDE.md 的架構原則與核心業務規則,建立以下 Model 類別:
Participant、Prize、DrawSession、AnimationTiming,以及 DrawStatus 的 char 常數定義。

接著建立 Service 層的 DrawService 與 PrizeService,實作以下邏輯:
1. DrawService:依 Prize.IsBonusRound 決定讀取 MainStatus 或 BonusStatus 欄位的卡池,
   從狀態為 NotDrawn 的池子隨機抽出指定人數(用 System.Security.Cryptography.RandomNumberGenerator),
   缺席重抽邏輯(標記 Cancelled、從卡池補抽等量),以及最終確認寫入 Won 狀態的方法。
2. PrizeService:新增獎項時,Order 永遠插入在「目前進度+1」的位置,
   原本排在此之後的獎項全部 Order+1,並觸發 PrizesChanged 事件通知(此階段先用簡單 event,
   不用接 UI)。目前進度 = 已完成獎項中最大的 Order 值,無完成獎項則為 0。

這個階段先不要建立任何 UI 或 Excel 讀寫,純粹是記憶體內的邏輯。
請同時建立對應的單元測試專案,至少涵蓋以下情境:
- 正常抽獎後池子人數減少
- 缺席重抽後,原本缺席者不會再被抽到,補抽人數正確
- 加碼場次(BonusStatus)與原抽獎(MainStatus)的池子互相獨立,不互相影響
- ExcludeMainWinners 開啟時,加碼池子會排除 MainStatus 為 Won 的人;關閉時則不排除
- 新增獎項時的 Order 插入邏輯,包含「還沒抽過任何獎」與「已抽過幾個獎」兩種情境都要測試
- 測試完成後,如果我在 macOS 環境,請確認測試可以直接用 dotnet test 執行,不依賴任何 WPF 相關套件
```

---

## 階段二:ExcelService 讀寫實作

```
請依照 CLAUDE.md 的檔案存在性規則,建立 ExcelService,使用 ClosedXML 實作:

1. LoadParticipants(path):讀取人員名單。檔案不存在時拋出明確例外,訊息要清楚告知
   「找不到人員名單,系統無法啟動」。
2. LoadOrCreatePrizes(path):讀取獎項清單,檔案不存在時自動產生一份帶欄位標題
   (順序、名稱、數量、是否加碼場次)的空白檔,回傳空清單,不拋出例外。
3. SavePrizeList(path, prizes):將目前獎項清單整份寫回檔案,這個方法只會在
   「獎項確認完成」或「手動觸發」這兩個時機被呼叫,不要在 PrizeService.InsertPrize
   裡面呼叫這個方法(這點請特別注意,新增獎項只更新記憶體,不寫檔案)。
4. ExportWinnerList(path, prize, winners):產出單一獎項的中獎名單 Excel。
5. EnsureWinnerMasterFileExists(path):中獎名單總表,不存在則自動產生空白檔。

請幫我確認一下實際的 Excel 欄位命名(中文欄名還是英文欄名),我希望欄名是中文
(例如:姓名、部門、狀態),方便非技術人員打開檔案也看得懂。

請補上對應的測試,用暫存目錄產生測試用 Excel 檔驗證讀寫正確性,並且驗證「檔案不存在」
的兩種情境(人員名單要拋例外、獎項清單要自動產生)都符合預期。
```

---

## 階段三:操作控制面板(ControlPanelView)陽春版

```
請依照 CLAUDE.md 的螢幕模式規則,建立一個 UserControl 叫 ControlPanelView,
先不加入任何動畫或視覺主題,單純用陽春的 DataGrid 與按鈕串接階段一、二完成的
Service 層,目標是讓完整流程可以手動操作測試。這個 UserControl 之後會被放進
不同宿主(獨立視窗或懸浮疊加面板),請不要把它寫死綁在特定視窗裡:

1. 啟動時呼叫 ExcelService 載入人員名單與獎項清單(人員名單載入失敗要有明確錯誤視窗,
   然後結束程式)
2. 顯示獎項清單(DataGrid),可以新增獎項(輸入名稱、數量,是否為加碼場次),
   新增後清單要立即反應排序,但不寫入檔案
3. 顯示「目前獎項」與「下一個獎項」
4. 按鈕:開始抽獎(呼叫 DrawService.DrawCandidates,顯示待確定名單)
5. 待確定名單旁提供勾選缺席的 CheckBox,勾選後按「重抽」按鈕觸發缺席重抽邏輯
6. 按鈕:確認(呼叫 DrawService 確認寫入 Won,呼叫 ExcelService 產出中獎名單,
   並回寫獎項清單檔案)
7. 手動「更新獎項檔案」按鈕,隨時可以觸發 SavePrizeList

這個階段先用一個簡單的測試用 Window 把 ControlPanelView 塞進去跑起來驗證,
不用管螢幕偵測與宿主切換,那是下一階段的事。麻煩全部串接完後,列出一份手動
測試清單(checklist),讓我可以照著這份清單實際操作一輪,確認邏輯沒有問題。
```

---

## 階段四:雙視窗架構與螢幕模式偵測

```
請依照 CLAUDE.md 的螢幕模式規則,建立 OperatorWindow 與 DisplayWindow,並實作
自動偵測邏輯:

1. 用 System.Windows.Forms.Screen.AllScreens 偵測螢幕數量
2. 螢幕數 >= 2 時:ControlPanelView 放進獨立的 OperatorWindow 顯示在主螢幕,
   DisplayWindow 全螢幕(WindowStyle=None, WindowState=Maximized)顯示在副螢幕,
   只做純展示不含任何操作元件
3. 螢幕數 == 1 時:不建立 OperatorWindow,改成把 ControlPanelView 以懸浮疊加面板
   形式放進 DisplayWindow(半透明背景),預設 Visibility=Collapsed,綁定一個熱鍵
   (F1 或 Esc)切換顯示/隱藏
4. 提供一個設定選項(例如啟動參數或設定檔),可以強制覆寫成單螢幕模式,即使
   實際偵測到雙螢幕也一樣
5. DisplayWindow 根容器用 Viewbox 包住,內部設計基準抓 1920x1080
6. 請說明一下 ControlPanelView 觸發的操作要怎麼通知 DisplayWindow 的展示內容
   即時更新(這個機制單螢幕、雙螢幕模式都要能共用同一套,不要分開寫),
   讓我確認這個機制之後好不好擴充到後面的動畫效果
7. 依照 CLAUDE.md 的快捷鍵規則,實作 F2(開始抽獎)、F3(確認)、F4(重抽)、
   F1 或 Esc(切換操作面板顯示)這幾個快捷鍵,每個都要依當前流程狀態判斷是否
   生效,不符合狀態時按下要無反應,不能無條件觸發。請用 Windows 全域熱鍵註冊
   (P/Invoke RegisterHotKey)而不是只依賴 WPF 視窗內的 KeyDown 事件,並且在
   待確定名單上加入方向鍵移動選取、空白鍵切換缺席標記的純鍵盤操作支援
```

---

## 階段五:90 年代復古視覺與姓名流動畫

```
現在請在 DisplayWindow 內建立三層 Canvas 架構:背景飄流層、中央聚合層、裝飾層,
實作以下效果,細節與時間軸請參照 CLAUDE.md 的視覺呈現規則:

1. 背景飄流層:讀取人員名單姓名,每個姓名是一個 TextBlock,做常駐飄流動畫,
   速度與方向隨機分配(不要太整齊),顏色隨機從幾個霓虹色系裡挑一個
2. 中央聚合層:抽獎觸發時,呼叫 AnimationTimingService 取得對應人數的秒數參數,
   依人數套用四種聚合方式:
   - 1人:單獨慢速回彈聚合到中央
   - 5人以下:逐一慢速聚合
   - 5~10人:弧形排列聚合
   - 10人以上:網格飛入,若超過畫面可用寬度(可用寬度÷姓名最小顯示寬度計算),
     加上可拖拉捲軸
3. 中獎後文字顏色切換為金色/亮白,加上輕微呼吸感縮放動畫
4. 裝飾層:畫面四周霓虹燈管邊框,顏色循環流動;角落像素風裝飾物閃爍動畫

先做出基礎版本讓我看整體效果跟節奏感,細節的排列公式與美術微調我們看效果
之後再一起調整,不用一次做到完美。
```

---

## 階段六:列印功能整合

```
請依照 CLAUDE.md 的列印功能規則,建立 PrintService:

1. IsPrintEnabled 屬性,預設 false,在 OperatorWindow 加一個開關(CheckBox或Toggle)
   讓現場可以手動切換
2. 用 QuestPDF 產生單一獎項的中獎名單 PDF,排版包含:獎項名稱、中獎人姓名、
   部門(如有)、簽核欄位(給中獎者現場簽名用)
3. TryPrintIfEnabled 方法:開關關閉時直接略過;開啟時嘗試列印,任何例外只記錄
   警告訊息,絕不能讓程式中斷或影響抽獎流程繼續進行
4. 呼叫端(獎項確認完成的流程)固定呼叫 TryPrintIfEnabled,不要寫額外的
   if/else 判斷開關狀態

請同時測試「印表機不存在或發生錯誤」的情境,確認整個抽獎流程不會被中斷。
```

---

## 階段七:打包與現場排練準備

```
請協助我把整個專案發布成 self-contained 的單一 .exe,目標是現場 Windows 電腦
複製過去就能直接執行,不需要另外安裝 .NET Runtime。

請列出:
1. 發布指令(dotnet publish 的完整參數)
2. 現場排練前需要確認的檢查清單,包含但不限於:
   - 完全斷網環境下是否正常運作
   - 雙螢幕接上投影機後的顯示是否正確(包含只有單螢幕時的降級行為)
   - 印表機開關切換是否正常
   - 人員名單、獎項清單檔案路徑是否正確讀取
   - 現場新增獎項、缺席重抽的操作是否順暢
3. 一份簡易的操作手冊草稿,給現場如果不是你本人操作時,其他人也能照著執行
```
