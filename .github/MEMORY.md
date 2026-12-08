# MEMORY — 決策與變更紀錄

> 每次完成可能影響架構、規範、API 或開發流程的變更後，依下列格式在本文件**最上方**新增一筆條目（最新在前）。格式規範見 [DEVELOPMENT.md](DEVELOPMENT.md) 第 7.3 節。

---

## 📍 目前進度與下一步（交接用，每次收工前更新）

> 最後更新：2026-12-07。開發者會在公司與家裡兩台電腦間切換，**對話紀錄不會同步**，接手時以本段為準。

### 出單列印改為 iPad + PassPRNT（2026-10-04 實機測試通過）

- **規格**：`docs/prd/v5.md`（2026-10-04 定案）。重點：58mm 紙（`size=2`）、結帳不補印且有待出單品項時擋下結帳、列印失敗一律人工重按「確認訂單」、舊 LAN 直連程式已移除。出單金額：品項印總價（單價 x 數量）、同一品項的加料合併一行印加料總價、皆不印單價（2026-10-05 修訂，原為不印單價／小計）。
- **硬體**：Star mC-Print3 **MCP31L BK TC**，USB 線接 iPad 的印表機 USB-A（2.4A）孔；印表機與 PassPRNT App 紙寬須設為 58mm。
- **實作（2026-10-04）**：確認訂單／補印 → `Views/Order/Print.cshtml` 開啟 PassPRNT → 回呼 `PrintResult`（GET）→ 成功時 `PrintSucceeded.cshtml` 自動 POST `MarkPrinted` 標記送印當下的品項。出單版面在 `Views/Order/_Ticket.cshtml`。
- **已實測**：中文正常、自動切紙、印完回到同一分頁；Safari 每次都會跳 PassPRNT 確認視窗（iOS 限制，無法關閉）。
- **實機測試（2026-10-04）**：使用者以 iPad + 實體印表機測試新流程，回報**測試通過**。
  - 伺服器日誌：訂單 #2 出單兩次回報 `0 SUCCESS`；`PrintResult` 需登入才會執行並記錄，證實從 PassPRNT 回到網站時**登入狀態仍在**（`SameSite=Strict` 不影響）。
  - 過程中曾出現 PassPRNT `E004 device connection error`（回呼代碼 `4`、`ERROR_GETPORT_FAILURE`）：PassPRNT 連不到印表機，處理印表機連線後即正常；系統依規格顯示出單失敗、品項維持待出單。
- **尚未特別驗證（非必要，有機會再測）**：
  1. 15 項以上的大單能否正常列印（出單 HTML 放在網址中，過長可能失敗）。
  2. 實際缺紙時的畫面（模擬回呼已驗證會顯示失敗）。
  - 「加入主畫面」模式已於 2026-10-05 實測結案，見下方「已結案：跳過 PassPRNT 確認視窗」。
- **已決議**：作廢訂單不列印（店長在原出單手動打叉），見 2026-09-30 紀錄。

### 下一步建議

- **已於 2026-10-08 正式開幕，營業中**（營業 17:00–02:00）。開幕前完成：
  - 2026-10-07 22:49 清除正式資料庫所有測試訂單（作廢 5 張、未結帳 3 張，皆為空單或 iPad 出單實測），22:57 再刪除使用者以手機實測的 1 張；刪除前皆以 `backup-db.sh` 備份（`mantingeats_20261007_224900.sql`、`mantingeats_20261007_225724.sql`）。菜單 17 項、加料 6 項為真實資料，未更動；訂位、支出皆 0 筆。
  - 營業日改為 06:00 切換（v9），單號與報表不再於午夜切開。
  - 手機點餐實測：可建單加點，但出單須回到接印表機的 iPad 按「確認訂單」（手機印失敗時品項維持待出單、結帳會被擋下），與預期相同。
- **開幕後依店長回饋的調整（皆已部署）**：
  - 客製化品項可點多份（v10，`198fbf4`）；結帳折扣（v8）開幕前已上線。
  - 加料列整列可點選、放大 checkbox（`29e0098`）。
  - 停用 iPad 點兩下放大（`26dc0cf`）。
  - 全站金額改為整數顯示（`655aae7`）。
  - 2026-10-10 訂單列表只顯示今天營業日最新 10 筆＋查詢（v11，`8c48e9d`）：已部署（見下方部署紀錄）。
  - 2026-10-10 支出改以營業日記帳＋全站日期選擇器改用 flatpickr 放大＋支出與訂位列表每頁 10 筆（v12）：已部署（與 v13 一起，見下方部署紀錄），**日曆尚未在 iPad 實測**。本機開發資料庫有 12 筆「測試-」開頭的支出（另有使用者自行新增的 2 筆），使用者要求先保留。
  - 2026-10-10 日結（v13）：已部署（見下方部署紀錄），使用者本機測試通過。
  - 2026-10-13 整批點餐（v14，`docs/prd/v14.md`）：品項先放進「本次點餐」清單、送出即出單（手機不出單、提示到 iPad 出單；訂單列表標示待出單）；待出單上限 20 項。使用者已於本機測試通過（清單操作、送出即出單、手機提示）。已部署（見下方部署紀錄），2026-10-23 使用者回報店內實測正常。
  - 2026-10-13 未成立訂單取消即刪除（v15，`docs/prd/v15.md`）：從未出單的訂單「取消」改為直接刪除（不留單號、不進列表與日結），作廢只限已成立訂單，作廢時刪除未出單品項。使用者已於本機測試通過，已部署。
  - 2026-10-13 外帶點完即結帳（v16，`docs/prd/v16.md`）：外帶單出單成功且無待出單品項時，自動打開結帳視窗。使用者已於本機測試通過，已部署，2026-10-23 使用者回報店內實測正常。
  - 2026-11-06 日結與營收報表加入外送營收（v18，`docs/prd/v18.md`）：日結填 Uber Eats／foodpanda 訂單數、營業額、實收，報表新增總營業額、淨利改用外送實收。含 Migration `AddDeliveryToDailyClosing`。2026-11-30 已部署；**尚待店內實際日結使用一次**。
    - TTM00202 本機開發資料庫有 2026-09-29 假營業日（4 張單、1 筆支出，備註「測試-v18」）供測試 v18，只在該電腦本機。
  - 2026-11-30 叫號制開單與顧客聯（v19，`docs/prd/v19.md`）：訂單列表「內用」「外帶」一鍵開單、桌號改選填、未結帳單固定置頂（不受最新 10 筆限制）；第一次出單在廚房單後印撕線＋顧客聯（只印「您的單號」＋大字 #N）。**待 iPad 實機確認**：三位數單號是否超出紙寬、撕線是否好撕。
  - 2026-11-30 iPad 點餐畫面（v20，`docs/prd/v20.md`）：橫放左菜單、右固定點餐面板，點餐頁占滿寬度、字體放大、常用按鈕 56px；客製化面板 iPad 由右側滑出；備註快選按鈕。以 Docker WebKit 在 iPad 三種尺寸截圖檢查，**待店內 iPad 實際使用回饋**。
  - 2026-11-30 店長自行管理備註選項（v21，`docs/prd/v21.md`）：菜單管理新增「備註選項」分頁，可設共用或分類專屬，每分類上限 12 個；含 Migration `AddQuickNote`（建入原本 5 個共用選項）。
  - 2026-11-30 辣度改為 1～7（v22，`docs/prd/v22.md`）：0～6 整體平移，預設 1 → 2；Migration `ShiftSpiceLevelToOneBased` 將舊訂單辣度 +1。2026-11-30 已部署。
  - 2026-11-30 內用出完單回到訂單列表（v23，`docs/prd/v23.md`）：使用者急件，本機測試通過；外帶維持停在訂單頁自動結帳。2026-11-30 已部署；**尚待店內實測**。
  - 2026-12-01 點餐以總份數顯示、日結補填外送免填原因並修正錯誤訊息被捲出畫面（v24，`docs/prd/v24.md`）：本機 Chrome 實測通過，2026-12-01 已部署；**尚待店內實測**（份數對單、補填外送）。11-28 無日結紀錄，可補做。
  - 2026-12-01 iPad 觸控優化第一批（v25，`docs/prd/v25.md`）：訂單列表整列可點、全站按鈕／輸入框 44px、選單 992px 以下收合。本機 Chrome 實測通過，2026-12-01 已部署，**尚待店內 iPad 實測**。**第二批**已做成 v26（見下一條）；**第三批**手機點餐底部固定送出列待實機確認。
  - 2026-12-01 iPad 觸控優化第二批、點餐卡片連點加量（v26，`docs/prd/v26.md`）：管理頁整列點擊、支出／訂位／備註選項刪除移到編輯頁、菜單下架留列表、全站 44px、點餐卡片移除 −／＋ 改連點加量。本機 Chrome 實測通過，2026-12-01 已部署，**尚待店內 iPad 實測**。
  - 2026-12-01 資安修復（v27，`docs/prd/v27.md`）：安全標頭（含 CSP、HSTS 1 年並修正 HSTS 未送出）、容器改非 root（部署需一次性 chown 金鑰 volume）、備份腳本密碼不上指令列並 gzip 壓縮。agent 在獨立 worktree 完成，本機預演部署與 Chrome 實測通過；出單頁須於 iPad 實測。
  - 2026-12-01 升級 .NET 10（v28，`docs/prd/v28.md`）：執行環境 .NET 10 LTS、EF Core 維持 9（Pomelo 尚無 EF Core 10 版本，待觀察）。v27＋v28 於 2026-12-01 15:41 一起部署；**尚待 iPad 實際出單確認**（PassPRNT 開啟、回站標記已出單）及 iPad 是否保持登入（使用者表示目前沒有 iPad 可測）。
  - 2026-12-01 點餐右側清單排版（v29，`docs/prd/v29.md`）：每列固定兩行（品名／辣度・加料・備註）、備註改文字連結、份數組相連、小計對齊、✕ 淡灰。本機 Chrome 實測通過，2026-12-01 已部署；手機寬度與店內 iPad 尚未實機確認。
  - 2026-12-01 營收報表改善（v30，`docs/prd/v30.md`）：品項排行依分類分段（小計、占比）、排序切換、列出未售出上架品項、加料排行比照排序與占比、占比未滿 1% 顯示一位小數、篩選新增「上個月」。本機 Chrome 實測通過，2026-12-01 已部署。
  - 2026-12-01 營收報表品項排行可摺疊（v31，`docs/prd/v31.md`）：預設全部收合、點分類列展開、全部展開／收合、`sessionStorage` 記住展開狀態；占比 0.96% 顯示「1%」。本機 Chrome 實測通過，2026-12-01 已部署。
  - 2026-12-01 選單順序與客製化面板（v32，`docs/prd/v32.md`）：訂位記錄移到選單最後；辣度改紅色系並移到最上、份數移到底部固定列（店員常把辣度看成份數）；加料預設收合、收起時顯示已選摘要。本機 Chrome 實測通過，2026-12-01 已部署，**尚待店內 iPad 實測**。
  - 2026-12-01 菜單管理品項列表（v33，`docs/prd/v33.md`）：分類篩選按鈕（記住選的分類）＋搜尋框、上架區拿掉狀態欄、客製化標籤移到品名下方。本機 Chrome 實測通過，2026-12-02 已部署。
  - 2026-12-01 網站圖示（v34，`docs/prd/v34.md`）：取代範本預設 favicon，改橘底白色碗筷（svg＋ico＋iPad 主畫面 `apple-touch-icon.png`）。本機 Chrome 確認通過，2026-12-02 已部署。iPad 主畫面捷徑需刪除後重新加入才會換圖示。
  - 2026-12-02 點餐結帳流程優化（v35，`docs/prd/v35.md`）：登入直達訂單、首頁改店長「今日概況」（含今日訂位）、選單調整（帳號管理移右側）；訂單頁拆出「訂單查詢」、單號找單、未結帳直接結帳、未結帳區塊醒目；結帳視窗兩欄＋按鈕固定底部；品項編號與點餐頁編號快速輸入；全站待出單提醒、改版通知、頁面「？說明」；日結外送品項份數（報表同步）；支出總額＋分類小計。含 Migration `AddDailyClosingDeliveryItems`、`AddMenuItemCode`（皆只新增）。本機 Chrome 實測通過，2026-12-02 已部署，**尚待店內實測**。**店內需知**：流程變動多，部署後請店長看「本次更新」；品項編號需店長在菜單管理設定，並與紙本點單號碼一致才有效。
  - 2026-12-02 選單「點餐」「訂單查詢」分開、隱藏伺服器標頭（v36，`docs/prd/v36.md`）：選單「訂單」改名「點餐」並新增「訂單查詢」、拿掉點餐頁右上角查詢按鈕；Kestrel 不送 `Server`、Caddy 移除 `Server`／`Via`（先前待辦「server 標頭顯示 Kestrel」結案）。本機 Chrome 實測通過，2026-12-02 已部署，正式環境已確認標頭消失。
  - 2026-12-02 不被搜尋引擎收錄、資安強化、密碼 4～12 碼（v37，`docs/prd/v37.md`）：全站 `X-Robots-Tag: noindex, nofollow`（不用 robots.txt Disallow）、正式環境登入／防偽 Cookie 一律 Secure、COOP／CORP same-origin；新密碼 4～12 碼（使用者決定，舊密碼仍可登入）。本機 Chrome 實測通過，2026-12-02 已部署。**待使用者處理**：Google Search Console 申請移除已收錄結果（需驗證網域）；異地備份（建議 Google Drive＋rclone 加密，免費）；Cloudflare 代理。
  - 2026-12-02 頁面過期不再顯示空白 400（v38，`docs/prd/v38.md`）：使用者回報舊登入頁網址登入一直 400；防偽驗證失敗時登入頁導回新登入頁並提示、其他表單顯示「頁面已過期」說明頁，驗證不放寬。本機實測通過，2026-12-02 已部署，正式環境實測通過。
  - 2026-12-03 日結外送品項分類收闔、報表合併外送份數、出單不印 emoji（v39，`docs/prd/v39.md`）：日結外送品項每個分類各自收闔；營收報表品項排行加「外送」「合計」欄（店長叫貨用），移除下方獨立外送表；出單去掉品名／加料／備註的 emoji，品名改回有 emoji 的原名（15 項）。本機測試通過，2026-12-03 已部署並完成品名還原，**出單去 emoji 尚待 iPad 實際出單確認**。
  - 2026-12-04 品名改回無 emoji（正式環境資料異動，使用者表示店內想要沒有 emoji 的版本）：15 項改回 v39 部署前備份（`mantingeats_20261203_104716.sql.gz`）中的名稱，其中 5 項文字也不同（爆多魚卵麵、金蒜牛肋、醬烤牛肋、鹹七檸、鴛鴦奶茶）。執行前備份 `mantingeats_20261204_143734.sql.gz`；以單一 UPDATE 執行，條件為 Id＋目前名稱且 15 筆全部相符才更新，結果 15 筆，查詢確認無誤。出單去 emoji（v39）保留。
  - 2026-12-04 查詢自動送出與表單檢查、菜單拖曳排序、內用出單後防誤觸開單（v40，`docs/prd/v40.md`）：查詢頁起訖日改同一日曆選完即查＋快捷按鈕、日期範圍與選項值統一檢查（9999 年不再錯誤頁）、訂位限 17:30～01:00；取消訂單只提示一次；訂單查詢日曆最晚到今天；菜單品項與分類改拖曳排序（品項列表拿掉「全部」）；內用出完單回點餐頁大字「#N 已出單」並暫停一鍵開單 1.5 秒；Caddyfile 預先設定 Cloudflare 真實 IP（灰雲下不影響）。含 Migration `AddMenuItemSortOrder`（只新增欄位）。本機 Chrome 實測通過，2026-12-04 已部署，**iPad 拖曳手感、防誤觸尚待店內實測**。
  - 2026-12-04 員工餐、header 選單加大（v41，`docs/prd/v41.md`）：右上角「員工餐」（所有登入者）比照點餐選品，只記品項與份數、不出單；店長在支出記錄「員工餐待填成本」逐筆填成本，自動新增分類「員工餐」的支出（日期＝員工餐營業日）；營收報表品項排行加「員工餐」欄（合計含員工餐、未售出不含）。header 選項加大到 48px、目前頁面淡橘底、帳號管理與登出收進使用者名稱下拉、iPad 橫放只顯示圖示。含 Migration `AddStaffMeal`（只新增兩張表）。本機 Chrome 實測通過，2026-12-04 已部署，**iPad 實機與店內使用尚待確認**。手機點餐草案改編號為 `docs/prd/v42.md`（後再改為 v43）。
  - 2026-12-04 員工餐成本改在日結填、只記錄不算支出（v42，`docs/prd/v42.md`）：日結頁「員工餐」區塊由店長填成本（與日結表單分開送出，日結前後、隔天都能補填，不必重新日結）；成本記在員工餐本身，不再產生「員工餐」支出，不影響日結應有現金與報表淨利（避免與食材採購重複扣、避免日結假溢收）；支出頁改為待填日期提醒並連到日結頁，報表顯示員工餐成本合計。Migration `StaffMealCostOnRecord`（新增成本欄、移除 ExpenseId）。本機 Chrome 實測通過，2026-12-04 已部署，**店內日結填成本尚待實際使用確認**。手機點餐草案改編號為 `docs/prd/v43.md`（2026-12-06 再改為 v44）。
  - 2026-12-04 日結頁刪除員工餐（v42.1，`docs/prd/v42.md` 3.4 節）：日結頁員工餐區塊每列加「刪除」（店長限定），刪完回到同一天的日結頁，前幾天送錯的員工餐在此刪除（員工餐頁只列今天）；一併補頁面「？說明」：點餐首頁（出單後大字單號、1.5 秒暫停開單）、日結頁（員工餐成本與刪除）、員工餐頁新增說明。無 Migration。本機 Chrome 實測通過，2026-12-04 17:04 已部署。
  - 2026-12-04 頁面說明補齊（v42.2，`docs/prd/v42.md` 3.5 節）：菜單管理、營收報表、支出記錄、訂單查詢、訂位記錄加「？說明」（今日概況、帳號管理、日結紀錄、新增／編輯頁不加）；營收報表說明寫清楚「店內營收」（實收，含加料、扣折扣）與品項表「金額」（原價，不含加料與折扣）的差別。`DEVELOPMENT.md` 7.2 節新增規則：改功能要在同一個 commit 更新該頁說明。只改畫面文字，無 Migration。本機 Chrome 確認通過，已部署（與 v43 一起）。
  - 2026-12-06 未結帳訂單切換內用／外帶、指定桌號開單簡化（v43，`docs/prd/v43.md`）：訂單頁通路標籤旁「改外帶／改內用」（只限未結帳、不補印、背景送出不清掉本次點餐清單、改外帶清空桌號）；點餐頁未結帳列表**不放**按鈕（使用者決定）。指定桌號開單拿掉通路選單、固定內用、桌號必填。無 Migration。本機實測通過，已部署（tag `v43`，2026-12-06），**尚待店內實測**。**店內需知**：開錯內用／外帶不必再取消或作廢重開，到訂單頁按單號旁的按鈕即可。原 v43 手機點餐草案改為 `docs/prd/v44.md`。
  - 2026-12-08 已出單品項可移除（v43.4，`docs/prd/v43.md` 第 9 節）：店內出單後點錯菜、不知道要用給折扣退品，使用者決定已出單品項也能直接移除（確認訊息「點錯了？確認廚房還沒做再移除」），但最後一道已出單品項不能移除（防移光後取消整張刪除）；移除已出單品項記日誌。無 Migration。測試 372 項通過，**尚未部署**。**店內需知**：點錯菜直接在訂單頁明細按「移除」。
  - 2026-12-07 金流稽核修正（v43.1，`docs/prd/v43.md` 第 6 節）：全面稽核（原 341 項測試全過＋逐項審查金額邏輯）後修兩項：①已出單品項不能移除（原本移光後可「取消」整張刪除、不留紀錄），客人要退在結帳時用「給折扣」扣掉並寫明原因、整張不要則作廢（單品作廢評估後暫不做）；②結帳送畫面原價 `expectedTotal`，與目前總額不同就擋下（防結帳視窗開著時被加點、折扣以舊金額計算）。無 Migration。測試 346 項通過，已部署（tag `v43.1`，2026-12-07，與 v43.3 一起）。
  - 2026-12-07 稽核低風險項目修正（v43.2，`docs/prd/v43.md` 第 7 節）：結帳以品項重算總額比對、加點後總額上限 $100,000（同收款上限，避免超出 `decimal(10,2)` 存檔失敗）、員工餐份數合併不溢位、報表占比極小顯示「<0.1%」、`StaffMealController` 類別註解更新、依單號找單改為今天營業日優先（原 v35 未結帳優先，使用者決定修改）。無 Migration。測試 349 項通過，已部署（tag `v43.2`，2026-12-07，與 v43.3 一起）。**稽核剩餘項目（v43.3，需 Migration，待寫設計）**：結帳與加點同時發生（Order 並行控制欄位）、同營業日單號可能重複；已日結營業日的單被作廢不提醒重新日結（使用者未決定是否修）。
  - 2026-12-07 營業日欄位與並行控制（v43.3，`docs/prd/v43.md` 第 8 節）：訂單新增營業日與版本號欄位，同營業日單號由資料庫唯一限制擋重複（撞號開單自動重試 3 次）；結帳／作廢／取消／移除品項遇並行衝突擋下並提示重新整理，加點與出單標記自動重試一次，改通路回 409；舊單在訂單頁標題與未結帳列表顯示「#N（MM/dd）」，依單號找到舊單時提示日期。含 Migration `AddOrderBusinessDateAndVersion`。測試 371 項通過，本機瀏覽器實測通過（舊單顯示日期、找單日期提示、新單 #1），已部署（tag `v43.3`，2026-12-07），**尚待店內實測**（新營業日開單從 #1 起、舊單顯示日期）。部署：先備份、再跑 `scripts/check-duplicate-daily-numbers.sql`，有結果列時 Migration 會自動改號（輸出存為改號紀錄），存下後部署。本機 Docker 資料庫 `ManTingEatsDb_ProdCopy` 開發期間已套用 v43.3 Migration；在合併前用 v43.2 程式重建本機 Docker 會無法開單。待辦：待出單提醒、訂單查詢、日結列表、開單重複桌號提示、出單預覽頁仍顯示純 #N（後續再決定是否加日期）。
  - **待使用者回覆**：支出「分月份」是指查詢或輸入（使用者晚上問店長）；支出篩選建議（本週／本月／上月快速按鈕、預設本月；分類小計已於 v35 完成）。正式資料已於 2026-12-01 複製到本機並去識別化（`ManTingEatsDb_ProdCopy`）。
  - **已結案（v35）**：點餐入口改為登入直達訂單頁、首頁改為店長今日概況。
  - **使用者確認（2026-11-30）**：目前只收現金、無多元支付安排；不需開發票；暫不請員工。尖峰時點餐來不及（現況：客人手寫點單、店員事後補打進系統），為下一階段優先優化目標；報表維度可一併規劃。
  - **規劃中（2026-11-30 提出，待使用者決定後以 2 個 agent 分頭實作）**：
    - ~~品項排行~~ → **2026-12-01 已做成 v30**（依分類分段、未售出在各分類段內列出，不另成一區）。
    - 月結：目前沒有月結功能；營收報表「本月」即當月合計，且**已含外送**（總營業額＝店內＋外送營業額、淨利＝店內＋外送實收−支出，只計已日結的營業日並提示未日結天數）；日結紀錄每天一列含外送營業額，無月合計。待使用者選：A 月報表（每日一列＋月合計）、B 月結帳（存成不可變紀錄）、C 匯出 CSV／Excel、或維持現狀。
  - 2026-10-25 店長自行管理菜單分類（v17，`docs/prd/v17.md`）：分類改為資料表，菜單管理新增「分類」分頁（新增、改名、上移／下移、只停用不刪除；有上架品項時不能停用）；分類、品項、加料下架／停用的收到列表最下方收合區塊。含 Migration `AddMenuCategory`。使用者已於本機測試通過，2026-10-25 已部署（見下方部署紀錄），2026-10-26 使用者回報店內實測正常。
- **接下來的期限與待辦**：
  - **Cloudflare 代理（2026-11-30 決定，排在手機點餐上線前，獨立一次維運）**：DNS 由灰雲改橘雲。①憑證改用 Cloudflare Origin Certificate＋SSL 模式 Full (strict)（憑證與私鑰只放主機、不進 repo；改回灰雲時 Caddy 需改回 Let's Encrypt）；②Caddyfile 設 Cloudflare `trusted_proxies`、以 `CF-Connecting-IP` 取真實 IP 並傳給 web（否則手機點餐的 IP 頻率限制與封鎖會變成全店共用；**v40 已完成**）；③Vultr 防火牆 80／443 只允許 Cloudflare IP 範圍；④手機點餐上線前在 Cloudflare 對 `/m` 設 1 條頻率限制規則。白天準備、打烊後切換，驗證 HTTPS 登入、iPad 出單、日誌為真實 IP。Cloudflare 免費方案與 Vultr 防火牆皆無額外費用（切換前再查官網確認）。還原：改回灰雲＋防火牆＋Caddy 改回 Let's Encrypt。
  - **2026-11-06 Vultr 促銷額度到期**，之後由信用卡扣款（主機＋自動備份約 $12／月）。
  - 正式環境還原演練：**2026-10-10 使用者決定取消**，不執行。`docs/operations.md` 仍保留演練章節與待辦勾選項，尚未同步修改。
  - SSH 已於 2026-10-10 改為只允許金鑰登入＋fail2ban（健檢發現近 7 天約 6 萬次密碼暴力破解）。**另一台電腦需先加入 SSH 公鑰才能連線。** 電腦 TTM00202 已產生 `~/.ssh/mantingeats`（公鑰註解 `mantingeats-TTM00202`），**2026-11-30 已加入主機 `authorized_keys`，可用金鑰登入**（`ssh -i ~/.ssh/mantingeats root@主機IP`）；Vultr 網頁主控台無法貼上，可改在主機執行 `curl -s https://github.com/MarioooooLin.keys | grep GefrxNlugv >> /root/.ssh/authorized_keys`（需先把該公鑰加到 GitHub 帳號）。
  - MySQL 8.0 可能已結束支援（正式機為 8.0.46，支援狀態待官網確認），另排時間升級 8.4 LTS：帳號皆為 `caching_sha2_password`、無自訂參數，相容性風險低；升級後無法降版，需先備份、先在本機測。改兩個 compose 的 image 與 `Program.cs` 的 `ServerVersion`。
  - **開店前 iPad 確認**：v12 放大日曆（含「清除」、訂位時間）、新增支出預設營業日、v13 日結實際使用一次。
- **規劃中（待使用者／店長決定）**：
  - **手機點餐（PRD 草案 `docs/prd/v44.md`，2026-12-03 補齊五段；2026-12-04 使用者決定之後再考慮，異地備份同）**：解決尖峰點餐來不及（現況客人手寫、拿到櫃台、店員補打，打單慢、手寫難讀、沒空打三者皆有）。
    - **已決定**：手機點餐與紙本並行（客人約一半願用手機）；內用送出後不必到櫃台，進 iPad「待確認」由店員確認後出單、單號顯示在手機；外帶到櫃台付款時確認；內用可在同一支手機加點（確認後併入原單、同單號）；菜單只顯示文字（不放照片）；實作採**另開「待確認點單」資料表**，店員確認時才建立正式訂單（建單員工＝確認者、此時才給單號），正式訂單、日結、報表規則不動（不採在 Order 加 Pending 狀態）。內用吃完付、外帶點完付；尖峰約 3～4 組同時點、每單 3～4 項。
    - **第 1 段 顧客端（待確認）**：QR Code 網址 `/m?k=金鑰`，免登入、不收個資；文字菜單、客製化（辣度 1～7、加料、備註快選沿用 v21）；「我的點單」顯示原價合計；單品 ≤10 份、每單 ≤20 項；送出時選內用／外帶。狀態頁每 5 秒輪詢：等待確認（可取消；外帶顯示取件代碼如 K7）→ 已確認大字「您的單號 #N」（內用有「加點」）→ 被刪除／逾時「店家未受理，請洽櫃台」→ 被封鎖「目前無法受理手機點餐，請洽櫃台」。以隨機 cookie 連結手機與訂單，有效至營業日 06:00；只有內用、已確認、未結帳可加點；折扣抹零只在櫃台。
    - **第 4 段 防護（待確認）**：核心為店員確認才成單出單；QR 金鑰（外流時店長更換並重印）；同 cookie 同時 1 張待確認（含加點）、同 IP 10 分鐘 5 張、全店待確認上限 15（超過提示到櫃台點）、30 分鐘未確認自動失效；營業時間外拒收＋iPad「暫停手機點餐」開關；單品超過 10 份擋下、整單超過 NT$2,000 標紅；刪單時可「封鎖這支手機」（cookie 至 06:00、IP 1 小時），菜單管理「封鎖名單」可逐筆解除；佇列風險標示（首次送單、同 IP 短時間多張、今日被刪過單）；價格由伺服器計算、加點只認 cookie、備註 100 字並輸出編碼、記錄 IP 與 cookie 代碼；上線前 `/security-review`。門檻皆為常數。**不做**：嚴格模式（內用首單也到櫃台）、Turnstile、每張貼紙各自金鑰、獨立容器隔離、獨立子網域（觀察後再議）。
    - **弱掃對手機點餐的建議（2026-11-30，併入設計）**：首次以金鑰進入即換成 cookie 並 303 導向去掉 query（cookie HttpOnly／Secure／SameSite=Lax／Path=/m、DataProtection 簽章、帶金鑰版本，換金鑰舊 cookie 即失效）；全站 `Referrer-Policy: no-referrer`、日誌過濾 `k` 參數；金鑰 ≥128-bit、只存 SHA-256、以 `CryptographicOperations.FixedTimeEquals` 比對、不進 repo；IP 限制以 IPv6 /64 計算（行動網路 CGNAT 共用 IP，限制不可太嚴）；全站 FallbackPolicy 預設需登入、只有 `/m` 標 `[AllowAnonymous]`；匿名備註會出現在 iPad 與出單上，需防儲存型 XSS 與假備註；真實 IP 依賴 Cloudflare 代理待辦（`trusted_proxies`＋`CF-Connecting-IP`），須在手機點餐上線前完成。
    - **待使用者決定**：①手機備註只能用快選選項（建議，防假備註）或可自由輸入並標示「顧客備註」；②營業時間寫死 17:00–02:00＋暫停開關，或後台可設定；③確認第 1 段、第 4 段；④第 2 段（iPad 待確認佇列）、第 3 段（確認轉單與出單）、第 5 段（資料表與測試）尚未討論。
  - **全專案弱掃（2026-11-30，Semgrep／gitleaks／ZAP baseline（僅本機）／套件 CVE／人工審查，標準比照 ASVS L2）**：Critical 0、High 0，另有中低風險項目待排修。**repo 為公開，弱點細節不寫在此**；詳細報告為本機機密檔、不入 repo（在電腦 TTM00202 的 Claude 暫存資料夾，換電腦需重跑掃描）。其中一項須與 Cloudflare 代理待辦一起處理。待決定是否排修。
  - 電子支付與外送（2026-10-10 討論）：LINE Pay、街口採櫃台貼 QR Code；外送計畫開 Uber Eats、foodpanda。建議第一階段只「記錄」（訂單加付款方式、外送通路；日結只算現金營收），不串 API。待決定：外送是否另訂價、外送營收記售價或扣抽成後金額、是否記平台訂單編號、是否允許混合付款。foodpanda／Uber Eats 的 API 是否開放給單一店家不確定，需向平台確認。外送自動出單需 Star CloudPRNT（印表機須上網、出單流程重寫）。
  - 外送接單與出單評估（2026-10-23，已申請 Uber Eats，之後開 foodpanda）：
    - **結論：不串 API**，外送單用各平台自己的接單 App。Uber Eats Marketplace API 需 Uber 書面核准（NDA、授權合約），單一店家／台灣能否申請不確定；接單成功率低於 99% 可能被撤權或停店；且我們出單只能由 iPad 網頁觸發 PassPRNT，伺服器無法直接出單。foodpanda（Delivery Hero）API 文件定位為 POS 業者串接。兩平台都串時優先考慮第三方整合服務（如 Deliverect）或改用已串接的 POS，不自行分別串接。
    - **現況**：店內出單機為 Star mC-Print3 **MCP31L**（LAN＋USB，**無藍牙**），以 USB 接 iPad；店內網路線拉不到出單機。iPad 上的 Uber Eats 接單 App（「訂單管理後台」）找得到 MCP31L，但測試列印不出紙（已排除 PassPRNT 佔用、出單機本身正常）；可能為指令模式（emulation）不相容或 iPad 版不支援 USB 出單，**勿自行修改出單機設定**（可能讓 PassPRNT 也印不出），需問 Uber 台灣客服或 Star 經銷商。
    - **目前做法**：先只看單不印，建議 Android 平板專門接 Uber 單（接電源、音量開大、關自動鎖定），iPad 維持點餐出單。同一帳號能否兩台同時登入未確認。
    - **長期出單（待詢問後決定）**：Uber 台灣官方教學（2025-09-22）只示範藍牙出單機 Epson TM-M30／TM-M10，未提 mC-Print3；foodpanda 查不到支援清單。若換機須選 **Star 品牌**（PassPRNT 只支援 Star，換 Epson 需重寫出單），候選 mC-Print3 MCP31LB／MCP31CBI（藍牙＋USB）；需先向 Uber、foodpanda、Star 經銷商確認支援並最好實機測試，另確認兩平台 App 能否共用同一台藍牙出單機。若任一平台不支援 Star，則保留現機給點餐系統，另買兩平台都支援的藍牙出單機專印外送單。
    - ~~外送業績是否進報表／日結仍待決定~~ → **2026-11-06 已決定並實作（v18）**：日結時手動填各平台當日訂單數、營業額、實收，報表納入；見 2026-11-06 紀錄。
    - 出單機（2026-11-06 討論，未決定）：若要擺脫 PassPRNT 並與外送共用，候選 Epson TM-m30III Wi-Fi＋藍牙版（支援 Server Direct Print，Uber 台灣教學示範 TM-M30；台灣版料號與繁中字型待問經銷商，**勿從淘寶買大陸版**），需店內 Wi-Fi 且出單程式重寫、改 80mm。CP 值最高的替代方案：點餐維持 MCP31L＋PassPRNT，外送另買雙平台出單機（如「熊好印」雲端機約 NT$4,500）。foodpanda 無公開支援清單，兩平台能否共用一台藍牙機未確認。
  - 業界標準優化建議（2026-10-10 提出）：已完成 SSH 加固與容器日誌上限；其餘依序為異地備份、外部監控（UptimeRobot）、GitHub Actions CI、改為 CI 建置 image、稽核紀錄（支出修改／訂單作廢）、單號唯一索引、營收計算抽 Service 層（做電子支付前建議先做）、Caddy 安全標頭、隱私權政策聯絡資訊。
  - 其他見下方「Review 待辦」（隱私權政策聯絡資訊、README 整理等）。

### 正式環境主機與網域（2026-10-06 上線，2026-10-08 正式開幕）

- **VPS：Vultr 東京機房，Regular Cloud Compute 2GB**（1 vCPU / 2GB，約 $10／月）。
- **Vultr 費用**：新帳號促銷額度 $250，**2026-11-06 到期**（過期作廢），期間內費用由額度扣抵；之後改由使用者綁定的信用卡扣款，主機＋自動備份約 **$12／月**。帳務頁的 Current Balance 負數代表尚有額度。
- **網域：Cloudflare Registrar 註冊 `.com`**（成本價約 $10.46／年，續約不漲）。**2026-10-06 已註冊完成**；網域名稱不寫在公開 repo，部署時填入 VPS 上的 `.env`（`DOMAIN`）。DNS 由 Cloudflare 代管，A 記錄指向 VPS IP，**proxy 設為灰色雲（DNS only）**，讓 Caddy 直接向 Let's Encrypt 申請憑證。
- **部署完成（2026-10-06）**：
  - 主機：Ubuntu LTS、時區 Asia/Taipei、Docker 29.8.2／Compose v5.6.0；Vultr 防火牆群組開放 22／80／443；swap 為 Vultr 預建的 5.3GB（不需另加，`fallocate` 會因 swapfile 使用中而失敗）。實際可用記憶體約 1.6GB（系統保留一部分）。
  - 程式位於 `/opt/mantingeats`（`git clone`），`.env` 權限 600；兩組 DB 密碼以 `openssl rand -hex 16` 產生，**第一次啟動後不可再改**（MySQL 只在資料庫初始化時讀取）。網站帳密由使用者自行設定。
  - `docker compose -f docker-compose.prod.yml up -d --build` 後 web／db／caddy 皆 Up，Caddy 已取得 Let's Encrypt 憑證，網站可正常開啟。
  - 更新程式：`cd /opt/mantingeats && git pull && docker compose -f docker-compose.prod.yml up -d --build`（資料存於 Docker volume，Migration 啟動時自動套用）。更新前可先 `sh scripts/backup-db.sh` 手動備份；**挑打烊時段更新**（約中斷 10～60 秒）。
  - 2026-12-01 17:35（**營業中**，使用者要求部署；切換前確認未結帳訂單 0 張，只查筆數）更新至 `e71cd57`（v32 選單順序、客製化面板份數辣度區分、加料收合，只改畫面）：更新前備份 `mantingeats_20261201_173311.sql.gz`；先 `build --pull web`（舊版持續服務）再 `up -d`；web 重啟次數 0、日誌無錯誤，HTTPS 登入頁 200，正式網站 `site.css` 含 `addons-toggle`，確認新版生效。tag `v32`。
  - 2026-12-02 14:38（未營業；切換前未結帳訂單 1 張，只查筆數，重啟僅中斷數秒、資料不受影響）由 `e71cd57`（v32）一次更新至 `90b0bea`（v33 菜單管理篩選、v34 網站圖示、v35 點餐結帳流程優化）：更新前備份 `mantingeats_20261202_143808.sql.gz`；`build --pull web` 再 `up -d`；啟動時套用 Migration `AddDailyClosingDeliveryItems`、`AddMenuItemCode`；web 重啟次數 0、日誌無錯誤，HTTPS 登入頁 200、`favicon.svg` 200、未登入開首頁 302 轉登入頁，正式網站 `site.css` 含 v35 新樣式。tag `v33`（`3ce2794`）、`v34`（`1439b27`）、`v35`（`90b0bea`）。另確認 2026-12-02 08:00 排程備份已產生 `.sql.gz`（v27 新備份腳本正常）。
  - 2026-12-02 14:59（未營業；切換前未結帳訂單 1 張，只查筆數）更新至 `ae69204`（v36 選單點餐／訂單查詢、隱藏 Server／Via）：更新前備份 `mantingeats_20261202_145945.sql.gz`；`build --pull web` 再 `up -d web`。**Caddyfile 以單一檔案掛載，`git pull` 換檔後容器仍讀舊檔（inode 改變），`caddy reload` 無效，需 `up -d --force-recreate caddy`**（憑證在 volume，不受影響）。web 重啟次數 0、web／caddy 日誌無錯誤；HTTPS 登入頁 200，回應已無 `Server`、`Via`（頁面與靜態檔皆確認），CSP、HSTS、X-Frame-Options、X-Content-Type-Options 仍在。tag `v36`。
  - 2026-12-02 15:34（未營業；切換前未結帳訂單 0 張，只查筆數）更新至 `27a2e72`（v37）：更新前備份 `mantingeats_20261202_153443.sql.gz`；第一次 `build`＋`up -d web` 未換到新容器，重跑後才換新（部署後須確認 web 建立時間）。正式網站已送出 `X-Robots-Tag`、COOP／CORP，防偽 Cookie 帶 `secure`。tag `v37`。15:37 重開主機套用系統更新，約 1 分鐘恢復：容器自動啟動、web 日誌無錯誤、HTTPS 登入頁 200、所有安全標頭仍在、無 `Server`／`Via`。
  - 2026-12-07 16:35（未營業，開門前；切換前未結帳訂單 0 張，只查筆數）由 `3e2aa45`（v43）一次更新至 `89a9388`（v43.1 金流稽核修正、v43.2 稽核低風險修正、v43.3 營業日欄位與並行控制）：更新前備份 `mantingeats_20261207_163510.sql.gz`；跑 `scripts/check-duplicate-daily-numbers.sql` 無結果列（沒有訂單被改號）；`build --pull web`＋`up -d`；啟動時套用 Migration `AddOrderBusinessDateAndVersion`，web 日誌無錯誤；抽查最近 7 個營業日回填，CreatedAt（UTC）皆落在台北 06:00～隔天 05:59；HTTPS 登入頁 200。tag `v43.1`（`c6992ad`）、`v43.2`（`bf2769f`）、`v43.3`（`89a9388`）。
  - 2026-12-06 更新至 `3e2aa45`（v42.2 頁面說明補齊＋v43 未結帳訂單切換內用／外帶、指定桌號開單簡化，皆無 Migration），由使用者於另一台電腦部署，部署細節未記錄於本機。tag `v43`（`3e2aa45`）。
  - 2026-12-04 17:04（未營業，開門前；使用者改為立即部署，取消原訂 02:05 計時；切換前未結帳訂單 0 張，只查筆數）更新至 `6f64c51`（v42.1 日結頁刪除員工餐 `c0ef659`＋頁面說明補齊 `6f64c51`，無 Migration）：更新前備份 `mantingeats_20261204_170501.sql.gz`；`build --pull web`＋`up -d web`。web 為 17:06 建立的新容器、重啟 0、日誌無錯誤；HTTPS 登入頁 200、未登入開員工餐／日結 302，無 `Server`／`Via`。tag `v42.1`（`6f64c51`）。
  - 2026-12-04 16:56（未營業；切換前未結帳訂單 0 張，只查筆數）更新至 `ba31711`（v42 員工餐成本改在日結填、只記錄不算支出）：部署前唯讀確認 `StaffMeals.ExpenseId` 全為 NULL、「員工餐」支出 0 筆；依使用者要求刪除正式環境測試員工餐 1 筆（Id 1，味噌湯×1，16:39 建立；刪除前備份 `mantingeats_20261204_165549.sql.gz`，`DELETE ... WHERE Id = 1` 影響 1 筆，品項串聯刪除，員工餐與品項皆 0 筆）。更新前再備份 `mantingeats_20261204_165628.sql.gz`；`build --pull web`＋`up -d web`。web 為 16:58 建立的新容器、重啟 0、日誌無錯誤；套用 Migration `StaffMealCostOnRecord`，確認 `StaffMeals` 已無 `ExpenseId`、新增 `Cost`／`CostFilledAt`／`CostFilledByEmployeeId`；HTTPS 登入頁 200、`site.css` 200、未登入開日結 302，無 `Server`／`Via`。tag `v42`。
  - 2026-12-04 16:16（未營業；切換前未結帳訂單 0 張，只查筆數）更新至 `b7005f5`（v41 員工餐、header 選單加大）：更新前備份 `mantingeats_20261204_161608.sql.gz`；`build --pull web`＋`up -d web`。web 為 16:17 建立的新容器、重啟 0、日誌無錯誤；啟動時套用 Migration `AddStaffMeal`（員工餐表 0 筆）；HTTPS 登入頁 200、`site.css` 含新樣式、未登入開 `/StaffMeal` 302 轉登入頁，無 `Server`／`Via`。tag `v41`。本機測試用員工餐已刪除（本機員工餐與員工餐支出皆 0 筆）。
  - 2026-12-04 15:24（未營業；切換前未結帳訂單 0 張，只查筆數）更新至 `24a7f37`（v40 查詢選完即查與表單檢查、菜單拖曳排序、內用出單後防誤觸開單、Caddyfile Cloudflare 真實 IP）：更新前備份 `mantingeats_20261204_152433.sql.gz`；`build --pull web`＋`up -d web`，Caddyfile 有改因此 `up -d --force-recreate caddy`。web、caddy 皆為 15:26 建立的新容器、重啟 0、日誌無錯誤；啟動時套用 Migration `AddMenuItemSortOrder`（39 個品項排序值皆為 0，順序同前）；HTTPS 登入頁、`site.css`（含新樣式）、`Sortable.min.js` 皆 200，CSP、HSTS 仍在、無 `Server`／`Via`。tag `v40`。
  - 2026-12-03 10:47（未營業；切換前未結帳訂單 1 張，只查筆數，資料在資料庫不受重啟影響）更新至 `780095f`（v39 日結外送分類收闔、報表合併外送份數、出單不印 emoji）：更新前備份 `mantingeats_20261203_104716.sql.gz`；web 為 10:49 建立的新容器、重啟 0、日誌無錯誤、登入頁 200。部署後以單一交易執行品名還原（15 筆，條件含目前名稱），查詢確認 15 筆皆為 12/01 備份中的原名（含 emoji）。tag `v39`。
  - 2026-12-02 16:29（未營業；切換前未結帳訂單 0 張，只查筆數）更新至 `387983f`（v38 頁面過期不再空白 400）：更新前備份 `mantingeats_20261202_162944.sql.gz`；web 重建時間確認為新容器、重啟 0、日誌無錯誤。正式環境實測：以不帶 Cookie 的舊 token 送出登入（模擬過期登入頁）→ 302 導回同網址登入頁並顯示黃色提示，在新頁面再送出正常（200）；未登入送出其他表單仍先轉登入頁。tag `v38`。
  - 2026-12-01 17:01（剛開店；切換前再次確認未結帳訂單 0 張，只查筆數）更新至 `f08bff7`（v31 報表品項排行可摺疊，無 Migration）：更新前備份 `mantingeats_20261201_165948.sql.gz`；先 `build --pull web`（舊版持續服務）再 `up -d`；web 重啟次數 0、日誌無錯誤，HTTPS 登入頁 200，正式網站 `site.css` 含 `item-ranking-toggle`，確認新版生效。tag `v31`。
  - 2026-12-01 16:38（開店前；部署前確認未結帳訂單 0 張，只查筆數）更新至 `cb982a3`（v30 營收報表改善，無 Migration）：更新前備份 `mantingeats_20261201_163726.sql.gz`；`build --pull web`＋`up -d`；web 重啟次數 0、日誌無錯誤，HTTPS 登入頁 200、未登入進入報表導向登入，正式網站 `site.css` 含 `item-ranking-category`，確認新版生效。tag `v30`。
  - 2026-12-01 16:11（開店前；部署前確認未結帳訂單 0 張，只查筆數）更新至 `3b3f8dd`（v29 點餐右側清單排版，只改畫面）：更新前以新腳本備份 `mantingeats_20261201_161054.sql.gz`；依新程序 `build --pull web`＋`up -d`；web 重啟次數 0、日誌無錯誤，HTTPS 登入頁 200，正式網站 `site.css` 含 `cart-line-qty-value`，確認新版生效。tag `v29`。
  - 2026-12-01 15:41（開店前；部署前確認未結帳訂單 0 張，只查筆數）更新至 `d312de3`（v27 資安修復＋v28 .NET 10，無 Migration）：舊腳本備份 `mantingeats_20261201_153908.sql`；`git pull` 後以新腳本再備份 `mantingeats_20261201_153915.sql.gz`（權限 600、gzip 完整、12 張表）；`build --pull web`（約 2 分鐘）→ 以 root 一次性 `chown -R 1654:1654 /app/keys` → `up -d`。web 重啟次數 0、日誌無錯誤，容器 uid 1654、ASP.NET Core 10.0.15、時區 CST，金鑰仍為 10-06 建立的同一把（擁有者 1654）；HTTPS 登入頁 200，回應帶 CSP、HSTS `max-age=31536000`（先前正式環境未送出）、X-Frame-Options、Referrer-Policy、nosniff、Permissions-Policy。既有備份檔收緊為目錄 700、檔案 600。tag `v27`（`594caf0`）、`v28`（`d312de3`）。
  - 2026-12-01 15:07（非營業時段；部署前確認未結帳訂單 0 張，只查筆數）更新至 `b8a69b8`（v26 iPad 觸控優化第二批、點餐卡片連點加量，只改畫面）：更新前手動備份 `mantingeats_20261201_150639.sql`；web 重啟次數 0、日誌無錯誤，HTTPS 登入頁 200，正式網站 `site.css` 含 `tap-flash`、`site.js` 含 `data-href`，確認新版生效。tag `v26`。
  - 2026-12-01 14:41（非營業時段；部署前確認未結帳訂單 0 張，只查筆數）更新至 `d6a6a71`（v25 iPad 觸控優化第一批，只改畫面）：更新前手動備份 `mantingeats_20261201_144034.sql`；web 重啟次數 0、日誌無錯誤，HTTPS 登入頁 200，正式網站 `site.css` 含 `row-link`、版面含 `navbar-expand-lg`，確認新版生效。tag `v25`。
  - 2026-12-01 11:48（非營業時段；部署前確認未結帳訂單 0 張，只查筆數）更新至 `6657a5a`（v24 點餐以總份數顯示、日結補填外送，無 Migration）：更新前手動備份 `mantingeats_20261201_114759.sql`；web 重啟次數 0、日誌無錯誤，HTTPS 登入頁 200、未登入進入日結導向登入，容器內 dll 含 `DeliveryOnlyRecloseNote`，確認新版生效。tag `v24`。由電腦 TTM00202 以 `ssh mantingeats` 執行。
  - 2026-11-30 18:55（**營業中**，使用者要求部署；部署前確認未結帳訂單 0 張，只查筆數）更新至 v23（內用出完單回到訂單列表，無 Migration）：更新前手動備份 `mantingeats_20261130_185330.sql`；web 重啟次數 0、日誌無錯誤，HTTPS 登入頁 200、未登入進入訂單導向登入。tag `v23`。部署由電腦 TTM00202 執行（當天已透過 Vultr 網頁主控台將其公鑰加入主機 `authorized_keys`）。
  - 2026-10-13 01:28（**營業中**，使用者要求直接部署）更新至 `ce489b1`（v14 整批點餐／送出即出單、v15 取消與作廢、v16 外帶點完即結帳，皆無 Migration）：更新前手動備份 `mantingeats_20261013_012839.sql`；web 01:30 重啟，無錯誤、重啟次數 0，HTTPS 登入頁 200，未登入進入訂單導向登入；容器內 dll（01:29 建置）含 `AddItems`、`PrintDevice`、`PendingPrintCounts`，正式網站 `site.css` 含 `in-cart`，確認新版生效。部署由 Claude Code 透過 `.claude/settings.local.json`（不進版控）允許的 `ssh root@主機IP` 執行。
  - 2026-11-30 02:41（打烊後，使用者要求直接部署；未結帳訂單 0 張）更新至 v22（辣度 1～7，**含資料 Migration `ShiftSpiceLevelToOneBased`**）：更新前手動備份 `mantingeats_20261130_024108.sql`；Migration 套用成功，比對辣度各級筆數（只查筆數）0～6 共 286 筆完整平移為 1～7；web 重啟次數 0、無錯誤，HTTPS 登入頁 200。tag `v22`。
  - 2026-11-30 02:24（打烊後，使用者要求直接部署；部署前確認未結帳訂單 0 張，只查筆數）更新至 v18～v21（同一次部署，**含 Migration `AddDeliveryToDailyClosing`、`AddQuickNote`**）：更新前手動備份 `mantingeats_20261130_022413.sql`；兩個 Migration 套用成功，`QuickNotes` 建入 5 個共用選項，web 重啟次數 0、無錯誤，HTTPS 登入頁 200、未登入進入訂單與菜單導向登入，正式網站 `site.css` 含 `customize-panel`，確認新版生效。tag `v18`～`v21` 皆打在部署的 commit（v18 未單獨部署過）。部署由這台 Mac 執行（SSH 金鑰可用）；顧客聯尚待店內實體出單機確認。
  - 2026-10-25 00:20（**營業中**，使用者要求直接部署；部署前確認未結帳訂單 0 張，只查筆數）更新至 `3552e91`（v17 店長自行管理菜單分類，**含 Migration `AddMenuCategory`**）：更新前手動備份 `mantingeats_20261025_002041.sql`；啟動時套用 Migration 成功，`MenuCategories` 建立吃／喝／其他，品項分類對應正確（原 0→吃 23 項、1→喝 14 項，皆上架），web 重啟次數 0、無錯誤，HTTPS 登入頁 200、未登入進入菜單導向登入，正式網站 `site.css` 含 `inactive-section-arrow`，確認新版生效。
  - 2026-10-10 02:57（打烊後）更新至 `e9dec9c`（v12 支出營業日／flatpickr 日曆／列表每頁 10 筆＋v13 日結）：更新前手動備份 `mantingeats_20261010_025712.sql`；Migration `AddDailyClosing` 套用成功（`DailyClosings` 0 筆）；web 無錯誤、重啟次數 0，HTTPS 登入頁 200，未登入進入日結導向登入，`flatpickr.min.js` 200。
  - 2026-10-10 00:46（營業中，使用者要求）更新至 `d7708e2`（訂單列表只顯示今天營業日＋查詢 v11，無 Migration）：更新前手動備份 `mantingeats_20261010_004641.sql`；web 無錯誤、重啟次數 0，HTTPS 登入頁 200，未登入進入訂單導向登入；容器內 dll 含 `OrderSearchViewModel`，確認新版生效；使用者以 iPad 確認畫面無問題。
  - 2026-10-09 00:24（營業中，使用者要求）更新至 `9112149`（全站金額改為整數顯示，僅畫面）：更新前手動備份 `mantingeats_20261009_002433.sql`；web 無錯誤、重啟次數 0，HTTPS 登入頁 200；容器內 dll 含 `{0:F0}` 且已無 `"F2"` 字串，確認新版生效。
  - 2026-10-09 00:13（營業中，使用者要求）更新至 `92b718b`（停用 iPad 點兩下放大，僅 CSS）：更新前手動備份 `mantingeats_20261009_001301.sql`；web 無錯誤、重啟次數 0，HTTPS 登入頁 200，正式網站的 `site.css` 已含 `touch-action: manipulation`。
  - 2026-10-08 23:55（營業中，使用者要求）更新至 `ec3e844`（加料列整列可點選、放大 checkbox，僅畫面）：更新前手動備份 `mantingeats_20261008_235519.sql`；web 無錯誤、重啟次數 0，HTTPS 登入頁 200，正式網站的 `site.css` 已含新樣式。
  - 2026-10-08 23:40（**營業中**，使用者決定不等打烊）更新至 `617a4a9`（客製化品項可點多份 v10，無 Migration）：更新前手動備份 `mantingeats_20261008_234020.sql`；web 無錯誤、重啟次數 0，HTTPS 登入頁 200，未登入進入訂單導向登入；容器內 dll 含新屬性 `AddOnsTotal`，確認新版生效。
  - 2026-10-07 23:17 更新至 `af8ca3e`（營業日 06:00 切換 v9，無 Migration）：更新前手動備份 `mantingeats_20261007_231713.sql`；web 無錯誤、重啟次數 0，HTTPS 登入頁 200，未登入進入報表導向登入。（push 時 GitHub 曾連續回 `Internal Server Error` 約 10 分鐘，稍後重試即成功。）
  - 2026-10-07 02:24 更新至 `84295b8`（首頁卡片整張可點擊，僅畫面、無 Migration，未另行備份）：web 無錯誤、重啟次數 0，HTTPS 登入頁 200，新版 CSS 已生效。
  - 2026-10-07 02:18（打烊後）更新至 `0b56094`（結帳折扣 v8）：更新前手動備份 `mantingeats_20261007_021803.sql`；Migration `AddOrderDiscount` 套用成功，既有訂單折扣皆為 0；web 無錯誤、重啟次數 0，HTTPS 登入頁 200。
  - 2026-10-07 01:37（打烊後）更新至 `9e8e8f4`（帳號與權限管理 v7）：更新前手動備份 `mantingeats_20261007_013754.sql`；Migration `AddEmployeeActiveAndSecurityStamp` 套用成功，店長帳號為啟用且已補上戳記；web 無錯誤、重啟次數 0，HTTPS 登入頁 200，未登入進入帳號管理會導向登入。**店長已更換初始密碼**（以密碼雜湊與更新前備份比對確認不同；`.env` 中的初始密碼已失效，僅在資料庫無任何帳號時才會用到）。
  - 2026-10-07 01:12（打烊後）更新至 `4f0d91c`（MySQL 健康檢查）：更新前手動備份 `mantingeats_20261007_011226.sql`；db 以新設定重建並 Healthy，web 重建後無錯誤、重啟次數 0，HTTPS 登入頁 200。
  - SSH：Mac 的公鑰已於 2026-10-07 以 `ssh-copy-id` 加入 VPS 的 `root` 帳號，可用金鑰直接登入。**2026-10-10 起只允許金鑰登入**（另一台電腦需先加入公鑰）。**主機 IP 不寫在公開 repo**（見 Vultr 後台）。
- **備份（2026-10-06 設定完成）**：每日 **08:00**（台灣時間；店家營業晚餐與消夜，早上無人使用）由 root crontab 執行 `sh /opt/mantingeats/scripts/backup-db.sh >> /opt/mantingeats/backups/backup.log 2>&1`，保留 7 天。腳本在 repo 中無執行權限，故以 `sh` 呼叫；改時區後需 `systemctl restart cron` 才會依台灣時間排程。另開啟 **Vultr 自動備份**（整台主機快照，建議排在 08:00 之後），作為主機外的一層備份；異地備份（低 7）可延後。
- **維運手冊**：`docs/operations.md`（每週／每月檢查、更新程式、還原、一次性待辦）。第一次還原演練已於 2026-10-10 由使用者決定取消（指令曾於本機開發環境預演成功）。
- **上線前準備皆已完成**：登入與 iPad PassPRNT 出單實測、測試資料清除、輸入真實菜單（17 項、加料 6 項）。正式環境**勿執行 `import-menu-seed.sh`**（測試資料）。
- 程式碼不需修改：網域、密碼皆透過 `.env` 設定；PassPRNT 回呼網址以 `location.origin` 組成，自動使用正式網域。部署步驟見 2026-10-06「正式環境主機與網域選定」紀錄。

### 結帳收款與找零（2026-10-04 完成，iPad 實測通過）

- 規格 `docs/prd/v6.md`。結帳改為跳出視窗，須「收剛好」或輸入收款金額（快速金額：下一個整百／$500／$1000 中大於應收者）才能結帳；收款與找零**只在畫面計算，不存資料庫**。
- 2026-10-04 使用者以 iPad 實測結帳視窗，回報測試通過。

### 已結案：跳過 PassPRNT 確認視窗（不可行）

- 2026-10-05 使用者在點餐系統暫時加上主畫面 App 的 meta 設定實測：「加入主畫面」後雖全螢幕，但下滑仍見網址、登入狀態與 Safari 共用，**出單仍會跳 PassPRNT 確認視窗**。
- 同日第二次實測（加上 `manifest.webmanifest`（`display: standalone`）、刪除舊圖示後重新加入主畫面）：**仍跳確認視窗**；且伺服器未收到任何 `PrintResult` 回呼，研判 PassPRNT 印完開回 Safari（未登入而被導到登入頁），主畫面模式反而會讓出單結果無法回寫。
- 第三次（同一個主畫面圖示、排除印表機 E004 連線問題後）：主畫面 App 中出單**確實不會跳確認視窗**，但 PassPRNT 印完**一律開回 Safari**（iOS 無法讓其他 App 跳回主畫面網頁 App），主畫面 App 停在「正在開啟 PassPRNT」，需手動切回；出單結果只寫入 Safari 的登入狀態。
- **決議（2026-10-05，使用者選 A）：維持在 Safari 使用、每張單多按一次「打開」**，自動回到訂單頁並記錄出單結果。不採用主畫面 App（每張單需手動切回 App，且需改寫為伺服器端記錄＋輪詢）。實驗用的 meta 與 manifest 皆已移除；iPad 上的主畫面圖示已刪除。
- 若日後仍要省略，只剩：Star CloudPRNT（印表機需上網、需額外硬體並重寫出單流程）或自製 iOS App（需 Apple 開發者帳號，成本高）。

### Review 待辦（2026-09-29 全專案 review 後尚未處理）

- 低 2：`DailyNumber` 與 `TotalAmount` 併發競態——單店機率低，先觀察。
- 低 7：備份腳本（root 密碼在指令列、未壓縮、未異地備份）——確定雲端主機／資料庫形式後再處理。
- 低 8：README 與正式部署清單——維運手冊已建立（`docs/operations.md`，2026-10-08）；首次部署步驟仍在 2026-10-06 紀錄中，README 待整理。
- 隱私權政策聯絡電話、信箱仍為佔位文字（`Views/Home/Privacy.cshtml` 頂端常數）。
- ~~帳號管理~~：2026-10-07 已完成（v7）並部署，店長已更換初始密碼，見下方紀錄。

### 環境備註

- 新電腦：`git clone` → `docker compose up -d --build` → `sh scripts/dev-data/import-menu-seed.sh`（匯入測試菜單）。開發帳號 admin / 123。
- 本機若只有舊版 .NET SDK（Mac 那台為 7.0），可用 Docker 執行建置與測試：`docker run --rm -v "$PWD":/src -w /src mcr.microsoft.com/dotnet/sdk:10.0 dotnet test tests/ManTingEats.Tests`
- 開發用 `docker-compose.yml` 未保存 DataProtection 金鑰（正式環境 `docker-compose.prod.yml` 有掛 volume）：每次重建 web 容器，已登入的瀏覽器會被登出，舊頁面送出表單會出現 Anti-Forgery 驗證失敗（400），重新整理／重新登入即可。
- 2026-10-07 起 db 有健康檢查、web 會等 db 就緒才啟動，不再需要手動 `docker compose restart web`。
- 若本機已裝 MySQL 佔用 3306（Mac 那台即是），需先到「系統設定 → MySQL」停用，否則 db 容器無法啟動。
- GitHub repo 為**公開**，不得 commit 真實資料或機密。

---

### [2026-12-08] 已出單品項可移除（v43.4）

**變更內容**

- `OrderController.RemoveItem`：已出單品項也可移除，但訂單至少要留一道已出單品項（最後一道擋下並提示「最後一道不能移除，整張不要請作廢」）；移除已出單品項時記錄資訊日誌（操作者、單號、品項、份數、小計）。
- `Views/Order/Details.cshtml`：未結帳訂單每個品項都顯示「移除」；已出單品項的確認訊息為「點錯了？確認廚房還沒做再移除」；頁面「？說明」改為點錯直接移除。
- `docs/prd/v43.md` 新增第 9 節（取代 6.1 的「已出單不能移除」）。

**決策原因**

- 2026-12-07 店內出單後點錯菜，其他人不知道要用「給折扣」退品；小攤的出單只是給廚房參考，使用者決定改回可直接移除。
- 保留至少一道已出單品項，才不會移光後變回「未成立」被取消刪除（稽核第 1 項），不需 Migration。
- 已知風險：可先收原價再移除品項，系統不主動提醒，只能從日誌查；使用者知悉。

**驗證結果**

- `dotnet test tests/ManTingEats.Tests` 372 項全數通過。
- 尚未部署、本機瀏覽器實測待做。

---

### [2026-12-07] 營業日欄位、單號唯一限制、訂單並行控制、舊單顯示日期（v43.3）

**變更內容**

- Migration `AddOrderBusinessDateAndVersion`：`Orders` 新增 `BusinessDate`（date）與 `Version`（int）；既有資料以 `DATE(CreatedAt + 2 小時)` 回填營業日；既有同營業日重複單號先改號（保留 Id 最小的一張）；建唯一索引 `(BusinessDate, DailyNumber)`。
- 開單取號改用營業日，撞號最多重試 3 次，仍失敗提示「開單失敗，請再按一次」；`Find` 以營業日判斷今天。
- `AppDbContext` 存檔時自動遞增 `Order.Version`。結帳、作廢、取消未出單品項、移除品項遇並行衝突擋下並提示「訂單剛被其他裝置修改，請重新整理後再操作。」；改通路回 409；加點與出單標記自動重試一次。
- 舊單單號顯示 `#N（MM/dd）`：訂單頁標題與未結帳列表；依單號找到舊單時以 Warning 提示日期。出單與顧客聯不印日期。
- 新增 `scripts/check-duplicate-daily-numbers.sql`（部署前唯讀查詢重複單號）。
- Migration 的 Down 只移除欄位與索引，不會還原已改號的 DailyNumber。
- `docs/prd/v43.md` 新增第 8 節。

**決策原因**

- 版本號用整數而非 MySQL 自動版本：SQLite 測試無法模擬，整數兩邊都能測。
- 加點與出單標記改為自動重試一次（調整 PRD 8.4 原設計）：「本次點餐」清單只存在畫面上，伺服器無法保留，自動重試對店員最順；使用者核准。
- 部署前查詢輸出即改號紀錄，不另寫 Migration 日誌。

**驗證結果**

- `dotnet test tests/ManTingEats.Tests` 371 項全數通過。
- 尚未部署；本機瀏覽器實測待做。
- 部署步驟：備份資料庫 → 跑 `scripts/check-duplicate-daily-numbers.sql`（重複單號會被 Migration 自動改號，輸出存為紀錄）→ 部署 → 抽查營業日回填。
- 本機開發注意：Docker 資料庫 `ManTingEatsDb_ProdCopy` 已套用 v43.3 Migration，合併前用 v43.2 程式重建本機 Docker 會無法開單。

### [2026-12-07] 稽核低風險項目修正（v43.2）

**變更內容**

- `OrderController.Checkout`：結帳前以 `ComputeTotal` 重算，與 `TotalAmount` 不一致就擋下並記 `LogWarning`。
- `OrderController.AddItems`：重算後總額超過 `OrderLimits.MaxOrderTotal`（$100,000）擋下、不存檔；`OrderLimits` 新增此常數並修正 `MaxQuantity` 註解（單行上限不足以保證不超出 `decimal(10,2)`）。
- `StaffMealController.Create`：同品項合併份數改用 `long` 加總，極大值顯示份數提示；類別註解更新為 v42 之後的成本與刪除方式。
- `ReportViewModel.ShareText`：大於 0 但一位小數捨成 0 時顯示「<0.1%」。
- `OrderController.Find`：今天營業日的單優先（同號未結帳優先），今天沒有才找前幾天遺留的未結帳單；`docs/prd/v35.md` 註記。
- 測試：新增 2 項（總額不一致擋結帳、超過總額上限擋加點），改寫 `Find` 測試，既有測試各加 1 組資料（員工餐 `int.MaxValue` 兩行、占比 0.04%），共 349 項通過。
- `docs/prd/v43.md` 新增第 7 節。

**決策原因**

- 總額上限取 $100,000：與結帳收款上限 `CashPayment.MaxReceivedAmount` 相同，超過的單本來就無法收款；`OrderLimits` 不引用 `Services` 以免 Models 反向依賴，改寫成相同數字並在註解註明。
- 結帳重算目前沒有可重現不一致的路徑，屬防禦性檢查；寧可擋下也不照錯的金額收錢。
- `Find` 單號找單：原 v35 刻意讓未結帳優先（既有測試 `Find_PrefersOpenOrderThenToday`），今天已結帳的 #3 會被帶到前幾天遺留的 #3；使用者決定改為今天營業日優先，測試改名 `Find_PrefersTodayThenOldOpenOrder` 並補兩種情境。

**驗證結果**

- `dotnet build` 0 錯誤；`dotnet test tests/ManTingEats.Tests` 349 項全數通過。
- 尚未部署。

### [2026-12-07] 金流稽核修正：已出單品項不能移除、結帳比對畫面原價（v43.1）

**變更內容**

- `OrderController.RemoveItem`：已出單（`IsPrinted`）品項擋下，提示退品用結帳「給折扣」、整張不要則作廢。
- `OrderController.Checkout`：新增選填參數 `expectedTotal`，與 `order.TotalAmount` 不同就擋下（未帶時不檢查）。
- `Views/Order/Details.cshtml`：明細表只對待出單品項顯示「移除」；結帳表單加 hidden `expectedTotal`；頁面「？說明」加一行移除與作廢的差別。
- 測試新增 5 項（已出單品項移除被擋、移除後無法取消整張、原價一致可結帳、原價變動擋下、舊折扣對新總額擋下），共 346 項通過。
- `docs/prd/v43.md` 新增第 6 節。

**決策原因**

- 全面稽核發現：已出單品項可移除，移光後「取消」會直接刪除整張單，只收現金的店等於可讓已收錢的單消失。使用者選 A：已出單不可移除（B 案「店長限定＋填原因移除」未採用）。另評估業界單品作廢（Toast、Square：已送廚房品項標作廢、留原因與操作者、報表可查），需 Migration；使用者決定先用現有結帳「給折扣」處理退品（同 Square 招待），缺點是品項排行仍算賣出、一張單只有一筆折扣，退品變多或請員工時再做單品作廢。
- 結帳原本只驗「折扣後金額小於目前原價」，畫面過期時新加的品項會被當成折扣吃掉；比對畫面原價是最小改動。`expectedTotal` 設為選填，部署當下已開著的舊頁面仍可結帳。
- 稽核其他項目風險較低或需 Migration，列入待辦由使用者決定。

**驗證結果**

- `dotnet build` 0 錯誤；`dotnet test tests/ManTingEats.Tests` 346 項全數通過。
- 尚未在瀏覽器實測、尚未部署。

### [2026-12-06] 未結帳訂單切換內用／外帶、指定桌號開單簡化（v43）

**變更內容**

- `OrderController.ChangeChannel`（POST＋防偽驗證）：參數為目標通路；只限未結帳（否則 409 附訊息），改外帶時清空桌號，同通路不動作；成功回 204；伺服器日誌記錄操作者與改前改後。
- `Views/Order/Details.cshtml`：標題列通路標籤旁「改外帶／改內用」按鈕（只在未結帳顯示），以 fetch 背景送出（`redirect: 'manual'` 只認 204，同 v40 菜單排序），成功後原地更新標籤、按鈕與桌號；失敗在標題下顯示錯誤。頁面「？說明」加一行。
- `Views/Order/Create.cshtml`：拿掉通路下拉選單（hidden `Channel=DineIn`），標題「指定桌號開單（內用）」，桌號必填（`required`＋中文訊息）、自動聚焦，按鈕「開單」。
- `wwwroot/css/site.css`：`.order-header .channel-switch` 最小高度 44px。
- 測試新增 6 項（未結帳切換保留品項、改外帶清空桌號、同通路不變、已結帳／作廢 409、不合法通路 400、找不到 404），共 341 項通過。
- 手機點餐草案 `docs/prd/v43.md` 改為 `v44.md`，`v41.md` 與本檔引用同步更新。

**決策原因**

- 業界（Square、iCHEF）都能在未結帳的單上直接改用餐方式或換桌；原本只能取消或作廢重開，作廢還會留紀錄、跳號。
- 只限未結帳、不補印：使用者決定；結帳後營收已依通路入帳。
- 用 fetch 不用表單：「本次點餐」清單只存在畫面上，重新載入會消失；表單送出也會觸發離開提醒。
- 送目標通路而非切換：兩台裝置同時按不會互相抵銷。
- 不跳確認：按錯再按一次即可改回，少一步。
- 未結帳列表不放按鈕：使用者決定（iPad 直放時一列擠進五樣東西、易誤觸）。
- 「本次更新」通知（`_WhatsNew`）自 v36 後未再使用，本次未更新。

**驗證結果**

- 本機 .NET SDK 為 7.0，以 Docker `mcr.microsoft.com/dotnet/sdk:10.0` 建置與測試：341 項全數通過。
- 本機 `docker compose up -d --build` 後以 HTTP 實測：建立內用桌號 A9 的單 → 改外帶回 204、標籤變外帶、桌號清空、按鈕變「改內用」；不帶防偽 token 回 400。使用者以瀏覽器檢視訂單頁與指定桌號開單頁，確認沒問題。
- 尚未部署、尚未在 iPad 實機確認（指定桌號頁 iPad Safari 是否會因 autofocus 自動跳出鍵盤不確定）。

### [2026-12-04] 頁面說明補齊（v42.2）

**變更內容**

- 加「？說明」（`_PageHelpToggle`＋`_PageHelp`）：菜單管理（分頁、分類切換與搜尋、拖曳排序、編號、下架不刪除、備註選項範圍）、營收報表（日期、店內營收、外送、總營業額與淨利公式、品項表欄位、員工餐成本）、支出記錄（營業日、日期查詢、分類小計、員工餐提醒）、訂單查詢（預設今天、日期最晚到今天、狀態篩選）、訂位記錄（預設今天以後、姓名搜尋、可訂時段 17:30～01:00）。
- `.github/DEVELOPMENT.md` 7.2 節：文件對照表加「頁面說明」一列，並新增規則——有說明的頁面功能改了要在同一個 commit 更新說明；新頁面有不直覺的操作或規則才加，單純新增／編輯表單不加。
- 只改畫面文字，無程式邏輯與 Migration；測試 335 項通過。

**決策原因**

- v40～v42 做完才發現說明沒跟上，改成開發規範避免再漏。
- 不是每頁都加：畫面已清楚的頁面加了說明反而讓店員習慣略過。
- 營收報表兩種「店內」金額算法不同（卡片為實收含加料扣折扣、品項表金額為原價不含加料），寫進說明避免對帳時誤解。

### [2026-12-04] 日結頁刪除員工餐（v42.1）

**變更內容**

- `StaffMealController.Delete(id, returnDate)`：帶 `returnDate` 時刪完導回該日日結頁，否則照舊回員工餐頁。
- 日結頁員工餐區塊每列加「刪除」按鈕：位於 SaveCosts 表單內，表單不能巢狀，改用 `formaction` 送到 Delete、`formnovalidate` 避免其他列金額檢查擋住，`confirm` 確認。
- 頁面「？說明」：點餐首頁補 v40 出單後大字單號與暫停開單、日結頁補 v42 員工餐成本與刪除、員工餐頁新增說明（`_PageHelpToggle`＋`_PageHelp`）。
- 測試：`Delete_FromDailyClosing_ReturnsToThatDaysClosingPage`。共 335 項。

**決策原因**

- 員工餐頁只列今天，前幾天送錯的沒有入口；日結頁可選任何營業日，且成本也在這裡填，刪除放同一處。
- 小修補不另開版號，避免手機點餐草案再改編號。

### [2026-12-04] 員工餐成本改在日結填、只記錄不算支出（v42）

**變更內容**

- `StaffMeal` 新增 `Cost`／`CostFilledAt`／`CostFilledByEmployeeId`，移除 `ExpenseId`；移除 `ExpenseCategory.StaffMeal`、`ExpenseController.FillStaffMealCost` 與分類限制、`StaffMealNote.Build`。Migration `StaffMealCostOnRecord`：EF 產生的 ExpenseId→CostFilledByEmployeeId 改名改為明確刪除再新增。
- `StaffMealController.SaveCosts(businessDate, costs)`（店長）：只更新該營業日、空白不變動、整批驗證金額，導回該日日結頁；Delete 改為一般刪除（已填也可刪）。
- 日結頁員工餐區塊（`DailyClosingViewModel.StaffMeals`、`PendingStaffMealCount`），獨立表單，不在日結快照內。
- 支出頁 `PendingStaffMealDates` 提醒條；報表 `StaffMealCostTotal`、`FirstPendingStaffMealDate`。
- 測試：SaveCosts（範圍、空白、整批退回、記錄填寫者、權限）、日結支出不含員工餐、報表成本合計不入淨利、支出頁待填日期。共 334 項。`docs/prd/v42.md`。

**決策原因**

- 員工餐成本沒有付現金：算成支出會讓日結應有現金變少、出現假溢收；也會與食材採購重複扣淨利。使用者決定只記錄供參考。
- 成本與日結快照分開，補填不必重新日結；提醒集中導向日結頁，填寫入口只有一個。

### [2026-12-04] 員工餐、header 選單加大（v41）

**變更內容**

- 資料：`StaffMeal`（營業日、送出者、`ExpenseId` 可空，支出刪除時 SET NULL）、`StaffMealItem`（品項、當時品名、份數）；`ExpenseCategory.StaffMeal`（加在最後，顯示「員工餐」）；Migration `AddStaffMeal`。
- `StaffMealController`（`[Authorize]`）：`Index`（上架品項依菜單順序＋今天的員工餐）、`Create`（同品項合併份數；每筆 ≤20 種、單品 ≤20 份，`StaffMealLimits`；下架／不存在整筆擋下）、`Delete`（店長、限未填成本）。
- `ExpenseController.FillStaffMealCost`：金額規則同一般支出；交易內新增支出後以「ExpenseId 仍為空」條件更新搶占，兩台同時填只留一筆；備註 `StaffMealNote.Build`（依 Id 排序、200 字截斷加「…」）。手動新增支出不能選員工餐，編輯只有原本是員工餐才可維持。支出頁上方「員工餐待填成本」不受查詢條件影響。
- 報表：`MenuItemSales.StaffMealQuantity`，`TotalQuantity` 含員工餐、`IsUnsold` 只看店內＋外送；只有員工餐的已下架品項也列出；`PendingStaffMealCount` 提醒未填成本。
- header：`.nav-link` 48px 高、最窄 64px、間距 4px、17px 字；active 改淡橘底；992～1279px 品牌只留圖示且左右留白 .75rem（1024px 寬實測需 991px）；帳號管理、登出收進使用者名稱下拉（`dropdown-menu-end`）；收合選單每項 52px。
- 測試：新增 `StaffMealControllerTests`，`ExpenseControllerTests`、`ReportControllerTests` 補員工餐測試。共 338 項。`docs/prd/v41.md`、`docs/superpowers/plans/2026-12-04-staff-meal-header.md`。

**決策原因**

- 使用者決定：不出單、成本由老闆逐筆事後填、所有人可點、報表另開員工餐欄（叫貨看總消耗）。成本未填前不建立支出，支出與淨利不受半成品資料影響。
- 員工餐份數不算「賣出」：未售出用來判斷是否下架，員工吃不代表客人買。
- header 原本選項間沒有間隔、最窄 48px；把不常用的帳號管理、登出收進下拉，寬度讓給營業用選項。

### [2026-12-04] 查詢自動送出與表單檢查、菜單拖曳排序、內用出單後防誤觸開單（v40）

**變更內容**

- 查詢與檢查：新增 `QueryDates`（日期範圍 2026-01-01～一年後、`Clamp`／`Normalize` 對調起訖、`Defined` 過濾未定義列舉）、`BusinessHours`（訂位 17:30～01:00）、`TextInput.Clean`（去空白、空白存 null）；共用 `_DateRangeFilter`（flatpickr range 模式，選完第二天自動送出）與 `_DateQuickRanges`；`site.js` 支援 `data-auto-submit`、`data-date-range` 與日期 min／max；Expense／Order 指令加 `EnumDataType`。訂單查詢日曆上限為今天營業日（`DateRangeFilter.Max`）。
- 取消訂單：`Details.cshtml` 取消表單加 `data-discards-cart`，離開提醒的 submit 監聽略過它。
- 菜單排序：`MenuItem.SortOrder`＋Migration `AddMenuItemSortOrder`；`MenuController.ReorderItems`／`ReorderCategories` 取代上移下移（`MoveCategory`），共用 `ApplyDraggedOrder`：ids 必須剛好是目前啟用中的那些，否則回 409；停用者留原位、整批重編 0..n；成功回 204。前端 SortableJS（`forceFallback`）＋把手 `.drag-handle`（整列點擊略過把手），只認 204，其餘還原並提示。品項篩選拿掉「全部」。新增／換分類排到分類最後；點餐頁、日結外送品項依 `SortOrder, Name` 排。
- 防誤觸：`MarkPrinted` 內用出完單改帶 `TempData["PrintedOrderNumber"]`（移除一般成功訊息），點餐頁顯示 `.printed-banner` 並以 `disabled` 輸出一鍵開單、1.5 秒後恢復。
- `Caddyfile`：全域 `trusted_proxies`（Cloudflare IP 範圍，2026-12-03 取得）＋`client_ip_headers CF-Connecting-IP`，`reverse_proxy` 以 `{client_ip}` 送 `X-Forwarded-For`。
- 測試：新增 `InputValidationTests`；`MenuControllerTests` 以拖曳排序測試取代上移下移；`OrderControllerTests` 補內用出單標記測試。共 317 項。`docs/prd/v40.md`；手機點餐草案改編號為 `docs/prd/v41.md`。

**決策原因**

- 一般 POS 查詢多為選完即查；起訖日用同一日曆，避免改一端就重新載入兩次。
- 拖曳在 iPad Safari 需觸控支援，內建 HTML5 拖曳不可靠，改用 SortableJS；只在把手上拖，避免與整列點擊、捲動衝突。只送啟用中的 ids 並驗證，頁面過期時不依舊畫面亂排。
- 多開單沒有程式路徑會自動建單，研判為回到點餐頁時誤觸最上方大按鈕；以短暫停用處理，不改內用出單回列表的流程（v23）。
- Cloudflare 尚為灰雲，先放 Caddy 設定不影響現況，切橘雲時只需改 DNS、憑證與防火牆。

### [2026-12-03] 日結外送品項分類收闔、報表合併外送份數、出單不印 emoji（v39）

**變更內容**

- 日結 `Views/DailyClosing/Index.cshtml`：外送品項份數改為每個分類一個 `<details>`，標題顯示已填項數（JS 即時更新），有值的分類自動展開；樣式在 `site.css`（`.delivery-category`）。
- 報表：`MenuItemSales` 加 `DeliveryQuantity`、`TotalQuantity`（`IsUnsold` 改看合計），`CategorySales` 同步加小計；`ReportController` 取每日最後一次日結的外送份數併入分類排行、份數排序用合計、只有外送賣出的已下架品項也列出；移除 `DeliveryItemSales` 與報表下方外送表。
- 出單：`OrderTicket.StripEmoji`（依 Unicode 區段去掉 emoji 與 ZWJ／FE0F 等連接字元），`_Ticket.cshtml` 套用於品名、加料名、備註。
- 測試：`ReportControllerTests` 改寫外送份數測試並新增合計排序測試、`OrderTicketTests` 新增 `StripEmoji` 測試。`docs/prd/v39.md`。

**決策原因**

- 店長看報表叫貨，需要店內＋外送的總份數；外送沒有單價，金額與占比維持只算店內，對帳關係不變。
- 系統沒有菜單異動紀錄，品名變動是比對主機上的資料庫備份查出來的（12/01 17:33～12/02 08:00 間 15 項拿掉 emoji，其中 5 項改了字）。品名保留 emoji 方便點餐辨識，熱感紙印 emoji 會變灰點，因此只在出單時去掉。

### [2026-12-02] 頁面過期不再顯示空白 400（v38）

**變更內容**

- `Services/AntiforgeryFailureFilter`（全域 `IAlwaysRunResultFilter`）：結果為 `IAntiforgeryValidationFailedResult` 時，`/Account/Login` 改導回同網址 GET 並寫入 TempData 提示（需手動 `tempData.Save()`：授權篩選器擋下時負責儲存 TempData 的資源篩選器尚未執行），其他路徑改顯示 `Views/Shared/PageExpired.cshtml`（400）。`AntiforgeryFailureFilterTests`。`docs/prd/v38.md`。

**決策原因**

- 實際案例：舊登入頁（瀏覽器還原或書籤）的 token 與已消失的防偽 Cookie 對不上而 400，使用者以為系統壞掉。只改失敗後的呈現、不放寬驗證；登入頁直接給新頁面最省事，其他表單因無 Referer（no-referrer）無法自動返回，改用說明頁。
- 注意：預設 HtmlEncoder 會把中文轉成 `&#x...;`，用 grep 檢查頁面中文會找不到，需先解碼。

### [2026-12-02] 不被搜尋引擎收錄、資安強化、密碼 4～12 碼（v37）

**變更內容**

- `SecurityHeaders`：新增 `RobotsTag`（`noindex, nofollow`）、`Cross-Origin-Opener-Policy`、`Cross-Origin-Resource-Policy`（皆 same-origin）。
- `Program.cs`：`cookieSecurePolicy`（非 Development 為 `Always`），套用到登入 Cookie 與 `AddAntiforgery`。
- `AccountLimits` 密碼 4～12（原 8～100）；員工三個密碼頁加長度提示；新增 `PasswordPolicyTests`，`AccountPermissionTests` 改用 3 碼測短密碼。`docs/prd/v37.md`。

**決策原因**

- 使用者發現 Google 搜得到系統。noindex 標頭而非 robots.txt Disallow：禁止爬取會讓已收錄網址無法被移除。
- 使用者要求一併做其他資安強化：程式端補 Cookie Secure 與跨來源隔離。密碼長度為使用者明確決定。

### [2026-12-02] 選單「點餐」「訂單查詢」分開、隱藏伺服器標頭（v36）

**變更內容**

- `_Layout.cshtml`：選單「訂單」改「點餐」、新增「訂單查詢」（`Order/Search`），以 action 區分反白（`isOrderSearch`）。`Order/Index` 標題改「點餐」、移除右上角查詢按鈕；Search 返回鍵、今日概況按鈕、頁面說明、改版通知（版本鍵 `v36`）同步改用語。
- `Program.cs`：`ConfigureKestrel(o => o.AddServerHeader = false)`；`Caddyfile`：`header { -Server -Via defer }`（以 caddy:2 `caddy validate` 驗證）。`docs/prd/v36.md`。

**決策原因**

- 使用者認為點餐與看所有訂單應分開：v35 已拆頁但入口藏在按鈕，改為選單兩項、名稱直接說明用途。
- 不對外透露伺服器軟體，減少針對特定版本的掃描線索；`defer` 確保 Caddy 在回應送出前才移除，涵蓋代理加上的 `Via`。

### [2026-12-02] 點餐結帳流程優化、今日概況、外送品項份數、支出小計（v35）

**變更內容**（詳見 `docs/prd/v35.md`）

- 登入與標誌導向 `Order/Index`；`HomeController.Index` 改今日概況（`TodayOverviewViewModel`，店長限定，員工轉訂單、未登入轉登入），含今日訂位（營業日當地時間 06:00～隔天 06:00）。選單移除首頁、今日概況排第一、帳號管理移右側。
- `OrderController`：`Index` 只回未結帳（`OrderIndexViewModel`），帶查詢條件轉 `Search`；新增 `Search`（原今天最新 10 筆＋查詢）、`Find`（單號找單）、`StartCheckout`（設 AutoCheckout 後導向訂單頁）。
- 結帳視窗 `modal-dialog-scrollable modal-lg`，表單包住 body 與 footer（`.checkout-form` 維持 flex 版面），按鈕在 footer。
- `MenuItem.Code`（唯一、可空）、`ValidateUniqueCodeAsync`；點餐頁 `#codeEntryForm`（解析「編號[*x 空白]份數」，沿用卡片點擊流程），離開確認排除此表單；`leaveConfirmed` 避免 confirm 後再跳 beforeunload。
- `ViewComponents/PendingPrintAlertViewComponent`（Layout 呼叫，排除正在看的訂單）；`_WhatsNew`（版本鍵 `v35`、localStorage `whatsNew.seen`）；`_PageHelp`／`_PageHelpToggle`。
- `DailyClosingDeliveryItem` 實體與 `CloseDayCommand.DeliveryItems`；`IsDeliveryOnlyReclose` 納入品項份數比對；`ReportViewModel.DeliveryItemSales`。
- `ExpenseSearchViewModel.CategoryTotals`（只套日期條件，記憶體分組）。
- 文件：`copilot-instructions.md` 改名 `DEVELOPMENT.md`，新增 1.1 產品最高原則、4.4 加 `ViewComponents/`、第 10 節技術棧更新；`CLAUDE.md` 加產品最高原則。

**決策原因**

- 依產品最高原則減少營業中的點擊與找尋：營業中只用訂單頁、找單與結帳各省一步、編號輸入取代切分類找品項（一開始討論的方案 A）。
- 閒置自動跳回訂單頁不採用：本次點餐清單只在瀏覽器，跳頁會遺失；改為登入直達與標誌返回。
- 下方清單「未結帳排前面」試做後還原（上方已有未結帳區塊，重複顯示），改為加強未結帳區塊樣式。
- 頁面說明採可收合「？說明」而非常駐文字（常駐會被略過且佔 iPad 空間）；改版通知解決店長不知道哪裡變了的問題。
- 外送品項份數採日結頁分平台填（使用者選擇），外送無單價故只列份數、不併入店內品項排行。

### [2026-12-01] 網站圖示（v34）

**變更內容**

- `wwwroot/favicon.svg`（64×64 viewBox，橘底圓角＋白色碗筷）、`favicon.ico`（16／32／48px PNG 內嵌）、`apple-touch-icon.png`（180×180 直角）。點陣圖以 Chrome headless 從 SVG 轉出、ico 以 node 組裝（一次性，未加入 repo 腳本）。
- `_Layout.cshtml`：`<link rel="icon">`（ico、svg）與 `apple-touch-icon`，皆 `asp-append-version`。`docs/prd/v34.md`。

**決策原因**

- 原本是 ASP.NET 範本預設圖示。使用者從碗筷／🐶🐱／貓臉三案選碗筷：16px 下仍清楚、一看就是餐飲；🐶🐱 縮小後無法辨識且各平台表情符號不同。iPad Safari 主畫面不讀 SVG，另備 PNG。

### [2026-12-01] 菜單管理品項列表：分類篩選、搜尋、精簡欄位（v33）

**變更內容**

- `Menu/Index.cshtml`：品項分頁上方加分類篩選按鈕（`.menu-filter-chip`，含上架品項數）與搜尋框（`#menuItemSearch`）；列加 `data-category`／`data-name`，前端切換 `hidden`，下架區一併套用；`sessionStorage` `menu.itemCategory` 記住分類。`ItemTable` 加 `showStatus`（上架區 false），移除客製化欄、標籤移到品名下（`.menu-item-tags`）。
- `site.css`：篩選按鈕、搜尋框、品名下標籤樣式。`docs/prd/v33.md`。

**決策原因**

- 使用者反映品項多時要下拉很久。採分類篩選＋搜尋（使用者選 a＋c）而非依分類摺疊：營業中臨時下架時，點分類或打字最快找到；摺疊適合整份瀏覽，但找特定品項還要先猜分類。搜尋不分分類，因為店員不一定記得品項分在哪類。

### [2026-12-01] 選單順序、客製化面板區分份數與辣度、加料收合（v32）

**變更內容**

- `_Layout.cshtml`：「訂位記錄」移到選單最後（店長限定區塊之外，員工仍看得到）。
- `Details.cshtml` 客製化面板：辣度移到最上方，標題「🌶️ 辣度（1 不辣 → 7 最辣）」、按鈕 `btn-outline-danger`；份數移到 `.offcanvas-sticky-footer`（小計與加入清單之間，加「份」）；加料改為 `#addOnsToggle` 收合列＋`#addOnsList`（預設 `hidden`），`setAddOnsExpanded`／`refreshAddOnsSummary`（隨小計重算更新摘要），開新品項時收合。
- `site.css`：辣度選中紅底、份數區、加料收合列樣式。`docs/prd/v32.md`。

**決策原因**

- 使用者反映常把辣度看成份數：以顏色（紅）、圖示與刻度說明區隔辣度，並把份數移到「加入清單」旁。份數原先試放在捲動區最下方，實測加料多時被擠出畫面，改放固定底部列。加料多數品項用不到，採預設收合並顯示已選摘要（使用者選 a）。

**驗證結果**

- 本機 Chrome：選單順序正確；面板辣度紅色、份數在底部列且完整顯示（−／+ 48×56、加入清單 137×56），份數 3＋辣度 5 加入清單正確；加料預設收合「未選」，展開勾選玉米 x2、炒蛋 x1 後收起摘要正確、小計 $130、清單第二行顯示加料，重開品項回到收合；收合時面板內容 507px（展開 814px）。測試訂單 id 241、242 已刪除。

---

### [2026-12-01] 營收報表品項排行可摺疊（v31）

**變更內容**

- `Views/Report/Index.cshtml`：每個分類一個 `tbody.item-ranking-group`；分類名稱改為 `.item-ranking-toggle` 按鈕（`aria-expanded`、▸／▾、項數）；品項列 `.item-ranking-item` 預設 `hidden`；表頭「全部展開／全部收合」；頁內腳本整列點擊切換，展開中的分類名稱存 `sessionStorage`（`report.expandedCategories`，存取失敗時不記住）。
- `site.css`：分類列可點樣式、按鈕 44px。`ReportViewModel.ShareText`：四捨五入到一位小數已達 1% 時顯示整數。`docs/prd/v31.md`。

**決策原因**

- 使用者反映銷售排行太長，要可摺疊；採預設收合、點分類列展開、全部展開／收合、記住展開狀態（只限同一分頁）。加料排行項目少不摺疊。

**驗證結果**

- `dotnet test` 266 項通過（新增占比 0.96% → 1% 案例）。
- 本機 Chrome：預設 6 個分類列、38 項全部隱藏；點冷麵列的金額欄展開 8 項、其他維持收合；切換份數排序重新載入後冷麵仍展開；全部展開 38 項、全部收合 0 項；分類列 53px（按鈕 44px）；主控台無錯誤。

---

### [2026-12-01] 營收報表：品項排行依分類、排序切換、未售出、占比、上個月（v30）

**變更內容**

- `ReportController.Index` 新增 `sort`、`addOnSort`（`ItemSort`：金額／份數 × 高→低／低→高）；品項改依 ID 加總；`ItemRankingByCategory` 依分類 `SortOrder` 分段，含期間內有賣出的品項（含已下架）＋未售出的上架品項；共用 `Sort<T>`（同值依名稱）。
- `ReportViewModel`：`CategorySales`、`MenuItemSales.IsUnsold`、`ItemSalesTotal`／`AddOnSalesTotal`、`ShareOf`／`AddOnShareOf`、`ShareText`（未滿 1% 一位小數）。平面 `ItemRanking` 保留供對帳。
- `Views/Report/Index.cshtml`：「上個月」快捷按鈕；品項排行分類列（底色、小計）、排序按鈕、占比欄、未售出標籤；加料排行排序按鈕與占比欄（兩組排序互相保留）。`docs/prd/v30.md`。

**決策原因**

- 使用者要求品項排行能分類，選 (a) 依分類分段，並一併做先前規劃的排序切換、未售出、占比；加料排行比照；占比未滿 1% 顯示一位小數；篩選加上個月。分類取品項目前分類（歷史訂單未存當時分類，不追溯）。

**驗證結果**

- `dotnet test` 265 項通過（新增 13 項：分類分段與小計、未售出、四種排序、占比、占比文字、加料排序與占比）。
- 本機 Chrome（正式資料去識別化複本，11 月）：上個月 = 11/1～11/30；6 個分類依菜單順序，各段金額合計 $62,340 = 品項銷售總額；份數排序後飲料段為味噌湯 48 → 鹹檸七 19 → …，區間保留；未售出「沖繩（黑）」灰字標示；小占比顯示 0.1%～0.9%、不再有 0%；加料切「份數 低→高」為小黃瓜 3 → … → 螺肉 13，品項排序同時保留。

---

### [2026-12-01] 點餐右側清單排版（v29）

**變更內容**

- `Details.cshtml` 的 `renderCart`：每列改為 `.cart-line-name`＋`.cart-line-meta` 兩行；備註入口改 `.cart-line-note-toggle` 文字連結（有備註時顯示內容）；份數改 `.cart-line-qty`／`.cart-line-qty-value`；✕ 改淡灰 `btn cart-line-remove`。
- `site.css`：移除 `.cart-line-header`，新增兩行結構、相連份數組、小計固定寬度等寬數字、✕ 按下轉紅。`docs/prd/v29.md`。

**決策原因**

- 使用者反映清單排版不整齊：備註位置隨品名長短跳動、備註按鈕搶眼、份數三格分開、紅框 ✕ 過重。採固定兩行與右側欄位對齊；同時有辣度、加料、備註時第二行換行而不截斷，避免漏看備註。

**驗證結果**

- 本機 Chrome：四列份數組與小計座標一致；備註展開、快選、自由輸入、收合後顯示內容，改份數重繪後備註保留；＋／−、− 到 0 移除整列、✕ 移除皆正常；加料資訊顯示在第二行；送出後資料庫品項備註（位元組比對一致）、辣度、加料皆正確。手機寬度因 v27 防嵌入標頭無法以 iframe 模擬，待實機確認。

---

### [2026-12-01] 升級 .NET 10（v28）

**變更內容**

- 網站與測試專案 `net10.0`；Docker `sdk:10.0`／`aspnet:10.0`（Ubuntu 24.04，原 Debian 12）。
- EF Core 維持 9（9.0.0 → 9.0.23）：Pomelo 最新 9.0.0、無 EF Core 10 版本。直接參考 `MySqlConnector` 2.6.2 覆蓋有已知弱點的 2.4.0。
- `Program.cs`：`KnownNetworks` → `KnownIPNetworks`（.NET 10 改名）。README、BRIEFING、維運手冊版本號。`docs/prd/v28.md`。

**決策原因**

- .NET 9（STS）支援於 2026-11 結束（依既有認知，未查證官網），網站伺服器須在受支援版本；.NET 10 LTS 支援至 2028-11。EF Core 9／Pomelo 9 亦已停止支援，風險較低，待 Pomelo 推出 EF Core 10 版本或另評估 Oracle 官方驅動。

**驗證結果**

- `dotnet build` 0 警告 0 錯誤（MySqlConnector 弱點警告消失）；`dotnet test` 252 項通過（net10.0）。
- 本機 Docker：ASP.NET Core 10.0.15、uid 1654、時區 CST 正確、金鑰未變、未被登出、日誌無錯誤。16 個頁面（含查詢分頁、日結明細、報表）正常；11 月總營業額 $62,415 與 SQL 直接計算一致；點餐頁互動正常、主控台無錯誤。

---

### [2026-12-01] 資安修復：安全標頭、容器非 root、備份腳本（v27）

**變更內容**

- `Services/SecurityHeaders.cs`（新增）＋`Program.cs`：nosniff、`Referrer-Policy: no-referrer`、`X-Frame-Options: DENY`、`Permissions-Policy`、CSP（`script-src`／`style-src` 暫留 `'unsafe-inline'`）；HSTS 1 年；轉送標頭中介軟體移到管線最前面（原順序使經 Caddy 的請求被當 HTTP，HSTS 從未送出）。
- `Dockerfile`：`USER $APP_UID`（app，1654），`/app/keys` 交給 app。
- `scripts/backup-db.sh`：容器內 `MYSQL_PWD`、網站帳號＋`--no-tablespaces --single-transaction`、`umask 077`＋gzip（`.sql.gz`）、清理涵蓋 `.sql`／`.sql.gz`；`docs/operations.md` 還原改 `gunzip -c`、更新程式改 `build --pull web`＋`up -d`。
- 測試：`SecurityHeadersTests` 4 項。`docs/prd/v27.md`。

**決策原因**

- 2026-11-30 弱掃中風險三項（細節不入公開 repo）。使用者要求開 agent 修復；agent 在獨立 git worktree 作業、不 commit，經檢視後併入主程式。標頭放 ASP.NET 以便本機與測試一致。

**驗證結果**

- `dotnet test` 252 項通過；agent 另以拋棄式容器驗證非 root 映像、舊 volume chown 後可寫入、新備份腳本可匯出並還原（`.gz` 權限 600）。
- 本機預演：`build --pull web` → 以 root `chown -R 1654:1654 /app/keys` → `up -d`；容器 uid 1654、金鑰檔同一把且擁有者 1654，Chrome 未被登出。
- Chrome 實測 CSP：所有頁面帶新標頭；點餐頁（連點、客製化面板、結帳視窗與折扣）、日曆、刪除確認（inline onsubmit）、訂位日期時間、日結即時計算、報表／菜單／帳號頁皆正常，主控台無 CSP 或 JS 錯誤。出單頁以 iframe 測試時被新的防嵌入標頭擋下（證明防護有效），須於 iPad 實際出單確認。

---

### [2026-12-01] iPad 觸控優化第二批、點餐卡片連點加量（v26）

**變更內容**

- 共用整列／整卡點擊：`site.js` 的 `[data-href]` 點擊處理（點列內連結、按鈕、表單不攔截），取代 v25 訂單列表的頁內腳本。
- 菜單（品項、分類、加料、備註選項）、支出、訂位、日結紀錄改整列點擊進入編輯／明細；支出、訂位、備註選項的刪除移到編輯頁最下方（`.danger-zone`）；菜單下架／停用留在列表。
- `site.css`：`btn-sm` 至少 44×44、可點列 td 上下內距（列高 ≥44）、菜單開關放大且整行可點、點餐卡片 `tap-flash` 動畫；移除卡片 −／＋ 樣式。
- 點餐頁：一般品項卡片移除下方 −／數量／＋，連點即加量；所有品項顯示份數角標，修改在右側清單。`docs/prd/v26.md`。

**決策原因**

- 使用者決定第二批不另問店長；菜單下架採保留在列表（營業中常臨時下架）。點餐卡片「左邊連點加量、右邊 −／＋ 修改」為使用者提議：消除兩處都能改數量的重複，卡片變矮可多顯示品項，與客製化品項操作一致。

**驗證結果**

- `dotnet test` 248 項通過（只改畫面）。
- 本機 Chrome 實測：菜單品項／加料／分類／備註選項點列（卡）進入編輯；列表下架→上架；開關點文字最右端可切換；備註選項、支出、訂位以測試資料新增→點列進編輯→編輯頁刪除皆成功；日結紀錄點列進明細；帳號管理按鈕 44px；可點列最矮 49px；點餐頁連點卡片 3 下角標 3、右側 − 後角標 2；點餐頁左右兩欄仍在一個畫面內。測試用備註選項、支出、訂位皆已刪除。
- 已知：結帳視窗展開折扣約 930px 需捲動；菜單管理頁約 4 個畫面。

---

### [2026-12-01] iPad 觸控優化第一批（v25）

**變更內容**

- 訂單列表整列可點（`tr.row-link` + `data-href`，點列內連結／按鈕時不攔截），按下變色回饋。
- `site.css`：一般按鈕加大上下內距達 44px（不含 `btn-sm`／`btn-lg`）、輸入框與下拉選單 `min-height: 44px`、分頁按鈕 44×44、選單連結 44px。
- `_Layout.cshtml`：選單收合斷點由 `sm` 改 `lg`（992px 以下收合）。`docs/prd/v25.md`。

**決策原因**

- 系統主要在 iPad Safari 操作，員工可能用手機點餐、規劃顧客掃碼點餐。全站盤點後使用者選第一批（每天用到、改動小）先做；第二批（管理頁列表改整列點擊進編輯、刪除／下架移到編輯頁、開關放大）會改變操作習慣，另議；第三批手機點餐底部固定送出列待實機確認。

**驗證結果**

- `dotnet test` 248 項通過（只改畫面）。
- 本機 Chrome 實測：訂單列表點非連結儲存格可進入正確訂單（多筆時亦正確）；訂單列表、點餐頁、支出列表與新增、營收報表、日結共 130 個控制項皆 ≥44px；分頁 44×44；點餐頁左右兩欄仍在一個畫面內；以 iframe 模擬寬度：390／820 收合、展開後 9 項各 44px，1024／1180 一行完整顯示。測試訂單 3 張已刪除。
- 本機環境：`docker-compose.override.yml`（gitignored）改連正式資料去識別化複本 `ManTingEatsDb_ProdCopy`，並掛載 DataProtection 金鑰 volume，重建 web 不再登出。

---

### [2026-12-01] 點餐以總份數顯示、日結補填外送（v24）

**變更內容**

- 點餐：送出按鈕、確認訂單、已點／待出單、結帳提示、訂單列表標籤、送出訊息改為總份數；`PendingPrintCountsAsync` 改為加總數量。待出單上限仍以品項列數計（出單長度看行數），文字改「種品項」。
- 日結：重新日結只改外送時免填原因、自動記「補填外送」（`IsDeliveryOnlyReclose`）；重結預填實點現金；送出失敗頁首列出錯誤（「日結尚未存檔」）、有錯誤時實點現金不自動聚焦；實點現金以整數顯示。
- 測試：份數計算與訊息、補填外送免填原因、現金或系統數字變動仍須原因、預填實點現金。`docs/prd/v24.md`。

**決策原因**

- 客人用畫記寫份數，店員對單看總份數。外送「沒存檔」查正式資料（唯讀）：v18 後日結外送皆 0，12-01 日結後日結頁被開十多次無存檔；推斷補填外送時被「重結必填原因」擋下，錯誤訊息在畫面外（實點現金 autofocus 把頁面捲離頁首）。使用者選 A（只改外送免填原因）＋B（錯誤顯示在頁首）。
- 11-28 有營業但無日結紀錄，當時日誌已因 v23 重建容器而清除，原因不明；可在日結頁補做。

**驗證結果**

- `dotnet test` 248 項全數通過。
- 本機 Chrome 實測：份數各處顯示正確；日結錯誤時頁面停在頁首並列出錯誤；先日結再只填外送、原因留空可存檔，紀錄備註為「補填外送」。實測中發現並修正：結帳按鈕下漏改的「項」、autofocus 捲離錯誤提示、預填實點現金顯示「15000.00」被瀏覽器驗證擋下。測試資料（訂單 id 10、日結 3 筆）已刪除。

---

### [2026-11-30] 內用出完單回到訂單列表（v23）

**變更內容**

- `OrderController.MarkPrinted`：內用、未結帳且已無待出單品項時，導回訂單列表並顯示「#N 已出單」；仍有待出單品項時維持停在訂單頁。外帶維持 v16 自動打開結帳視窗。
- 測試：`MarkPrinted_DineInAllPrinted_RedirectsToOrderList`、`MarkPrinted_DineInStillPending_StaysOnOrder`、`MarkPrinted_TakeoutAllPrinted_StaysOnOrder`。`docs/prd/v23.md`。

**決策原因**

- 使用者急件需求：內用吃完才結帳，出單後停在訂單頁沒有下一步，回到列表可直接開下一張單；外帶點完就付，維持停在訂單頁結帳。只改出單成功後的導向，出單、結帳規則不變，不需 Migration。

**驗證結果**

- 本機 .NET SDK：`dotnet test` 242 項全數通過。
- 使用者本機 Docker 以模擬 PassPRNT 成功回呼測試：內用回到訂單列表、外帶停在訂單頁並打開結帳視窗，回報沒問題。

---

### [2026-11-30] 辣度改為 1～7（v22）

**變更內容**

- `OrderLimits`：`MinSpiceLevel` 1、`MaxSpiceLevel` 7、`DefaultSpiceLevel` 2；`AddOrderItemCommand` 錯誤訊息改用 `{1}`／`{2}` 帶入範圍。點餐頁辣度按鈕依常數產生，畫面不需修改。
- Migration `20261129183901_ShiftSpiceLevelToOneBased`：`UPDATE OrderItems SET SpiceLevel = SpiceLevel + 1 WHERE SpiceLevel IS NOT NULL`（Down 為 −1）。
- 測試：`AmountValidationTests.SpiceLevel_OneToSeven`、預設辣度測試改用 `OrderLimits.DefaultSpiceLevel`。`docs/prd/v22.md`，`v4.md` 加註修訂。

**決策原因**

- 使用者決議整體平移（7 級意思不變），預設維持同一級（2）；舊資料一併 +1，否則舊訂單明細與補印的數字會變成不同意思。以 Migration 修改資料，正式環境部署時自動套用並留下紀錄，不手動下 SQL。

**驗證結果**

- Docker 內 .NET 9 SDK：`dotnet test` 239 項全數通過。
- 本機套用 Migration 前後比對辣度分布：0～6 各筆數（2/5/4/6/6/3/1）完整平移為 1～7。

---

### [2026-11-30] 叫號制開單與顧客聯（v19）、iPad 點餐畫面（v20）、店長管理備註選項（v21）

**變更內容**

- v19（`docs/prd/v19.md`）：
  - `OrderController.Create` 桌號改選填（空白存 null，有填才做同桌提醒）；`Index` 新增 `OpenOrders`（所有未結帳單，不限營業日與筆數），`Views/Order/Index.cshtml` 頂部「內用」「外帶」一鍵開單（外帶為橘色外框）、未結帳區塊置頂，原開單頁改為「指定桌號開單」。
  - 顧客聯：`PrintTicketViewModel.IncludeCustomerCopy`（`ConfirmPrint` 全單為 true、加點與 `Reprint` 為 false），`Print.cshtml` 在同一份 HTML 內接撕線與新增的 `_CustomerTicket.cshtml`（「您的單號」＋128px #N）。
- v20（`docs/prd/v20.md`）：`Views/Order/Details.cshtml` 與 `site.css` 重排點餐頁（≥992px 左菜單、右 sticky 面板；lg 6/6、xl 7/5）、清單列一行排完、份數置中、`.btn-touch` 56px、點餐區字級 1.125rem；客製化面板改用 `customize-panel` class，≥992px 開啟前切換為 `offcanvas-end`（寬 480px），加料區取消 240px 限高；`_Layout.cshtml` 支援 `ViewData["ContainerClass"]`，點餐頁為 `container-fluid`。
- v21（`docs/prd/v21.md`）：新增 `QuickNote` 實體與 Migration `20261129181502_AddQuickNote`（以 Docker .NET 9 SDK 的 `dotnet-ef 9.0.0` 產生，Up 中以 SQL 建入 5 個共用選項）；`MenuController` 新增 `CreateQuickNote`／`EditQuickNote`／`DeleteQuickNote`／`MoveQuickNote` 與 `ValidateQuickNoteAsync`；菜單管理新增「備註選項」分頁；`OrderDetailsViewModel.QuickNotesByCategory` 取代前端 `QUICK_NOTES` 常數。
- 測試：`OrderControllerTests` 調整／新增開單與未結帳區塊、顧客聯斷言；新增 `QuickNoteTests`（11 項）。

**決策原因**

- 店內沒有桌號安排（使用者 2026-11-29），改叫號制：客人拿顧客聯報單號，未結帳單必須固定可見，不能被「今天最新 10 筆」擠掉。
- 顧客聯採「同一次列印＋手撕」（使用者選 B）：Star PassPRNT 官方文件（Data Specifications）沒有列印份數參數，`cut` 只能指定印完後的切法；連續列印兩次需按兩次「打開」。顧客聯只印單號，網址增加有限，待出單 20 項上限不變。
- 加點、補印不附顧客聯：客人第一次已拿到單號。
- 備註選項依分類各自設定、每分類上限 12、只有店長管理（使用者 2026-11-30 決議）；選項可直接刪除，因為訂單備註存文字本身，不像分類／品項會影響歷史資料。
- 實作方式：v19 與 v20 由 3 個 agent 各在獨立 worktree 實作後合併，v21 與後續版面修正在主對話完成；三版因檔案交錯（`OrderController`、`Details.cshtml`）合為同一個 commit。

**驗證結果**

- Docker 內 .NET 9 SDK：`dotnet test` 239 項全數通過。
- 本機 `docker compose up -d --build`：套用 `AddDeliveryToDailyClosing`、`AddQuickNote` 成功；以 Playwright WebKit（Docker `mcr.microsoft.com/playwright/python:v1.49.0-noble`）在 1024×768、1180×820、1366×1024、390×844 截圖檢查點餐頁、客製化面板、訂單列表、備註選項分頁，並實測新增「喝」專屬選項只出現在飲料品項；測試資料皆已刪除。
- 使用者以 Cloudflare 臨時通道在 iPad 開啟測試；顧客聯尚未以實體出單機確認。

---

### [2026-11-06] 日結與營收報表加入外送營收（v18）

**變更內容**

- 規格 `docs/prd/v18.md`。
- `Models/Entities/DailyClosing.cs`：新增 `UberEatsOrderCount／UberEatsSales／UberEatsPayout`、`FoodpandaOrderCount／FoodpandaSales／FoodpandaPayout`（非 nullable、預設 0），唯讀 `DeliverySales`、`DeliveryPayout`、`TotalSales`；`ExpectedCash` 不變。`AppDbContext` 金額 `HasPrecision(10, 2)`。
- Migration `20261106033526_AddDeliveryToDailyClosing`（只新增 6 欄，預設 0，以 Docker .NET 9 SDK 的 `dotnet-ef 9.0.0` 產生）。
- `CloseDayCommand` 末端新增 6 個選填參數（預設 null、`Range` 下限 0、金額 `WholeAmount`）；`DailyClosingController.Close` 存入（空白存 0），重結時預填上次的外送數字。
- `Close` 新增 `ValidateDeliveryComplete`：同一平台只要填了任一格，訂單數／營業額／實收三格都必填（沒單填 0），整個平台留空可（使用者 2026-11-06 要求：留空存 0，只填一部分會讓總營業額或淨利少算）。
- 畫面：`Views/DailyClosing/Index.cshtml` 現金對帳下方新增「外送平台」表格與即時合計（店內營收／外送營業額／總營業額／外送實收），彙總卡「營收」改稱「店內營收」；`Details.cshtml` 顯示外送明細與總營業額；`History.cshtml` 新增「外送營業額」欄。
- 營收報表：`ReportController` 取區間內每個營業日最後一次日結的外送數字（同 `History` 的 `Id == Max(Id)` 寫法）；`ReportViewModel` 新增 `DeliveryBreakdown`、`UnclosedDayCount`、`TotalSales`，`NetProfit` 改為店內營收＋外送實收－支出；`ChannelRevenue` 新增訂單數；`Views/Report/Index.cshtml` 改為四張卡（總營業額、店內營收、總支出、淨利）、通路表加外送兩列與訂單數／實收欄、未日結天數提示。
- 測試：`DailyClosingControllerTests` 新增 9 個（外送快照、空白存 0、只填部分被擋、三格皆 0 可通過、重結預填、欄位驗證 4 組）；`ReportControllerTests` 新增 2 個（只取最後一次日結、淨利用實收、未日結天數不含未來）。

**決策原因**

- 使用者決議（2026-11-06）：每日手動輸入各平台總額（不逐筆、不串 API）；實收照平台後台抄（抽成 % 無官方公開數字，實際費用含活動補貼等，估算會有誤差）；在日結頁一起填、店長與員工都能填；空白視為 0；營收報表也納入。
- 存在 `DailyClosing`、不另建資料表：跟著日結快照與「重結以最後一筆為準」的既有規則，報表與日結紀錄自然一致；平台只有兩個，固定欄位最簡單。
- 外送款不進收銀機，現金對帳公式不變；淨利以實收計算才是實際入帳。原「總營收」改稱「店內營收」並保持算法，維持「品項＋加料排行 − 折扣 = 店內營收」的對帳關係。
- 營收算法抽 Service 層（MEMORY 業界標準建議）不在本次範圍：日結與報表的店內營收算法未變動。
- Commit 慣例調整（使用者 2026-11-06 決議，比照業界 atomic commit）：程式、測試、文件含 MEMORY 合為一個 commit，MEMORY 以版本號指稱、不寫 commit 編號，部署時打版本 tag；`CLAUDE.md` 同步修改。本次 v18 即為第一個採用的 commit。

**驗證結果**

- Docker 內 .NET 9 SDK：`dotnet build` 成功，`dotnet test` 223 項全數通過。
- 本機 `docker compose up -d --build`：啟動時套用 `AddDeliveryToDailyClosing` 成功、無錯誤；以 admin 登入後日結頁（無未結帳單的營業日）出現 6 個外送欄位、日結紀錄與報表皆 200，報表顯示總營業額與未日結提示。未實際送出日結（避免改動本機開發資料），待使用者瀏覽器實測。

---

### [2026-10-25] 店長自行管理菜單分類（v17）

**變更內容**

- 規格 `docs/prd/v17.md`。
- 新增實體 `Models/Entities/MenuCategory.cs`（名稱、排序、是否啟用）；`MenuItem.Category`（列舉）改為 `CategoryId` 外鍵＋導覽屬性；刪除 `Models/Enums/MenuCategory.cs` 與 `EnumDisplayExtensions` 的對應中文名稱。
- `Data/AppDbContext.cs`：`MenuCategories`；分類名稱唯一索引、最長 20 字；品項→分類 `Restrict`。
- Migration `20261024160054_AddMenuCategory`：EF 產生「`Category` 改名 `CategoryId`、建表、索引、外鍵」，**手動補兩段 SQL**：建表後寫入原三個分類（1 吃、2 喝、3 其他），再把品項的列舉值 0／1／2 換成 1／2／3，之後才加外鍵；Down 反向對應（新增的分類歸為其他）。
- `Controllers/MenuController.cs`：
  - 分類：`CreateCategory`、`EditCategory`、`ToggleCategoryActive`（還有上架品項時擋下）、`MoveCategory`（與相鄰的「啟用中」分類交換、跳過停用分類，之後全部重新編號；停用分類本身不能移動）、`ValidateUniqueCategoryNameAsync`。
  - 品項：新增／編輯驗證分類必須啟用（編輯時保留原本已停用的分類可通過）；分類下拉以 `ViewData["CategoryOptions"]` 提供；上架品項時若分類已停用則擋下；列表依分類順序排列。
- `Controllers/OrderController.cs` `Details`：品項依分類排序值排列，並過濾停用分類；`Views/Order/Details.cshtml` 分頁改以 `CategoryId` 分組、顯示分類名稱。
- 畫面：`Views/Menu/Index.cshtml` 新增「分類」分頁（上移／下移、上架品項數、編輯、停用／啟用；`#categories` 直接開啟該分頁）。三個分頁改為上方只列上架（啟用）中的，下架（停用）的收在最下方 Bootstrap 收合區塊「已下架品項／已下架加料／已停用分類（N）」，預設收起；表格／卡片以 Razor 本地函式（`async Task`，含 tag helper 時 Razor 規定須非同步）共用，收合箭頭樣式在 `wwwroot/css/site.css`；新增 `CreateCategory.cshtml`、`EditCategory.cshtml`；`Create.cshtml`／`Edit.cshtml` 分類下拉改讀資料庫。
- `Models/Commands/MenuCategoryCommands.cs`（新增）；`MenuItemCommands` 改為 `int CategoryId`（`Range(1, ...)`）；`MenuIndexViewModel` 加 `Categories`（`MenuCategoryRow` 含品項數）。
- 開發資料：`scripts/dev-data/menu-seed.sql` 改為 `CategoryId` 並加入 `MenuCategories`；`import-menu-seed.sh` 說明同步。
- 測試：新增 `MenuControllerTests.cs`（16 個）；`OrderControllerTestHost` 建立分類「吃」並讓測試品項歸入；`AmountValidationTests` 改用分類 Id。

**決策原因**

- 店長要自行增修分類，不必每次改程式、部署。
- 使用者決議：只停用不刪除（與品項、加料一致，品項一定有分類）；有上架品項時擋下停用（避免品項無聲消失）；上移／下移排序（iPad 好按，不用填數字）；保留吃／喝／其他為初始分類。
- 「上架品項的分類必為啟用」由三處維持：停用分類前檢查、上架品項前檢查、新增／編輯只能選啟用分類。點餐頁仍過濾停用分類作為保險。
- Migration 手補 SQL：專案規範「Migrations 勿手動編輯」指不要手改 EF 產生的結構；資料搬移無法由 EF 自動產生，前例為 `ChangeMenuItemCategoryToEnum`。分類未用 `HasData` 種子：避免 EF 將這三筆視為模型的一部分，店長改名後下次產生 Migration 時被改回。
- 上移／下移交換後全部重新編號：若有排序值相同的分類，只交換兩者數值不會改變順序。
- 支出分類（v2）仍為固定清單，不在本次範圍。
- **不做刪除、改為收合**（2026-10-25 使用者討論後決議，併入 v17）：使用者擔心只能下架會累積很多資料。實際上資料量對資料庫不是負擔，困擾是列表雜亂；且訂單明細只記品項 Id、未存名稱快照，報表品項排行（`ReportController` 以 `MenuItem.Name` 分組）與補印都讀品項名稱，刪除賣過的品項會讓歷史資料出錯。曾提出「沒用過才可刪」與「訂單明細加名稱快照後全部可刪」，使用者選擇收合。
- 上移／下移跳過停用分類：停用分類收到最下方、不在點餐頁出現，排序只對啟用分類有意義；停用分類保留原位，重新啟用後回到原本位置。

**驗證結果**

- `dotnet build` 無警告；`dotnet test`（Docker SDK 9.0）：212 個測試全數通過（新增 18 個，含上移跳過停用分類、停用分類不能移動）。
- 本機 MySQL 套用 Migration 成功：7 個品項分類依 0→吃、1→喝、2→其他 正確對應，外鍵與索引已建立。
- 本機網站以 curl 實測：新增分類（名稱去除空白、排在最後、導回分類分頁）、重複名稱提示、有上架品項的分類停用被擋並顯示原因、上移後點餐頁分頁順序跟著變、首列上移與末列下移按鈕為停用、新增品項下拉列出所有啟用分類。測試用的分類與品項已從本機資料庫刪除，排序恢復原狀。
- 收合區塊：本機網站確認品項分頁上方只列 5 個上架品項、收合區塊「已下架品項（2）」預設收起並含 2 個下架品項；暫時建立的停用分類出現在「已停用分類（1）」且沒有上移／下移按鈕（測試後已刪除）；加料皆上架，未顯示收合區塊。
- 2026-10-25 使用者本機測試通過；2026-10-26 使用者回報部署後店內 iPad 實測正常。

---

### [2026-10-13] 外帶點完即結帳（v16）

**變更內容**

- 規格 `docs/prd/v16.md`。
- `Controllers/OrderController.cs`：`MarkPrinted` 標記出單後，若為外帶、未結帳且已無待出單品項，設定 `TempData["AutoCheckout"]`。
- `Views/Order/Details.cshtml`：結帳視窗 `#checkoutModal` 加 `data-auto-open`（有標記且無未出單品項時為 true），頁面載入時以 `bootstrap.Modal` 自動打開。
- 測試：外帶出完單會帶標記；外帶仍有待出單、內用皆不帶。

**決策原因**

- 店長回饋：外帶點完就付款，出單後還要另外按「結帳」多一步。
- 使用者選方案一（點餐 → 出單 → 自動跳結帳視窗），未選方案二（先結帳再出單）：方案二需放寬「結帳前必須出完單」（v5），且結帳後出單失敗時已結帳訂單鎖定、無法再出單，改動與風險大。
- 在 `MarkPrinted`（出單成功）觸發而非送出時：確保只有出單成功才結帳，出單失敗照 v5 重新出單；手機點的外帶單也會在 iPad 出單成功後跳出。

**驗證結果**

- `dotnet test`（Docker SDK 9.0）：194 個測試全數通過。
- 本機網站以 curl 走完「建單 → 送出 → 確認訂單 → 標記出單」：外帶單訂單頁 `data-auto-open="true"`、重新整理後為 false；內用單為 false。jsdom 確認外帶頁載入時會打開 `checkoutModal`、內用不會。
- 2026-10-13 使用者本機測試通過。
- 2026-10-23 使用者回報部署後店內實測正常（含實體 iPad 出單後跳出結帳視窗）。

---

### [2026-10-13] 未成立訂單取消即刪除（v15）

**變更內容**

- 規格 `docs/prd/v15.md`。
- `Controllers/OrderController.cs`：
  - `CancelPendingItems`：訂單從未有品項出單成功（未成立）時，刪除整張訂單（品項、加料由資料庫連動刪除），導回訂單列表，並以 `_logger` 記錄操作者、訂單 ID、單號、品項數；原本是改為「已作廢」並自動填原因「未確認出單，使用者取消」。已成立訂單改為擋下並提示作廢或逐項移除（原本會移除所有待出單品項，但畫面只在從未出單時顯示「取消」，該分支已無入口，使用者同意刪除）。
  - `Void`：未成立訂單擋下，提示改用「取消」；作廢時刪除未出單品項（含加料）並重算總金額（原本品項全部保留，作廢紀錄含廚房從未收到的品項）。
- `Views/Order/Details.cshtml`：「取消」確認文字說明會直接刪除；作廢區塊標題一律「作廢訂單」「作廢原因」（原本未結帳時稱「取消訂單」）。
- `Views/DailyClosing/Index.cshtml`：未結帳提示改為「請先結帳、作廢或取消後再日結」。
- 測試：原「取消即作廢」測試改為「取消即刪除」，新增空訂單刪除、已成立訂單不可取消、取消最新一張後單號沿用、未成立不可作廢、作廢時刪除未出單品項並重算總金額。

**決策原因**

- 店長回饋：誤觸或測試的訂單沒有成立，不該算作廢，也不需要單號與列表紀錄。
- 「成立」定義為至少一個品項出單成功：出單代表廚房已收到，之後撤銷才需留作廢紀錄供稽核。
- 單號仍於建單時給定（使用者接受偶爾空號）；未採「出單時才給單號」，因牽涉訂單頁、列表與出單內容，改動大。
- 作廢時刪除未出單品項（使用者選 2，未選「維持原樣保存」）：作廢紀錄與總金額只反映廚房實際收到的品項，與紙本出單一致，方便對帳；營收與報表本來就不計作廢單，不受影響。
- 作廢區塊統一稱「作廢」，避免與新的「取消（刪除）」混淆（使用者同意）。
- 既有的「未確認出單，使用者取消」作廢單保留（使用者決議），避免與已完成日結的作廢張數不一致。
- 刪除不留資料庫紀錄，以伺服器日誌補足（容器日誌有 10MB x 3 上限，屬短期紀錄）。

**驗證結果**

- `dotnet test`（Docker SDK 9.0）：191 個測試全數通過。
- 本機網站：建單 → 點餐 → 取消，導回訂單列表並顯示「已取消訂單 #6」，列表中無該單，訂單頁回 404，web 日誌有刪除紀錄；再建新單沿用 #6。作廢含待出單品項的訂單後只剩已出單品項、總金額重算。
- 2026-10-13 使用者本機測試通過（另以本機建立 #6～#8 含已出單／待出單品項的測試訂單供測試）。

---

### [2026-10-13] 整批點餐（v14）

**變更內容**

- 規格 `docs/prd/v14.md`。
- `Views/Order/Details.cshtml`：新增「本次點餐」清單（只存在瀏覽器）。一般品項點卡片即 +1、卡片下方顯示 −／+；客製化品項面板按鈕改為「加入清單」，設定完全相同時合併份數；清單可改份數、備註、刪除，顯示小計與合計；「送出 N 項」一次送出。移除一般品項的數量面板。清單有內容時，點站內連結或送出其他表單會先 `confirm`，重新整理／關閉分頁靠 `beforeunload`。
- `Controllers/OrderController.cs`：以 `AddItems`（整批）取代 `AddItem`；建立單一品項的邏輯抽成 `BuildOrderItemAsync`。任一品項不合法即整批退回（全部建好才一次 `SaveChanges`）；檢查「待出單 + 本次」不超過 `OrderLimits.MaxPendingItems`（20）。
- **送出即出單**：`AddItems` 成功後（非手機）設 `TempData["AutoPrint"]`，訂單頁載入時自動送出「確認訂單」表單（`#confirmPrintForm`）；按鈕文字為「送出並出單」。
- **手機不出單**：新增 `Services/PrintDevice.cs`（依 User-Agent 判斷 iPhone／iPod／Android Mobile）；手機送出後提示到 iPad 出單，訂單頁不顯示「確認訂單」改顯示提示。`OrderDetailsViewModel.IsPhone`。
- **訂單列表標示待出單**：`OrderSearchViewModel.PendingPrintCounts`（只查該頁未結帳訂單），`Views/Order/Index.cshtml` 狀態旁顯示「待出單 N 項」。
- `Models/Commands/OrderCommands.cs`：新增 `AddOrderItemsCommand`、`OrderLimits.MaxPendingItems`。
- `wwwroot/css/site.css`：清單列與已選卡片樣式。
- 測試：原 `AddItem_*` 改為呼叫 `AddItems`（錯誤訊息改含品名），新增整批寫入、整批退回、空清單、待出單上限、已出單不計入等 5 個測試。

**決策原因**

- 店長回饋：每點一項就重新載入頁面、分類分頁跳回，點一桌多樣品項費時。
- 使用者決議：一般品項卡片上直接選份數即為清單（方案 B，不另按「加入清單」）；離開頁面提醒。
- 原定送出與「確認訂單」分兩步，使用者本機測試後改為**送出即出單**（多一步太麻煩）。採「導回訂單頁再自動送出確認訂單」而非 `AddItems` 直接回傳出單頁：後者在出單頁重新整理會重送點餐表單造成重複點餐；且可沿用已實測的出單／回寫／失敗流程。
- 手機判斷採 User-Agent（方案 A，免設定），未採「在 iPad 手動設定出單機」（方案 B，清除網站資料即失效）。iPadOS Safari 以 Mac 身分送出不會誤判；Mac 電腦會被當成可出單裝置，店內不用，可接受。
- 手機點的單不會主動通知 iPad，因此在訂單列表加上待出單標記（使用者同意一併處理）。
- 待出單上限 20 項為使用者決議的暫定值：出單 HTML 放在網址中交給 PassPRNT，過長可能失敗，確切上限未實測。以「待出單」而非單次送出計算，避免分次送出後一次印太多；已出單的不計，大桌可分批出單。
- 直接移除 `AddItem` 而非保留：畫面已不再使用，保留只會多一個未檢查上限的入口。部署時若 iPad 仍開著舊版頁面，按舊的「加點」會 404，重新整理即可。

**驗證結果**

- `dotnet test`（Docker SDK 9.0）：186 個測試全數通過（含送出即出單標記、手機不出單、列表待出單計數、`PrintDevice` User-Agent 判斷）。
- curl 分別以 iPad（Mac）與 iPhone User-Agent 送出：iPad 訂單頁帶自動出單標記、重新整理後消失；iPhone 顯示「請到 iPad 出單」且無「確認訂單」；訂單列表正確顯示「待出單 N 項」。jsdom 確認自動出單會送出 `/Order/ConfirmPrint`。
- 本機網站（docker compose 重建 web）以 curl 送出整批表單：`Items[i].xxx`、`Items[i].AddOns[j].xxx` 綁定正確，數量 0 會被 ModelState 擋下。本機開發資料庫因此多了幾張測試訂單（#45 起）。
- 以 jsdom 載入實際輸出的頁面模擬操作：點卡片 +1／−、客製化相同設定合併與不同設定分列、角標、備註、合計、超過 20 項停用送出、連結離開提醒、送出欄位皆符合預期。
- 2026-10-13 使用者本機測試兩輪皆回報完成（第一輪後追加送出即出單、手機提示、列表待出單標記）。
- 未特別確認：`beforeunload` 在 iPad Safari 是否跳出（iOS 可能不支援；站內連結與按鈕的提醒不受影響）。

---

### [2026-10-10] VPS 與 Docker 健檢、SSH 加固、容器日誌上限

**變更內容**（皆在正式主機上，repo 只更新 `docs/operations.md`）

- 新增 `/etc/docker/daemon.json`：json-file 日誌每檔 10MB、最多 3 檔；重啟 Docker 並 `up -d --force-recreate` 讓三個容器套用。之前沒有此檔，還原＝刪除後 `systemctl restart docker`。
- `docker builder prune -f --filter until=72h` 清除 243MB 建置快取（其餘約 2GB 為 3 天內的快取，保留）。
- **SSH 加固**：備份 `/etc/ssh` 至 `/etc/ssh.bak-20261010`；新增 `/etc/ssh/sshd_config.d/00-hardening.conf`（`PasswordAuthentication no`、`KbdInteractiveAuthentication no`、`PermitRootLogin prohibit-password`、`X11Forwarding no`、`MaxAuthTries 3`；檔名 00- 比 `50-cloud-init.conf` 先讀取而生效）；安裝 fail2ban，`/etc/fail2ban/jail.local` 設 sshd（systemd backend、10 分鐘內失敗 5 次封鎖 1 小時）。
- `docs/operations.md`：「自動運作中的項目」加上 SSH 防護與容器日誌上限；每月維護加上清除建置快取；一次性待辦勾選 SSH 金鑰登入。

**決策原因**

- 健檢（唯讀）發現：
  - **SSH 近 7 天約 59,402 次登入失敗**，且 `PermitRootLogin yes`＋`PasswordAuthentication yes`（來自 `50-cloud-init.conf`）、未裝 fail2ban。成功登入僅 Mac 金鑰與 3 次密碼登入（10/07 01:11 為 Mac；10/06、10/08 各一次來自台北的固網 IP，推測為使用者另一台電腦）；無可疑帳號、排程或程序。`linuxuser`（Vultr 預設）密碼已鎖、無金鑰。
  - Docker 沒有 `daemon.json`，日誌無上限；建置快取 2.6GB 隨部署累積。
  - MySQL 8.0 已於 2026-04 結束支援（資料庫未對外開放，風險較低），升級 8.4 LTS 另排時間。
  - 正常：UFW 只開 22/80/443、DB 與 Caddy 管理埠未對外；自動安全更新開啟、無待裝安全更新；硬碟 29%；`.env` 600；時區與時間同步正常；正式機程式與 GitHub 一致。
- 使用者要求直接執行 SSH 加固與 Docker 日誌上限。SSH 加固第一次被 Claude Code 權限機制擋下，使用者明確授權後執行。**另一台電腦之後不能再用密碼登入**，需先加入 SSH 公鑰；被鎖在外面時可用 Vultr 網頁主控台（不經 SSH）。

**驗證結果**

- 03:20 先手動備份 `mantingeats_20261010_032056.sql`；三個容器 `LogConfig` 皆為 `max-file:3 max-size:10m`，重啟次數 0，HTTPS 登入頁 200。
- SSH：新連線以金鑰登入成功；強制密碼登入回 `Permission denied (publickey)`；`sshd -T` 為 `passwordauthentication no`、`permitrootlogin prohibit-password`；fail2ban active，啟用後立即封鎖 3 個 IP。網站三個容器正常。
- 重啟 Docker 時提示 `docker.service` 單元檔已變更（推測自動更新升級了 Docker），可於下次維護執行 `systemctl daemon-reload`。

---

### [2026-10-10] 日結（v13）

**變更內容**

- 規格 `docs/prd/v13.md`。
- 新增 `Models/Entities/DailyClosing.cs`（營業日、零用金、營收、支出、折扣、已結帳／作廢張數、實點、備註、日結人、時間；`ExpectedCash`、`Difference` 為唯讀屬性）與 Migration `AddDailyClosing`（新增 `DailyClosings` 資料表，`BusinessDate` 建索引、不設唯一）。
- 新增 `Controllers/DailyClosingController.cs`：`Index`（日結畫面）、`Close`（`[Bind(Prefix = "Form")]`）、`History`／`Details`（`[Authorize(Roles = Manager)]`）。營收、支出算法與營收報表相同，改在資料庫端加總。
- 新增 `Models/Commands/DailyClosingCommands.cs`、`Models/DailyClosingViewModels.cs`、`Views/DailyClosing/`（Index、History、Details）。日結畫面以 JS 即時計算應有現金與差額。
- `appsettings.json` 新增 `DailyClosing:DefaultOpeningCash = 15000`。
- `_Layout.cshtml` 導覽列與首頁新增「日結」（所有登入者）；首頁卡片欄數由 `row-cols-xl-5` 改為 `row-cols-xl-3`（店長 6 張、員工 3 張）。
- `wwwroot/js/site.js`：flatpickr 的「清除」按鈕也排除有 `required` 屬性的欄位（日結的營業日切換用）。
- 新增 `tests/ManTingEats.Tests/DailyClosingControllerTests.cs`（13 個測試）。
- `.github/BRIEFING.md` 開發清單新增日結。

**決策原因**

- 使用者回覆店長打烊會點收現金、需要保留紀錄；收銀機與抽屜共放零用金 $15,000；目前只收現金、支出全部從抽屜付現金，因此「應有現金 = 零用金 + 營收 − 支出」，支出不需新增付款方式欄位。
- 獨立日結頁而非併入營收報表：報表用於分析期間，日結是每天的固定流程，需要確認與留紀錄。
- 使用者決定：店長與員工都能日結（打烊時店長不一定在場，員工因此看得到當日營收／支出總數）、日結紀錄限店長；有未結帳單時擋下；實點只輸入總金額；可重新日結並保留每次紀錄。
- 重新日結原因必填：保留「為什麼重結」，事後查差額才有依據。
- 數字存快照而非每次重算：日結後補登的支出或結帳不應改變已存紀錄，否則差額歷史會失真。
- 零用金放設定檔、日結時可改且存入紀錄：日後零用金調整只需改設定，舊紀錄仍正確。
- 未結帳範圍含前幾天遺留的單：它們之後若結帳，營收會算進結帳那天，日結前一併處理才不會漏。

**驗證結果**

- Docker 中 `dotnet test`：172 個測試全數通過（新增 13 個）。
- 以 Docker 的 .NET 9 SDK 執行 `dotnet ef migrations add AddDailyClosing`；本機 web 啟動時自動套用成功。
- 本機 curl：10/04 彙總 4 張、營收 $4779、支出 $2000，與營收報表一致，並因 2 張未結帳單擋下；10/03（無未結帳單、支出 $700）實點 14250 → 「少 $50」，重結未填原因被擋、填原因後「現金相符」；未來營業日導回並提示；日結紀錄顯示「結 2 次」，明細有 2 筆與原因。
- Chrome headless 截圖：輸入實點後差額即時顯示（少 $20 紅字），重結時備註欄標示必填。
- 原想暫時把本機 16 張未結帳測試單改為作廢來測今天的日結，被權限機制擋下，改用 10/03 驗證。本機留有 10/03 的 2 筆日結測試紀錄。
- 本機 16 張未結帳測試單由使用者要求改為已結帳（結帳時間 = 開單 + 30 分鐘、待出單品項標為已出單）後，使用者於本機測試日結，回報**測試通過**（2026-10-10）。
- 2026-10-10 02:57 已部署至正式環境（見上方部署紀錄）。

---

### [2026-10-10] 支出改以營業日記帳、全站日期選擇器改用 flatpickr 並放大、列表每頁 10 筆（v12）

**變更內容**

- 規格 `docs/prd/v12.md`。
- `Controllers/ExpenseController.cs`：新增支出預設日期改為 `TaipeiTime.BusinessToday`；日期檢查改為「營業日不可晚於目前營業日」。
- `Models/Commands/ExpenseCommands.cs`：欄位名稱「日期」改為「營業日」。
- `Views/Expense/Create.cshtml`、`Edit.cshtml`：營業日欄位下方加提示「營業時間跨夜，06:00 前記帳算前一天」；`autofocus` 由日期移到金額。
- `Views/Expense/Index.cshtml`、`Views/Report/Index.cshtml`：「日期／開始日期／結束日期」改為「營業日／開始營業日／結束營業日」。
- 新增前端套件 flatpickr 4.6.13（MIT），檔案放在 `wwwroot/lib/flatpickr/`（js、css、繁中語系、LICENSE），`_Layout.cshtml` 載入。
- `wwwroot/js/site.js`：全站 `input[type=date]`、`input[type=datetime-local]` 自動套用 flatpickr（`disableMobile: true`、週一起始、24 小時制）；選填欄位加「清除」按鈕；訂位時段以 `altInput` 顯示 `yyyy-MM-dd HH:mm`。
- `wwwroot/css/site.css`：寬度 ≥ 576px 時日曆放大（寬 420px、每格 60px），選取日期用品牌色。
- 新增 `tests/ManTingEats.Tests/ExpenseControllerTests.cs`（3 個測試）。
- `.github/BRIEFING.md` 技術棧新增「前端套件」一列。
- `Models/PagedList.cs`：共用的 `DefaultPageSize` 由 20 改為 10，支出、訂位列表每頁 10 筆，與訂單列表一致；`PaginationTests` 依新筆數調整，`ExpenseControllerTests` 新增支出分頁測試。

**決策原因**

- 使用者回報單日利潤算法有問題：營收依營業日（06:00 切換），支出預設帶日曆日，打烊後凌晨記的當晚支出會算到隔天，單日營收與支出對不上。改為支出也用營業日（使用者決定，欄位一併改名）。
- 報表加總不需修改：支出只存日期，記帳時就以營業日填寫即可；既有資料不需轉換。
- 日曆放大（使用者要求）：系統內建日期選擇器的彈出日曆大小由 iOS 決定，網頁無法調整，因此改用套件（使用者選擇 flatpickr，套用全站）。flatpickr 在手機／平板預設會改用系統日曆，必須設 `disableMobile: true`。
- flatpickr 的欄位為唯讀、無法直接刪字，查詢條件需要能清空，故選填欄位加「清除」按鈕。
- 伺服器輸出的 `datetime-local` 值含秒數（`2026-10-10T18:00:00.000`），初始化前截到分鐘才能解析。
- `autofocus` 在 flatpickr 欄位上會讓日曆一進頁面就彈出，故移到金額欄位。
- 支出、訂位每頁 10 筆（使用者要求，與訂單一致）：三個列表都是 10 筆，直接改共用預設值，不在各 Controller 另設常數。訂單保留 `OrderListSize`，因為它同時決定預設畫面「今天最新 10 筆」。

**驗證結果**

- Docker 中 `dotnet test`：159 個測試全數通過（新增 4 個）。
- 本機支出 14 筆：第 1 頁 10 筆、第 2 頁 4 筆，分頁列「共 14 筆，第 1 / 2 頁」，兩頁的支出總額皆為全部加總 $43724。本機無訂位資料，訂位分頁以共用預設值的單元測試涵蓋。
- 本機（10/10 凌晨、營業日 10/09）：新增支出預設帶 `2026-10-09`；POST `2026-10-10` 顯示「營業日不可晚於目前營業日」，`2026-10-09` 存檔成功（驗證資料已刪除）。
- Chrome headless 截圖（1180px 寬）：支出新增、訂單查詢、訂位新增的日曆皆放大、週一起始；訂單查詢有「清除」；訂位顯示 `2026-10-10 18:00` 與時間選擇。以程式選取 10/12 19:30 後送出欄位值為 `2026-10-12T19:30`；清除後查詢欄位為空值；支出頁載入時日曆不再自動彈出。
- 2026-10-10 02:57 已部署至正式環境；日曆尚未在 iPad 實機測試。

---

### [2026-10-10] 訂單列表只顯示今天營業日＋查詢（v11）

**變更內容**

- 規格 `docs/prd/v11.md`。
- `Controllers/OrderController.cs`：`Index` 改為接收 `start`、`end`（營業日區間）、`status`、`page`。未帶條件為預設畫面：今天營業日最新 10 筆（`OrderListSize`）、依建立時間倒序、不分頁，並計算所有未結帳張數；帶任一條件為查詢，結果每頁 10 筆分頁。區間為起日 06:00 至訖日隔天 06:00，邊界沿用 `TaipeiTime.BusinessDayStartUtc`。
- 新增 `Models/OrderSearchViewModel.cs`。
- `Views/Order/Index.cshtml`：新增查詢表單（開始／結束營業日、狀態，比照支出記錄頁）與可關閉的「有 N 張訂單尚未結帳」提示（Bootstrap `alert-dismissible`，同 `_StatusMessage`）；表格欄位不變。
- 測試：移除 `PaginationTests.OrderIndex_OpenOrdersStayOnFirstPage`（舊規則），`OrderControllerTests` 新增 5 個列表與查詢測試。

**決策原因**

- 使用者要求：只顯示今天營業日、最新 10 筆、倒序、不管有沒有結帳，另做查詢（營業日區間、狀態），查詢結果每頁 10 筆分頁。
- 查詢原本為「單一營業日＋單號」，使用者改為日期區間、不要單號：單號都是 1、2、3 這類小數字，查詢價值低。
- 未結帳只提示張數（使用者決定，原本計畫另外列出前一營業日的未結帳單）：避免漏結帳，又不讓預設畫面變長；要處理時以「狀態：未結帳」查詢。
- 張數含今天的未結帳單（使用者決定），文字不寫「前一營業日」；也涵蓋今天超過 10 張時被擠出畫面的未結帳單。
- 提示可關閉但不記住（使用者決定）：重新整理或回到訂單頁會再出現，避免忘記；不需要瀏覽器儲存。
- 起訖欄位預設皆帶入今天營業日：只改一端即可查區間；留空代表該端不限（例如兩端清空、選未結帳，可跨日查所有未結帳）。
- 已知限制：今天超過 10 張單時，今天較早的未結帳單不在預設畫面（提示張數會算入），需以狀態查詢（已告知使用者）。

**驗證結果**

- Docker 中 `dotnet test`：155 個測試全數通過（改為日期區間查詢後重跑）。
- 本機 docker 環境（營業日 2026-10-09）建立 12 張今天的單：預設畫面顯示 #12～#3、起訖欄位皆帶入 2026-10-09、上方提示「有 28 張訂單尚未結帳」（前幾天 16 張測試單＋今天 12 張），按 ✕ 可關閉。查詢 10/06～10/06 得 14 張，皆為 10/07 02:10～02:17 建立（06:00 切換正確，10/05 22 點的單不含），分 2 頁；10/04～10/05＋已作廢得跨日 2 張；開始留空、結束 10/04 列出 10/04 營業日以前 7 張。
- 本機未截圖（無 puppeteer-core）；部署後使用者以 iPad 確認正式環境畫面無問題（2026-10-10）。
- 2026-10-10 00:46 已部署至正式環境（見上方部署紀錄）。

---

### [2026-10-09] 全站金額改為整數顯示

**變更內容**

- `Views/Order/Details.cshtml`、`Views/Order/Index.cshtml`、`Views/Menu/Index.cshtml`、`Views/Report/Index.cshtml`、`Views/Expense/Index.cshtml`：金額 `ToString("F2")` 全改為 `ToString("F0")`（22 處，含點餐頁品項／加料的 `data-price`，品項的會用於面板標題）。
- `Views/Menu/Edit.cshtml`、`Views/Menu/EditAddOn.cshtml`、`Views/Expense/Edit.cshtml`：金額輸入框加上 `asp-format="{0:F0}"`，編輯時預設值顯示 `90` 而非 `90.00`。

**決策原因**

- 使用者反映加料金額不需要小數點。售價、加價、支出皆有 `WholeAmount` 驗證，折扣後金額也須為整數，`.00` 永遠為零只佔空間。
- 全站一起改（使用者決定）：出單、結帳視窗、點餐面板小計原本就是整數，只改加料會讓同一畫面混用兩種格式。
- 不加千分位（使用者決定），與出單一致。
- 僅改顯示，資料庫欄位維持 `decimal(10,2)`，不需 Migration。

**驗證結果**

- 本機以 curl 檢查訂單列表、點餐、菜單管理、營收報表、支出記錄，`$xx.xx` 格式皆為 0 筆。
- 以 puppeteer-core 驅動 Chrome：點餐面板標題 `菜2（$90）`、加料 `+$10`，小計 $90 → $100 → $110 → $330 計算正常。
- 編輯品項／加料輸入框顯示 `90`／`10`；加料以整數送出存檔正常。建立測試支出 1234 → 編輯頁顯示 `1234` → 改為 1500 存檔正常 → 刪除測試資料。

---

### [2026-10-09] 停用 iPad 點兩下放大

**變更內容**

- `wwwroot/css/site.css`：`html` 加上 `touch-action: manipulation`。

**決策原因**

- 店員連點份數 +/− 等按鈕時，iPad Safari 會誤判為「點兩下放大」而放大畫面。
- `manipulation` 只保留捲動與雙指縮放，停用點兩下放大；順帶省去瀏覽器判斷是否為點兩下的等待，點擊反應較快。
- 套用整站而非只套用 +/−：辣度按鈕、加料列、菜單卡片也會被連點，且點餐系統沒有需要點兩下放大的地方，新增的按鈕也不必再記得加。
- 不採用 viewport 的 `user-scalable=no`：會連雙指縮放一起停用，不利無障礙，且新版 iOS 會忽略。

**驗證結果**

- 使用者以 iPad 透過區網連本機網站實測：連點各處按鈕不再放大，雙指縮放仍可使用。

---

### [2026-10-08] 加料列整列可點選、放大 checkbox

**變更內容**

- `Views/Order/Details.cshtml`：客製化面板的加料列（`.addon-row`）加上點擊事件，點列上任何位置都會切換勾選並觸發 `change`（沿用既有的顯示數量、更新小計邏輯）；點到 checkbox、文字 label、數量 +/−／輸入框時略過。
- `wwwroot/css/site.css`：加料列 `cursor: pointer`、`user-select: none`、按下時淡灰底色；checkbox 由約 16px 放大為 1.5rem（24px），`.form-check` 改用 flex 對齊。

**決策原因**

- 使用者反映 iPad 上一定要點到 checkbox 才能勾選：原本只有 checkbox 與文字可點，列的內距與右側空白點了沒反應。
- 用 JavaScript 判斷點擊位置，而非把整列包成 `<label>`：列內含數量輸入框與按鈕，放進 label 是不合法的 HTML，且可能在調數量時誤觸勾選。
- 略過 checkbox／label：瀏覽器本身就會切換，若再由列的事件切換一次會變回原狀。

**驗證結果**

- 以 puppeteer-core 驅動 Chrome：點列右側空白、列上緣內距、文字、checkbox 皆正確切換一次；點數量 + 與輸入框時勾選不變；小計隨之正確更新；checkbox 實際尺寸 24x24。
- 僅畫面與前端腳本變更，未改後端，未重跑 `dotnet test`。尚待使用者以 iPad 實測。

---

### [2026-10-08] 客製化品項可點多份（v10）

**變更內容**

- 新增 `docs/prd/v10.md`（已定案），取代 v4「客製化品項數量固定為 1」的規則。
- `Models/Entities/OrderItem.cs`：新增唯讀的 `AddOnsPricePerServing`、`AddOnsTotal`（每份加料金額 x 份數）、`Subtotal`（不對應資料庫欄位）；更新 `Quantity`／`AddOns` 註解，加料數量改為「每份」的量。
- `Controllers/OrderController.cs`：`AddItem` 移除客製化品項強制 1 份；`ComputeTotal` 改用 `OrderItem.Subtotal`。
- `Controllers/ReportController.cs`：加料排行的數量與金額乘以品項份數。
- `Views/Order/Details.cshtml`：客製化面板新增份數選擇（取代寫死的 `Quantity=1`），小計 =（品項 + 每份加料）x 份數；品項清單小計改用 `Subtotal`，份數 > 1 時顯示「加料（每份）」。
- `Views/Order/_Ticket.cshtml`：加料金額改印 `AddOnsTotal`，份數 > 1 時印「加料（每份）」。
- 測試：原「客製化數量鎖 1」測試改為 1 份計價；新增多份加點計價、多份移除後重算總額、報表多份加料數量（共 3 項）。`OrderControllerTestHost.SeedOrder` 改用 `Subtotal`。

**決策原因**

- 店長反映相同設定的客製化品項要逐份加點太慢；使用者決議客製化品項可選份數，設定不同時自行分開加點。
- 加料數量採「每份」的量（使用者選擇）：廚房照每份製作，不需自行除；存檔時不預先乘以份數，讓畫面、出單、資料庫的數字一致。
- 加料金額需乘份數的地方有 4 處（訂單總額、畫面小計、出單、報表），集中到 `OrderItem` 的唯讀屬性（比照 `Order.AmountDue`），避免各處漏乘。
- 不需 Migration：v10 之前客製化品項份數皆為 1，新舊算法結果相同，正式環境既有資料不需轉換。

**驗證結果**

- 以 .NET 9 SDK 容器建置 0 錯誤，`dotnet test` 151 項全數通過。
- 本機 docker 以 curl 建單：$90 品項 x3、每份蛋 x2（$10）→ 小計 $330，另一行 x1 加瓜瓜 → $290，總金額 $620；出單印「菜2 x3 $270 / 加料（每份）：蛋蛋 x2 $60」，金額正確。
- 以 puppeteer-core 驅動 Chrome 操作客製化面板：1 份 $90 → 勾蛋 $100 → 蛋 x2 $110 → 份數 3 $330，開啟面板時份數重設為 1。

---

### [2026-10-08] 新增正式環境維運手冊

**變更內容**

- 新增 `docs/operations.md`：自動運作項目、每週檢查（單行指令＋✅／⚠️ 判讀表）、每月維護（系統更新、清除舊映像檔、帳單）、更新程式、出問題時（網站打不開、從備份還原正式資料庫、整台主機還原）、還原演練、一次性待辦、重要日期。
- `.github/copilot-instructions.md` 7.1 查閱清單加入 `docs/operations.md`，並註明部署或維運方式變更時須同步更新。
- 「目前進度」改正開幕後已過時的敘述（待實測、下一步）；Review 待辦「低 8」註明維運手冊已建立。

**決策原因**

- 系統 2026-10-08 開幕，使用者要開始自行維護主機；檢查步驟原本只在對話中說明，換電腦就看不到，故整理成 repo 內文件。
- 手冊不含主機 IP、網域、密碼（repo 公開）。
- 還原演練改在主機上另開臨時 MySQL 比對筆數，而非把正式備份下載到本機：資料含顧客個資，不離開主機較安全，也不影響正式資料庫。

**驗證結果**

- 還原演練指令已在本機開發環境預演：`mysqldump` → 臨時 `mysql:8.0` 容器（約 11 秒就緒）→ 匯入 → 9 張表筆數與原資料庫一致 → 刪除容器。正式環境尚未執行。
- 「從備份還原正式資料庫」步驟尚未實際執行過，手冊中已標註。

---

### [2026-10-07] 營業日改為 06:00 切換（v9）

**變更內容**

- `Services/TaipeiTime.cs`：新增 `BusinessDayCutoff`（06:00）、`BusinessToday`、`BusinessDateOf`（純函式，06:00 前算前一天）、`BusinessDayStartUtc`。
- `Controllers/OrderController.cs`：`GetNextDailyNumberAsync` 改以營業日為邊界，跨午夜營業單號不再歸零。
- `Controllers/ReportController.cs`、`Views/Report/Index.cshtml`：報表日期區間與「今日／本週／本月」快捷按鈕改用營業日（某日 = 當日 06:00 至隔日 06:00 結帳的訂單）。
- 新增 `docs/prd/v9.md`；`AmountValidationTests` 新增營業日邊界測試（7 項）。

**決策原因**

- 營業時間 17:00–02:00，以 00:00 切日會讓 00:00 後的單號重新從 #1 開始、與晚餐單撞號，且一晚的營收被拆成兩天。
- 使用者決議切換時間為 06:00：打烊後留足緩衝，且早於每日 08:00 自動備份。
- 訂位（顧客指定的實際時間）、支出（手動填日期）、出單列印時間維持日曆日／實際時間，不受影響。
- 不需 Migration；開幕前（資料庫已清空）上線，不會有新舊規則混雜的歷史資料。

**驗證結果**

- 本機以 .NET 9 SDK 容器建置 0 錯誤，`dotnet test` 148 項全數通過。

---

### [2026-10-07] 首頁功能卡片整張可點擊

**變更內容**

- `Views/Home/Index.cshtml`：五張功能卡片的按鈕加上 Bootstrap `stretched-link`，點卡片任何位置都會進入該功能；按鈕保留作為可點擊的提示。登入前首頁的「前往登入」不受影響。
- `wwwroot/css/site.css`：新增 `.dashboard-card:active` 按下時微縮效果。

**決策原因**

- 使用者反映只能點卡片內的按鈕不夠直觀；iPad 上整張卡片比小按鈕好按。
- 用 `stretched-link` 不需額外 JavaScript，且連結仍是單一 `<a>`，鍵盤與螢幕閱讀器行為不變。
- iPad 沒有滑鼠移過的浮起效果，改以按下時的回饋提示可點擊。

**驗證結果**

- 以 puppeteer-core 驅動 Chrome 點擊五張卡片的說明文字與圖示，皆導向正確頁面（訂單、菜單管理、訂位記錄、支出記錄、營收報表）；未登入首頁沒有被延伸的連結。

---

### [2026-10-07] 結帳折扣（v8）

**變更內容**

- 新增 `docs/prd/v8.md`（已定案）。
- `Order` 新增 `DiscountAmount`、`DiscountReason`、`DiscountNote`、`DiscountedByEmployeeId`（Migration `AddOrderDiscount`），以及唯讀的 `AmountDue`（原價 − 折扣，不對應欄位）。`TotalAmount` 維持原價。
- 新增 `Models/Enums/DiscountReason.cs`：熟客、抹零、招待、餐點問題、其他。
- 新增 `Services/OrderDiscount.cs`：
  - 抹零：去掉個位數。
  - 打折：1～9 代表幾折、10～99 代表幾幾折，四捨五入。
  - 折扣檢查：整數、0 以上且小於原價、原因必選、「餐點問題」「其他」需說明、說明最多 100 字。
- `OrderController.Checkout` 新增 `discountedAmount`、`discountReason`、`discountNote` 參數：
  - 先檢查折扣，再以折扣後應收檢查收款金額。
  - 記錄折扣金額、原因、說明與操作者。
  - 成功訊息帶出折扣與應收。
- 結帳視窗：
  - 兩個表單合併為單一表單，新增可收合的折扣區（改收金額、打折、抹零按鈕、原因與說明）。
  - 即時顯示「原價 → 折扣 → 應收」，條件不符時停用送出按鈕；快速金額依折扣後應收重新計算。
  - 改收金額、折數、收款金額只接受整數：輸入小數時提示並停用送出，不默默捨去小數。
- 原本伺服器端的 `CashPayment.QuickAmounts` 已無使用處，連同測試一併移除，改由前端計算。
- 訂單詳情顯示折扣（原因、說明、操作者）與實收；訂單列表金額欄改為實收。
- 營收報表：總營收與通路拆分改用實收，新增「已扣除折扣」；品項、加料排行維持原價。
- 新增 `tests/ManTingEats.Tests/OrderDiscountTests.cs`（25 項）。

**決策原因**

- 使用者決議：
  - 店長、員工都能給折扣，不設上限。
  - 「改收金額」與「打折」都要，並提供抹零。
  - 原因必填，「餐點問題」「其他」需說明。
  - 餐點有問題用整單折扣處理（方案 A），不做單一品項免費。
- 折扣金額要存資料庫（找零不存）：折扣影響實收與營收，需供事後對帳。
- 前端統一換算成「折扣後應收金額」送出，後端只需檢查一個數字與原因，打折、抹零的換算規則與 `OrderDiscount` 一致。
- 品項排行維持原價，才看得出各品項的實際銷售，因此「品項＋加料排行 − 折扣總額 = 總營收」。
- 整數檢查放在前端：原本以 `parseInt` 讀取會把折數 8.5 當成 8（85 折變 8 折），前端換算後送出的已是合法整數，後端擋不到，因此必須在前端擋下（使用者詢問表單檢查時發現）。

**驗證結果**

- Docker 內 .NET 9 SDK `dotnet test`：141 項全數通過（新增 25 項，移除 5 項快速金額舊測試）。
- 本機套用 Migration `AddOrderDiscount` 成功。
- 以 puppeteer-core 驅動本機 Chrome 實際操作結帳視窗（腳本放在暫存資料夾，未加入 repo）：
  - 抹零：$487 → $480，原因自動選「抹零」。
  - 打 9 折：$438；未選原因時停用，選「熟客」後收 $500 找零 $62。
  - 餐點問題：未填說明時停用；金額超過原價時停用；取消折扣後回到原價且不送出折扣。
  - 整單招待：應收 $0，收 $0。
  - 重新打開視窗會重置。
  - 報表：原價合計 $1,948、折扣 $543、總營收 $1,405。
  - 小數：折數 8.5、改收 450.5、收款 500.5 皆停用送出並提示；改為整數後正常結帳。
- 測試建立的「E2E折扣測試品」已下架；開發資料庫留有數張測試訂單。
- 2026-10-07 已部署到正式環境（見「正式環境主機與網域」段落）。

---

### [2026-10-07] 帳號與權限管理（v7）

**變更內容**

- 新增 `docs/prd/v7.md`（已定案）。
- `Employee` 新增 `IsActive`、`SecurityStamp`；Migration `AddEmployeeActiveAndSecurityStamp`：既有帳號預設啟用，並以 `UUID()` 補上安全戳記。
- 新增 `Models/Enums/AppRoles.cs`（`[Authorize(Roles)]` 用的角色字串）。
- 新增 `Services/EmployeeSession.cs`：建立登入身分（含安全戳記），並於 `Program.cs` 的 `OnValidatePrincipal` 每次請求檢查帳號仍啟用、戳記一致。
- `AccessDeniedPath` 改為新的 `Account/AccessDenied`「沒有權限」頁。
- `MenuController`、`ExpenseController`、`ReportController` 改為 `[Authorize(Roles = AppRoles.Manager)]`；訂單、訂位維持登入即可使用。
- `AccountController.Login`：密碼正確但帳號停用時顯示「此帳號已停用，請洽店長」，改用 `EmployeeSession.CreatePrincipal`。
- 新增 `EmployeeController`（店長限定）與 `Views/Employee/*`：
  - 帳號列表、新增員工、重設員工密碼、停用／啟用員工。
  - 變更自己的密碼：需輸入目前密碼，完成後以新戳記重新簽發目前裝置的 Cookie。
- 新增 `Models/Commands/EmployeeCommands.cs`。三個表單需要 `[Compare]`，而 MVC 不接受 positional record 的屬性驗證，故改用一般 class。
- 導覽列與首頁卡片：員工看不到菜單管理、支出記錄、營收報表、帳號管理。
- 新增測試 `AccountTestHost.cs`、`AccountPermissionTests.cs`（25 項）。

**決策原因**

- 使用者決議：
  - 員工只能用訂單與訂位，可以作廢已結帳訂單。
  - 只有店長能設定密碼，員工不能自行修改。
  - 系統只有一個店長，不能新增店長。
- 帳號不提供刪除：歷史訂單記錄了開單與作廢的操作者，刪除會使紀錄失去對象。店長帳號也不能停用。
- 安全戳記：讓重設密碼與停用立即對已登入的裝置生效（離職員工的 iPad 不會保持登入）。代價是每次請求多一次以主鍵查詢，單店使用量可忽略。
- 停用訊息只在密碼正確時顯示，避免未知密碼的人探測帳號狀態。
- `IsActive` 不在 EF 模型設 `HasDefaultValue(true)`：bool 的 CLR 預設值 false 會被 EF 視為「未設定」，導致停用無法寫入。既有資料的預設值只在 Migration 中設定。

**驗證結果**

- Docker 內 .NET 9 SDK `dotnet test`：121 項全數通過（新增 25 項）。
- 突變檢查：移除「停用帳號擋登入」與「菜單管理店長限定」，對應測試皆失敗；檢查後已還原。
- 本機套用 Migration：admin 為啟用、戳記 32 字。
- 以 curl 走完整流程：
  - 店長：導覽列 6 項；新增員工成功；重複帳號（不分大小寫）與密碼太短被擋。
  - 員工：導覽列只有訂單與訂位；進入菜單、支出、報表、帳號管理皆導向「沒有權限」。
  - 重設員工密碼後，員工原本的登入立即失效，舊密碼不能登入、新密碼可以。
  - 停用後，員工原本的登入立即失效；正確密碼顯示「已停用」，錯誤密碼只顯示「帳號或密碼錯誤」。
  - 店長不能停用自己。
  - 店長改密碼：目前密碼錯誤會被擋；改完目前裝置保持登入，其他裝置的舊密碼失效。
- 開發資料庫：admin 密碼已還原為 `123`；留有測試帳號 `staff1`（已停用）。
- 2026-10-07 已部署到正式環境，店長已更換初始密碼（見「正式環境主機與網域」段落）；所有裝置需重新登入一次。

---

### [2026-10-07] MySQL 健康檢查，web 等資料庫就緒才啟動

**變更內容**

- `docker-compose.yml`、`docker-compose.prod.yml`：
  - db 新增 `healthcheck`：以網站使用的帳號、經 TCP（`-h 127.0.0.1`）對 `ManTingEatsDb` 執行 `SELECT 1`。
  - 健康檢查參數：`start_period` 120 秒、`start_interval` 2 秒，之後每 10 秒檢查一次。
  - web 的 `depends_on` 改為 `condition: service_healthy`。

**決策原因**

- 原本 `depends_on` 只等 db 容器啟動，不等 MySQL 可連線；web 啟動時立即執行 `MigrateAsync()`（只試一次），在 Mac 上兩次出現 `Unable to connect to any of the specified MySQL hosts` 後退出，需手動重啟。正式環境雖有 `restart: unless-stopped` 會自動重試，但會留下錯誤紀錄。
- 不用 `mysqladmin ping`：MySQL 首次初始化時會先啟動只接受 socket 的暫時伺服器（`port: 0`），socket 版 ping 會在此時誤判就緒；改走 TCP 並實際用應用程式帳號查詢，才代表帳號與資料庫都已建立。
- 密碼以 `$$` 取用容器內環境變數，不寫進 compose 指令。
- 已知限制：VPS 重開機時由 Docker daemon 依 restart policy 重啟容器，**不套用** `depends_on` 條件；此情況仍由 web 的 `restart: unless-stopped` 自動重試，最終會正常啟動。健康檢查主要改善 `docker compose up`（部署、更新）時的啟動順序。

**驗證結果**

- 現有開發資料庫：`docker compose down` 後 `up -d`，db Healthy 後 web 才啟動，登入頁 200、無錯誤。
- 全新資料卷（首次初始化，獨立專案名稱 `mte-healthtest`）：日誌可見暫時伺服器 `port: 0` 階段，健康檢查等到正式伺服器才通過；7 個 Migration 套用成功、無錯誤。
- 正式環境設定（假密碼、僅 web＋db，專案 `mte-prodtest`）：同樣等 db Healthy 才啟動 web，web 重啟次數 0、無錯誤。
- 反向檢查：健康檢查指令以正確密碼結束碼 0、錯誤密碼結束碼 1。測試用容器、映像與資料卷皆已清除，開發環境已恢復。
- **正式環境需在 VPS 執行一次更新指令才會套用**（見「正式環境主機與網域」段落）。

---

### [2026-10-06] 訂單、支出與訂位列表分頁

**變更內容**

- 新增 `Models/PagedList.cs`（`PagedList<T>` 與非泛型 `IPagination`）：每頁 20 筆，頁碼超出範圍時夾回第一頁／最後一頁。
- 新增 `Views/Shared/_Pagination.cshtml`：Bootstrap 分頁列（上一頁／頁碼／下一頁，目前頁前後各 2 頁），換頁時保留其他查詢參數；只有一頁時不顯示。
- `OrderController.Index`：改為分頁，排序改為**未結帳訂單優先**，其餘依建立時間新到舊。
- `ExpenseController.Index`：改為分頁；支出總額改以 `SumAsync` 加總所有符合條件的資料（非僅目前頁）。`ExpenseSearchViewModel.Results` 改為 `PagedList<Expense>`。
- `ReservationController.Index`：改為分頁；未指定姓名與日期時**只列今天以後**的訂位（依時段先後），畫面提示「查詢過去的訂位請輸入姓名或選擇日期」；只依姓名查詢時涵蓋過去訂位、最近的排前面。`ReservationSearchViewModel` 新增 `UpcomingOnly`，`Results` 改為 `PagedList<Reservation>`。
- 新增 `PaginationTests`（6 項）、`ReservationControllerTests` 新增列表篩選測試（3 項）。

**決策原因**

- 處理 Review 待辦「低 5」：資料逐年累積後一次載入全部會越來越慢。選擇分頁而非預設日期範圍，不改變使用者目前的查詢習慣。
- 訂位原本由舊到新全部列出，一年後打開會先看到一年前的訂位；使用者選擇（2026-10-06）預設只顯示今天以後＋分頁。依姓名查詢仍涵蓋過去，因為顧客請求刪除個資時要找得到舊資料。
- 訂單原本只依建立時間排序；分頁後忙碌時較早開的未結帳單會被擠到第二頁而漏結帳，故未結帳單一律置頂。
- 排序最後加上 `Id`，確保同時間的資料換頁時不重複、不遺漏。
- Razor 注意：`@page` 是指令保留字，迴圈變數不可命名為 `page`。

**驗證結果**

- `dotnet test`：96 項全數通過。
- 本機 MySQL 暫時插入 25 筆測試支出驗證：第 1 頁 20 筆、第 2 頁 7 筆，兩頁的支出總額皆為全部加總；加上分類條件換頁時條件保留。測試資料驗證後已刪除。
- 本機以 curl 確認訂位列表：預設顯示今天以後的訂位與提示文字；依姓名查詢、依過去日期查詢皆正常。

---

### [2026-10-06] 正式環境主機與網域選定：Vultr 東京 + Cloudflare .com

**決策內容**

- VPS：Vultr 東京 Regular Cloud Compute 2GB（1 vCPU / 2GB，約 $10／月）。
- 網域：Cloudflare Registrar `.com`（約 $10.46／年，續約不漲）。

**決策原因**

- 使用者以 CP 值為主要考量。2026-10 比價（2GB、亞洲機房）：Vultr $10 最低；Lightsail 東京 $12（2 vCPU）、DigitalOcean 僅新加坡 $12、Linode $12；GCP 台灣 e2-small $14.16 且流量另計；Hetzner 2026 年兩次漲價後新加坡最低 €15.49，已不划算。
- 記憶體選 2GB：MySQL 8 + ASP.NET + Caddy 在 1GB 上吃緊，尖峰卡頓風險不值得省下的 $5。
- 東京距台灣延遲約數十毫秒，點餐操作無感。
- 網域僅供店員使用、顧客看不到，不需 .tw；Cloudflare 為成本價且續約不漲。
- 先前的對話曾討論過主機選擇但未記錄於 repo，換電腦後無從查起，故本次明確記錄。

**部署時待辦（程式碼不需修改）**

1. Cloudflare 註冊網域；DNS 新增 A 記錄指向 VPS IP，**proxy 關閉（灰色雲）**。
2. Vultr 建立 Ubuntu LTS 主機；防火牆只開 22、80、443；安裝 Docker；建議加 2GB swap（在主機上 `docker compose build` 執行 `dotnet publish` 較吃記憶體）。
3. `git clone` 後依 `.env.example` 建立 `.env`：`DOMAIN`、`ACME_EMAIL`、DB 兩組密碼、`SEED_ADMIN_PASSWORD` 皆用強密碼。
4. `docker compose -f docker-compose.prod.yml up -d --build`；確認 Caddy 取得憑證、以網域登入、iPad 出單回呼正常。
5. 系統目前**沒有改密碼功能**：admin 密碼即 `.env` 的 `SEED_ADMIN_PASSWORD`，只在第一次啟動（資料庫無任何員工）時建立，之後改 `.env` 不會生效，第一次啟動前務必設為強密碼。crontab 排程 `scripts/backup-db.sh`（時間部署後再討論；異地備份仍待處理，見 Review 待辦「低 7」）。
6. 上線前完成：隱私權政策聯絡資訊。

---

### [2026-10-06] 列表頁排版一致性調整

**變更內容**

- 菜單管理：「新增品項／新增加料」按鈕由分頁內移到標題列右側（與訂單、訂位、支出一致），依目前分頁切換顯示（`Views/Menu/Index.cshtml` 內的 script）。
- 菜單管理：網址帶 `#addons` 時直接開啟加料分頁；`MenuController` 新增／編輯／上下架加料後導回 `/Menu#addons`，加料表單的「取消」也回到加料分頁。切換分頁時以 `history.replaceState` 更新網址，重新整理仍停在同一分頁。
- 訂單、菜單、訂位列表的操作欄標題由空白統一為「操作」；各列表操作按鈕加 `text-nowrap`，iPad 窄畫面不換行。
- 營收報表「查詢」按鈕改為 `btn-outline-primary`，與其他頁的查詢按鈕一致。

**決策原因**

- 使用者發現菜單管理的新增按鈕位置與其他頁不同：原因是菜單有兩個分頁、各自需要不同的新增按鈕，當初放在分頁內。改為標題列按鈕隨分頁切換。
- 原本處理完加料一律回到「品項」分頁，需再手動切換，一併改善。

**驗證結果**

- `dotnet test`：87 項全數通過。
- 本機以 curl 確認：標題列有兩個按鈕（加料按鈕預設隱藏）、加料上下架後導向 `/Menu#addons`、加料表單取消連結為 `/Menu#addons`。分頁切換的前端效果需在瀏覽器確認。

---

### [2026-10-06] 表單欄位名稱改為中文

**變更內容**

- 訂位、支出、菜單品項、加料、建立訂單的 Command 加上 `[property: Display(Name = ...)]`，表單標籤由英文屬性名（`CustomerName`、`Date`、`Price`、`Channel` 等）改為中文。
- 已在畫面手寫中文的標籤（開放加料、加價、桌號）外觀不變，但預設錯誤訊息中的欄位名也會變成中文。

**決策原因**

- 使用者測試訂位編輯頁時發現欄位名稱是英文；檢查後所有用 `<label asp-for>` 空標籤的表單都有同樣問題。
- 注意：record 主建構式參數上的 `[Display]` **必須加 `property:` 目標**，否則 MVC 讀不到、標籤仍顯示英文（第一次未加時實測無效）；驗證屬性則不需要。之後新增 Command 請照此寫法。

**驗證結果**

- `dotnet test`：87 項全數通過。
- 本機以 curl 檢查支出、菜單、加料、訂單、訂位的新增與編輯頁，標籤皆為中文；訂位編輯送出錯誤資料時中文錯誤訊息正常顯示。

---

### [2026-10-06] 訂位新增編輯與刪除

**變更內容**

- `ReservationController` 新增 `Edit`（GET／POST）與 `Delete`（POST），作法與支出模組一致；新增 `UpdateReservationCommand`、`Views/Reservation/Edit.cshtml`，列表每筆加上「編輯」「刪除」按鈕（刪除前跳確認）。
- 訂位時間檢查抽成 `ValidateReservedAt`，新增與編輯共用。
- `OrderControllerTestHost.NullTempDataProvider` 改為 `internal`，供其他 Controller 測試共用。
- 新增 `ReservationControllerTests`（6 項）。

**決策原因**

- 處理 Review 待辦：隱私權政策承諾顧客可請求刪除個資，訂位含姓名與電話，必須能刪除或更正。
- 刪除為直接刪除、不留紀錄（不做軟刪除），才符合「刪除個資」的承諾。
- 編輯時**只有改了時段**才檢查「不可早於現在」：已過的訂位仍要能更正姓名、電話。

**驗證結果**

- `dotnet test`：87 項全數通過。
- 本機以 curl 實測：編輯頁帶出原資料；改到過去時段會被擋下；正常編輯後列表顯示新資料；刪除後列表不再出現（測試資料已刪除）。

---

### [2026-10-06] 營收報表排行拆分品項與加料

**變更內容**

- `ReportController.Index`：額外載入訂單品項的加料，新增「加料銷售排行」，依下單當下的加料名稱快照（`OrderItemAddOn.AddOnName`）分組，金額為 `UnitPrice × Quantity`，與 `OrderController.ComputeTotal` 算法一致。
- `ReportViewModel` 新增 `AddOnSales` 與 `AddOnRanking`。
- `Views/Report/Index.cshtml`：品項排行標題註明「不含加料」，下方新增加料排行表。
- 新增 `ReportControllerTests`（2 項）：品項與加料分開計算、兩張排行相加等於總營收；未結帳與作廢訂單的加料不計入。

**決策原因**

- 處理 Review 待辦「低 4」：原本品項排行只算品項本身，加料金額沒有出現在任何排行。使用者決定（2026-10-06）**品項與加料分開排行**，而不是把加料併入品項金額。
- 用名稱快照分組，加料日後改名或停用時，歷史資料仍對得上當時的金額。

**驗證結果**

- `dotnet test`：81 項全數通過。

---

### [2026-10-05] 桌號限制最多 10 個字

**變更內容**

- `OrderLimits` 新增 `MaxTableNumberLength = 4`，`CreateOrderCommand.TableNumber` 長度上限由 20 改為 10（錯誤訊息「桌號最多 10 個字」，數字取自常數）。
- `Views/Order/Create.cshtml`：桌號輸入框加上 `maxlength`，直接打不進第 11 個字。
- `AmountValidationTests` 新增桌號長度測試。

**決策原因**

- 使用者實測可輸入 `111111111` 後提出；決議只限制長度、中英數皆可，上限 10 個字（日後可直接改常數）。
- 資料庫欄位維持 20，放寬上限不需 Migration。

**驗證結果**

- `dotnet test`：79 項全數通過。
- 本機以 curl 驗證：輸入框有 `maxlength="10"`；送出 11 個字被擋下，10 個字與中文桌號可建立訂單。

---

### [2026-10-05] 辣度改為數字 0～6

**變更內容**

- 移除 `Models/Enums/SpiceLevel.cs`（五級中文辣度）與對應的 `ToDisplayText`。
- `OrderItem.SpiceLevel`、`AddOrderItemCommand.SpiceLevel` 改為 `int?`；`OrderLimits` 新增 `MinSpiceLevel = 0`、`MaxSpiceLevel = 6`、`DefaultSpiceLevel = 1`，Command 加上 0～6 範圍驗證。
- 點餐畫面辣度按鈕改為 0～6，預設選 1；訂單詳情與出單改為顯示「辣度：數字」。
- `docs/prd/v4.md`、`BRIEFING.md`、PassPRNT 測試頁同步改為數字辣度。
- 測試：`OrderControllerTests` 改用數字辣度，`AmountValidationTests` 新增辣度範圍測試。

**決策原因**

- 使用者要求辣度不用中文，改為 0～6；預設值由使用者選定為 1（沿用原「微辣」的位置）。
- 原列舉在資料庫本來就存成整數，改為 `int?` 後欄位型別不變，**不需 Migration**（`dotnet ef migrations has-pending-model-changes` 確認無變更）。
- 已存在的辣度資料（原 0～4 對應不辣～大辣）會直接顯示為數字 0～4；目前尚未上線，只有開發測試資料受影響。

**驗證結果**

- Docker 內 .NET 9 SDK `dotnet test`：74 項全數通過。
- 本機以 curl 驗證：點餐畫面辣度選項為 0～6 且預設 1；送出辣度 6 正確存檔、未選辣度存為 1、送出 7 被擋下（「辣度需介於 0 到 6」）；出單顯示「辣度：6」「辣度：1」。

---

### [2026-10-05] 出單印出品項與加料金額

**變更內容**

- `Views/Order/_Ticket.cshtml`：
  - 品項行改為「品名｜數量｜金額」，金額為單價 x 數量，30px 粗體靠右。
  - 同一品項的所有加料合併一行，右側印加料總價，不加「+」號。
  - 每種加料以不換行的 span 包住，過長時只在頓號後換行。
- `docs/prd/v5.md`：修訂第 4 節版面表與第 6 節決議 3（原「不印單價／小計」）。

**決策原因**

- 使用者要求出單上每個品項都要看得到金額。
- 數量大於 1 印總價、加料只印總價，皆不印單價，節省 58mm 紙寬。
- 加料名稱先以 `HtmlEncoder` 編碼再組成一行輸出：避免 Razor 排版的換行在頓號前後產生多餘空白，也確保店員輸入的名稱不會被當成 HTML。

**驗證結果**

- 以 headless Chrome 在 384px（58mm 可印寬度）產生示意圖，經使用者確認版面。
- 本機建立實際訂單，把網站產生的出單 HTML 轉成圖片：品項金額、加料總價（蛋蛋 x5 + 瓜瓜 x6 = $1250）、總金額 $1380 皆正確，換行位置正常。
- 2026-10-05 使用者以 iPad + 印表機實際列印，確認新出單格式（品項金額、加料總價、數字辣度）沒問題。

---

### [2026-10-05] 補上 OrderController 測試（review 低 1）

**變更內容**

- 測試專案新增 `Microsoft.EntityFrameworkCore.Sqlite` 套件（僅測試使用）。
- 新增 `tests/ManTingEats.Tests/OrderControllerTestHost.cs`：SQLite 記憶體資料庫＋測試用菜單／加料、已登入使用者、TempData、產生回呼網址的假 `IUrlHelper`；每次動作用新的 DbContext 模擬獨立請求。
- 新增 `tests/ManTingEats.Tests/OrderControllerTests.cs`（33 項）：
  - 建立訂單：內用未填桌號、每日流水號遞增、同桌未結帳提醒（含桌號去空白）。
  - 金額計算與客製化：一般品項小計、客製化數量鎖 1 與加料計價、辣度預設小辣、不支援加料時忽略加料、停用加料／下架品項被擋、改價不影響已點品項、移除品項重算總額。
  - 狀態轉換：已結帳／作廢訂單不可加點或出單、未出過單取消即作廢、結帳（成功、待出單擋下、未付或金額不足、空訂單、重複結帳）、作廢（記錄原因與操作者、不可重複作廢）。
  - 出單：全單／加點單內容、確認出單時不先標記、失敗與成功回呼、只標記送印的品項、作廢不可補印、補印不帶品項 ID。

**決策原因**

- 選 SQLite 記憶體資料庫而非 EF InMemory：會檢查外鍵與連動刪除，較接近 MySQL 實際行為，且不需外部資料庫即可在任何電腦執行。

**驗證結果**

- Docker 內 .NET 9 SDK `dotnet test`：70 項全數通過（新增 33 項）。
- 突變檢查：暫時移除「客製化數量鎖 1」與「待出單擋下結帳」兩條規則，對應測試皆失敗，確認測試有效；檢查後程式已還原。

---

### [2026-10-04] 結帳收款與找零

**變更內容**

- 新增 `docs/prd/v6.md`（已定案）；`docs/prd/mvp.md` 註明找零改由 v6 提供。
- 新增 `Services/CashPayment.cs`：快速金額計算（下一個整百、$500、$1000 中大於應收者）、收款金額檢查（必填、整數、不小於應收、上限 $100,000）。
- `OrderController.Checkout` 新增 `receivedAmount` 參數，檢查不通過擋下結帳；成功訊息顯示「收 $X，找零 $Y」。收款金額不寫入資料庫。
- `Views/Order/Details.cshtml`：結帳按鈕改為開啟結帳視窗（取代原本的 confirm 對話框），含「收剛好」、快速金額按鈕、手動輸入與即時找零顯示；金額不足時停用「確認結帳」；送出後停用按鈕防止連點。
- 新增 `tests/ManTingEats.Tests/CashPaymentTests.cs`。

**決策原因**

- 使用者決議：必須「收剛好」或輸入收款金額其中之一才能結帳；收款與找零只在畫面計算、不存資料庫；需要快速金額按鈕。
- 後端仍檢查收款金額，防止繞過結帳視窗直接送出；不需 Migration。
- 防連點：第二次送出會因訂單已結帳而顯示錯誤，蓋掉含找零的成功訊息。

**驗證結果**

- Docker 內 .NET 9 SDK：`dotnet build` 成功，`dotnet test` 37 項全數通過（新增 10 項）。
- 本機以 curl 驗證：應收 $280 的快速金額為 $300／$500／$1000；未帶金額與金額不足（還差 $80）被擋下；收 $500 顯示找零 $220；收剛好顯示找零 $0。
- 使用者以 iPad 透過 Cloudflare 快速通道實測結帳視窗，回報測試通過。

---

### [2026-10-04] 出單列印改為 iPad + PassPRNT，移除 LAN 直連印表機

**變更內容**

- 新增 `docs/prd/v5.md`（已定案），取代 v3 的連線方式、結帳補印與失敗處理。
- `OrderController`：
  - `ConfirmPrint`／`Reprint` 不再由伺服器列印，改回傳 `Print` 頁面，由前端開啟 `starpassprnt://` 列印。
  - 新增 `PrintResult`（GET，接收 `passprnt_code`／`passprnt_message`）與 `MarkPrinted`（POST，含 Anti-Forgery），只標記送印當下記錄的品項 ID。
  - `Checkout` 移除結帳前自動補印，改為有待出單品項時擋下結帳。
  - 列印結果寫入應用程式日誌。
- 新增 `Views/Order/Print.cshtml`、`PrintSucceeded.cshtml`、`_Ticket.cshtml`（58mm 出單版面，字級同測試頁定案值，不印單價／小計），`Models/PrintTicketViewModel.cs`、`PrintSucceededViewModel.cs`。
- 新增 `Services/OrderTicket.cs`（待出單判斷、全單／加點判斷、標記已出單、品項 ID 序列化）與 `tests/ManTingEats.Tests/OrderTicketTests.cs`。
- `Views/Order/Details.cshtml`：有待出單品項時停用結帳按鈕並顯示提示。
- 移除 `LanReceiptPrinterService`、`IReceiptPrinterService`、`PrinterOptions`、`appsettings*.json` 的 `Printer` 區塊、Big5 編碼註冊與 `System.Text.Encoding.CodePages` 套件。

**決策原因**

- 主機將在雲端、店內無法讓印表機上網，伺服器無法直連印表機；改由接著印表機的 iPad 透過 PassPRNT 列印，並以回呼得知成功與否。
- 使用者決議：結帳不補印（以每次確認訂單的出單為準，加點單底部印累加總金額）；未成功一律人工重印；出單不印單價。
- 回呼為 GET，為避免 GET 修改資料，改由自動送出的 POST 標記已出單。
- 只標記送印當下的品項 ID，避免列印期間加點的品項被誤標為已出單。
- 出單時間改用 `TaipeiTime.Now`（舊程式用 `DateTime.Now`，在 UTC 容器中會差 8 小時）。

**驗證結果**

- 以 Docker 內 .NET 9 SDK `dotnet build` 成功，`dotnet test` 27 項全數通過（新增 7 項）。
- 本機以 curl 走完整流程：待出單時結帳被擋、全單內容正確（含辣度／加料／備註，備註中的 HTML 被編碼）、失敗回呼顯示警告且品項維持待出單、成功回呼標記已出單、加點單僅列新品項且總金額累加、補印不改變出單狀態、未帶 Anti-Forgery Token 的 `MarkPrinted` 回 400。
- iPad + 實體印表機實機測試通過（使用者回報；伺服器日誌兩次 `SUCCESS`，回呼時登入狀態保留）。測試中的 `E004`（`ERROR_GETPORT_FAILURE`）為印表機連線問題，處理後正常。

---

### [2026-10-04] PassPRNT 測試頁改為 58mm 紙寬並放大品項字級

**變更內容**

- `wwwroot/dev/passprnt-test.html`：
  - PassPRNT 紙寬參數 `size=3`（80mm）改為 `size=2`（58mm）。
  - 全單版面整體縮小以符合 58mm 可印寬度（約 48mm／384 dots），並加上 `word-break:break-all` 避免長字串被裁切。
  - 新增 `itemRow`：品名／數量 36px 粗體，數量固定靠右、品名過長於左欄換行；新增長品名範例測試換行。
  - 新增 `detailRow`：辣度／加料／備註 30px，內縮於品名下方。

**決策原因**

- 實測發現時間那行右側被切掉：店內實際用 58mm 紙，原測試頁依 80mm 排版。
- 品名、數量與客製化內容是廚房製作時最需要一眼看清的資訊，依使用者要求放大；其餘資訊維持小字以免整張過長。
- 新電腦首次 `docker compose up` 時，本機 Mac 已安裝的 MySQL 佔用 3306，使用者選擇停用本機 MySQL（不改專案設定）。另觀察到首次啟動 MySQL 初始化較慢，web 的自動 Migration 會先失敗，重啟 web 即可；尚未加 healthcheck。

**驗證結果**

- 使用者以 iPad + PassPRNT 實測：時間那行完整印出、會自動切紙，最終字級已確認可用。
- Safari 每次跳確認視窗、印完回到同一分頁（使用者回報）；「加入主畫面」模式尚未測。
- 測試完成後已移除 Cloudflare 快速通道容器。

---

### [2026-10-01] 交接準備：CLAUDE.md、測試菜單匯入腳本、PassPRNT 測試頁

**變更內容**

- 新增根目錄 `CLAUDE.md`：引導 Claude Code 先讀本檔「目前進度」與 `.github/` 規範，並記錄本機開發指令、Cloudflare 快速通道用法與注意事項。
- 新增 `scripts/dev-data/menu-seed.sql`（6 筆測試品項、2 筆加料）與 `import-menu-seed.sh`（`INSERT IGNORE`，可重複執行）。
- 新增 `wwwroot/dev/passprnt-test.html`：PassPRNT 出單實測頁（簡單中文、模擬全單兩種測試；自動判斷列印結果與是否開新分頁）。
- `Program.cs`：非 Development 環境下 `/dev` 路徑一律回 404。
- `.github/BRIEFING.md`：出單列印模組狀態更新為 PassPRNT 方向，並修正兩處換行黏行。

**決策原因**

- 開發者需在兩台電腦間切換，Claude Code 對話不會同步，進度改以 repo 內文件交接。
- repo 為公開：資料庫只匯出無個資的菜單／加料，不匯出訂單、訂位、員工。
- 測試頁需納入版控以便在家延續測試，但不應出現在正式環境，故以環境判斷封鎖。

**驗證結果**

- 匯入腳本於現有資料庫重複執行，筆數不變。
- Development 環境 `/dev/passprnt-test.html` 回 200；以 Production 環境啟動同一 image，`/dev` 回 404、登入頁回 200。

---

### [2026-09-30] 取消作廢通知列印

**變更內容**

- `OrderController.Void`：作廢後不再列印作廢通知，查詢簡化為 `FindAsync`（不再需要載入品項）。
- `IReceiptPrinterService`／`LanReceiptPrinterService`：移除 `PrintVoidNoticeAsync` 與 `BuildVoidTicket`。
- `docs/prd/v3.md`、`docs/prd/v4.md`：同步更新規格，作廢訂單改為不列印。

**決策原因**

- 使用者表示作廢時直接在原出單紙本上手動打叉即可，不需另印一張；同時解決「作廢已結帳訂單仍印出『請立即停止製作』」的語意問題（review 低 3）。
- 作廢仍保留操作者與原因的稽核紀錄，不受影響。

**驗證結果**

- `dotnet build` 成功，`dotnet test` 通過。

---

### [2026-09-30] 首頁卡片按鈕對齊、導覽列順序調整、補齊隱私權政策

**變更內容**

- `wwwroot/css/site.css`：`.dashboard-card .card-body` 改為直向 flex，按鈕以 `margin-top: auto` 貼齊卡片底部；新增 `.privacy-content` 長文排版樣式。
- `Views/Shared/_Layout.cshtml`：導覽列順序改為與首頁卡片一致（首頁 → 訂單 → 菜單管理 → 訂位記錄 → 支出記錄 → 營收報表）。
- `Views/Home/Privacy.cshtml`：依《個人資料保護法》補齊隱私權政策，內容依系統實際行為撰寫（蒐集資料類別、利用方式、Cookie、當事人權利、資料安全、聯絡方式、政策修訂）；店家名稱為「香港爆辣冷麵」。

**決策原因**

- 首頁卡片說明文字行數不同，導致按鈕高低不一。
- 隱私權政策僅寫系統實際蒐集的資料與實際使用的 Cookie（無追蹤／分析工具），避免與實際行為不符。

**驗證結果**

- Docker 重建後頁面正常回應 200。
- 待辦：聯絡電話與信箱仍為佔位文字（`Privacy.cshtml` 頂端常數）；訂位資料目前無刪除功能，當事人請求刪除時需直接操作資料庫；正式上線前建議由熟悉個資法者審閱。

---

### [2026-09-30] 表單欄位限制：金額整數化與上限、訂位／支出日期範圍、桌號去空白、品項名稱不重複

**變更內容**

- 新增 `Models/Validation/WholeAmountAttribute.cs`：金額需為整數。
- 金額上限（皆需整數）：品項售價 1～100,000；加料加價 0～10,000（開放 0 元免費加料）；支出金額 1～10,000,000。對應 View 的輸入框改為 `type="number" step="1"`。
- 訂位：人數 1～50；`ReservationController.Create` 檢查訂位時間不可早於現在、不可超過一年後（以台灣時間比對）。
- 支出：`ExpenseController` 新增／編輯時日期不可晚於今天（台灣時區）。
- `OrderController.Create`：桌號去除前後空白。
- `MenuController.Create`／`Edit`：品項名稱去除前後空白，且不可與其他品項重名（含已下架）。
- `Services/TaipeiTime.cs` 新增 `Now`。
- 新增 `tests/ManTingEats.Tests/AmountValidationTests.cs`：驗證上述上下限、整數規則與 `TaipeiTime` 換算。

**決策原因**

- 資料庫金額欄位為 `decimal(10,2)`，原上限 `double.MaxValue` 超過即存檔失敗（500）。
- 台幣不收小數，且出單以 F0 列印，允許小數會造成畫面與出單金額不一致。
- 營收報表品項排行以名稱分組，同名品項會被合併；僅於應用層檢查、不加資料庫唯一索引，避免既有重複資料使啟動時的 Migration 失敗。
- Command 為 positional record，驗證屬性掛在建構子參數上；測試需比照 MVC 讀取參數屬性，`Validator.TryValidateObject` 會漏掉。

**驗證結果**

- `dotnet build` 成功。
- 既有資料若有小數售價或重名品項，編輯該筆時需一併修正才能儲存。

---

### [2026-09-30] 點餐數量加上限、印表機寫入逾時

**變更內容**

- `Models/Commands/OrderCommands.cs`：新增 `OrderLimits.MaxQuantity = 99`，`AddOrderItemCommand.Quantity` 與 `AddOnSelectionCommand.Quantity` 改為 `Range(1, 99)`。
- `Views/Order/Details.cshtml`：品項與加料數量輸入框加上 `max`，「＋」按鈕不會超過上限。
- `Services/LanReceiptPrinterService.cs`：`TimeoutMs` 由僅限連線階段改為涵蓋連線＋寫入＋Flush 整段。

**決策原因**

- 原本數量上限為 `int.MaxValue`，極端值會使金額超出 `decimal(10,2)`，存檔時資料庫報錯導致 500。
- 印表機卡紙或緩衝區滿時，寫入可能無限等待，出單／結帳頁面會一直轉圈。

**驗證結果**

- `dotnet build` 成功，`dotnet test` 通過；尚未連接實體印表機驗證逾時行為。

---

### [2026-09-30] 登入防暴力破解強化、訂單詳情頁 JS 錯誤修正、新增 .dockerignore

**變更內容**

- `AccountController.Login`：失敗次數鎖定的 key 改為「正規化帳號（Trim + 大寫）＋來源 IP」；POST 套用 `[EnableRateLimiting("login")]`。
- `Program.cs`：註冊 `AddRateLimiter`，登入端點依來源 IP 限制每分鐘 10 次，超過回傳 429 與中文訊息；`UseRateLimiter()` 置於 `UseRouting()` 之後。
- `Views/Order/Details.cshtml`：`#customizeForm` 不存在時（已結帳／作廢、無上架品項）略過事件綁定，避免 TypeError 中斷後續「防重複送出」腳本。
- 新增 `.dockerignore`：排除 `bin/`、`obj/`、`.env`、`backups/`、`.git/`、`tests/` 等。

**決策原因**

- MySQL collation 不分大小寫（且不分重音），原本以原始輸入當 key，可用 `Admin`／`ADMIN` 等變化各取得 5 次嘗試；加上 IP 維度可避免外部攻擊者故意輸錯把店內管理者鎖住。總嘗試量改由 IP 限流把關。
- 未排除本機 `obj/` 時，`COPY . ./` 會以含 Windows 路徑的 `project.assets.json` 覆蓋容器內 restore 結果。

**驗證結果**

- `dotnet build` 成功，`dotnet test` 通過；`docker build` 成功，image 內容僅含 publish 產物。
- 限流與鎖定尚未實際啟動網站驗證（需資料庫）。

---

### [2026-09-30] 啟動時自動套用 Migration、修正營收報表時區偏差與作廢訂單補印問題

**變更內容**

- `Program.cs`：種子帳號建立前呼叫 `db.Database.MigrateAsync()`，啟動時自動套用尚未執行的 Migration。
- 新增 `Services/TaipeiTime.cs`：集中處理台灣時區「今天」與「台灣日期 → UTC 邊界」換算；`OrderController.GetNextDailyNumberAsync` 改用此 helper。
- `ReportController`：已結帳訂單查詢改以 UTC 邊界比對 `CompletedAt`（原本以本地日期直接比對 UTC 欄位，台灣時間 00:00–08:00 結帳的訂單會被算到前一天）；支出 `Expense.Date` 為台灣日期，維持原比對方式。`Views/Report/Index.cshtml` 快捷日期按鈕改用 `TaipeiTime.Today`。
- `OrderController.Reprint`：已作廢訂單拒絕補印；`ConfirmPrint`：僅允許 `Open` 狀態訂單出單。`Views/Order/Details.cshtml` 作廢訂單不再顯示「補印出單」按鈕。

**決策原因**

- 正式環境 runtime image 不含 SDK／`dotnet-ef`，無法手動執行 `database update`；單店單一 web 實例，啟動時自動 Migrate 最簡單且不易遺漏。替代方案（idempotent SQL script、migration bundle）需額外部署步驟，暫不採用。
- 作廢訂單補印「全單」可能讓廚房誤以為需要製作，後端與前端雙重阻擋。
- 伺服器與資料庫待客戶測試完成後才購買；若改用雲端代管 MySQL，應用程式帳號需具備 CREATE／ALTER 權限才能執行 Migration。

**驗證結果**

- `dotnet build` 成功（0 警告 0 錯誤），`dotnet test` 通過。
- 尚未連線資料庫實際啟動驗證，建議確認：程式可正常啟動（本機已是最新 schema，Migrate 應無動作）、報表「今日」包含早上 8 點前結帳的訂單。

---

### [2026-09-23] UI/UX 優化：點餐客製化面板與加料管理套用焦糖橘 Design System

**變更內容**

- `Views/Order/Details.cshtml` 客製化 Offcanvas：辣度改為 `.spice-btn-group`（選中態焦糖橘實心底、44px 觸控高度）；加料勾選改為整列變色（`.addon-row-selected`）取代單純小 checkbox；小計＋加點按鈕合併為 `.offcanvas-sticky-footer` 固定於底部。
- `Views/Menu/Index.cshtml` 加料頁籤由純表格改為卡片網格（`.addon-card`），與品項卡片視覺風格一致。
- `Views/Menu/Create.cshtml`/`Edit.cshtml` 的兩個客製化旗標改用 `.customization-card` 包裹＋`form-switch` 開關樣式，並加上說明文字。
- `wwwroot/css/site.css` 新增對應 CSS：`.spice-btn-group`、`.addon-row`/`.addon-row-selected`、`.offcanvas-sticky-footer`、`.addon-card`、`.customization-card`、`.text-brand`。

**決策原因**

- 沿用既有焦糖橘 Design Token（`--brand-primary` 系列），維持全站視覺一致性，不引入新配色。
- 加料維護維持原本整頁跳轉互動（未改為 Modal），僅做視覺換皮，範圍與風險可控。

**驗證結果**

- `dotnet build` 成功，`get_errors` 無錯誤；未變動 Controller/Model 邏輯，純 View/CSS 異動。

---

### [2026-09-23] 實作點餐客製化（加料／辣度），依 docs/prd/v4.md 落地

**變更內容**

- **Model**：新增 `AddOn`（全店共用加料清單）、`OrderItemAddOn`（加料快照：`AddOnName`/`UnitPrice`/`Quantity`）、`SpiceLevel` enum（不辣/微辣/小辣/中辣/大辣）；`MenuItem` 新增 `SupportsAddOns`/`SupportsSpiceLevel`；`OrderItem` 新增 `SpiceLevel?` 與 `AddOns` 集合。
- **Data**：`AppDbContext` 註冊新 `DbSet` 與關聯設定；新增 Migration `AddOrderCustomization` 並已套用至本機開發資料庫。
- **Command**：`MenuItemCommands` 新增兩個客製化旗標；新增 `AddOnCommands`（Create/Update）；`OrderCommands.AddOrderItemCommand` 新增 `SpiceLevel`/`AddOns`（`List<AddOnSelectionCommand>`）。
- **Controller**：`MenuController` 新增加料 CRUD（`CreateAddOn`/`EditAddOn`/`ToggleAddOnActive`），`Index` 改回傳 `MenuIndexViewModel`（品項+加料）；`OrderController.AddItem` 依品項旗標分流客製化邏輯，客製化品項後端強制 `Quantity=1`（不信任前端），驗證所選加料是否仍上架，寫入快照；新增 `ComputeTotal` 統一總額計算（含加料金額），並同步修正 `RemoveItem`/`CancelPendingItems` 的加總邏輯與 Include 查詢（皆需 `.ThenInclude(i => i.AddOns)`）。
- **Service**：`LanReceiptPrinterService.AppendItemLine` 出單內容補印辣度與加料明細。
- **View**：`Views/Order/Details.cshtml` 加點面板依品項旗標分流開啟簡易 Offcanvas 或客製化 Offcanvas（辣度按鈕列、加料勾選＋展開式數量調整、捲動區塊、即時小計）；`Views/Menu/Index.cshtml` 改為頁籤（品項／加料）；`Views/Menu/Create.cshtml`/`Edit.cshtml` 新增兩個客製化 checkbox；新增 `Views/Menu/CreateAddOn.cshtml`/`EditAddOn.cshtml`。

**決策原因**

- 詳見 [docs/prd/v4.md](../docs/prd/v4.md)：加料採全店共用清單（非品項專屬）、辣度固定五級預設微辣、客製化品項數量鎖定 1 以避免計價/出單歧義。
- View 層先求功能正確、堪用即可，樣式細節（焦糖橘 Design System 套用）留給後續 UI/UX 優化階段。

**驗證結果**

- `dotnet build` 成功（0 錯誤）。
- `dotnet ef migrations add AddOrderCustomization` + `dotnet ef database update` 成功套用至本機開發資料庫（新增 `AddOns`/`OrderItemAddOns` 表，`MenuItems`/`OrderItems` 新增欄位皆有安全預設值，不影響既有資料）。
- 尚未進行瀏覽器手動點餐流程實測，建議下次操作時實際测试客製化加點、金額計算、出單內容三項。

---

### [2026-09-23] 新增 PRD：點餐客製化（加料／辣度）規格定案

**變更內容**

- 新增 [docs/prd/v4.md](../docs/prd/v4.md)，定義 `MenuItem` 客製化旗標（`SupportsAddOns`/`SupportsSpiceLevel`）、全店共用 `AddOn` 清單、`SpiceLevel` 五級 enum（不辣/微辣/小辣/中辣/大辣，預設微辣）、`OrderItemAddOn` 快照計價規則，以及客製化品項「數量恆為 1」的互動規則。
- 本次僅完成規格定稿與文件落地，**尚未進行程式碼實作**（Model/Migration/Controller/View 待後續開發階段執行）。

**決策原因**

- 加料清單採「全店共用」而非「品項專屬」（Option B），降低維護與開發成本，經使用者確認接受此限制。
- 客製化品項強制數量為 1、多份需分行加點，避免「加料/辣度是否套用到每一份」的計價與出單歧義。
- 加料維護頁面附屬於現有「菜單管理」頁籤，不另開獨立模組入口，符合單店長操作情境的精簡原則。

**驗證結果**

- 純文件變更，未觸碰程式碼；下一階段實作時需搭配 `dotnet build`/`dotnet ef migrations add` 驗證。

---

### [2026-09-23] UI/UX 美化：焦糖橘 Design System、點餐頁 Offcanvas、清單頁統一化

**變更內容**

- **Phase A（全域）**：`wwwroot/css/site.css` 新增焦糖橘（`#d97706`）Design Token，覆寫 Bootstrap `--bs-primary` 系列變數，讓 `.btn-primary`/`.btn-outline-primary`/`.nav-pills`/連結/focus-ring 全站連動換色；`Views/Shared/_Layout.cshtml.css` 移除舊 MVC 範本殘留的寫死藍色（該檔載入順序在 site.css 之後，原本會蓋掉新配色）；Navbar（`Views/Shared/_Layout.cshtml`）加品牌 icon（🐶🐱）、active 底線指示、使用者名稱改 chip 樣式；首頁（`Views/Home/Index.cshtml`）五張功能卡片加圖示、「訂單」設為主打卡片、grid 改為 RWD（`row-cols-1/sm-2/xl-5`）。
- **Phase B（點餐頁）**：`Views/Order/Details.cshtml` 加點面板由 Modal 改為底部 Offcanvas，數量輸入改 +/- 步進器（`.qty-stepper`）；訂單/通路/出單狀態 badge 改用 soft-color 樣式（`.badge-soft-*`）；危險操作卡片（取消/作廢）加淺紅底色警示。
- **Phase C（清單頁）**：`Views/Order/Index.cshtml`、`Views/Menu/Index.cshtml` 狀態 badge 統一改 `.badge-soft-*`；Order/Menu/Reservation/Expense 四個清單頁表格皆加 `table-responsive`，避免手機橫向溢出。

**決策原因**

- 原專案為 Bootstrap 5 預設樣式未經客製，無品牌識別、資訊層級扁平；經使用者確認採焦糖橘為主色，分三階段（全域 → 核心操作頁 → 清單頁）漸進套用，降低單次變動風險。
- 點餐為現場最高頻操作，Offcanvas + 數量步進器比 Modal + number input 更適合觸控情境。

**驗證結果**

- 每階段套用後皆執行 `dotnet build` 確認成功，並以 `dotnet run` 實機預覽三階段畫面無誤。
- 本次變更僅涉及 CSS/Razor 視圖層，未觸碰 Controller/Model/資料庫結構。

---

### [2026-09-23] 訂單新增「當日流水號」（內用/外帶合併計數）

**變更內容**

- `Models/Entities/Order.cs` 新增 `DailyNumber`（int），僅供人員溝通顯示用，非資料庫主鍵；`Id` 保留作為內部路由/關聯用途，不對外顯示。
- `Controllers/OrderController.cs` 新增 `GetNextDailyNumberAsync`：以 `Asia/Taipei` 時區（固定 UTC+8，台灣無日光節約時間）明確計算「今天」邊界，取當日最大 `DailyNumber` +1；不依賴容器系統時區（目前 Dockerfile 未設 `TZ`，容器預設 UTC，若直接用系統本地時間判斷會在台灣時間早上 8 點才跨日）。內用/外帶**合併計數**（不分通路各自流水）。
- 併發保護：採簡單的「查當日最大值 +1」，未加悲觀鎖／唯一索引重試機制——依店內單一收銀情境評估，過度設計不符合專案最小改動原則；未來若真的出現多終端同時建單需求再補強。
- 新增 Migration `AddOrderDailyNumber`：新增欄位並用 SQL 回填既有 7 筆訂單的 `DailyNumber`（依台灣時區分組、依 `CreatedAt` 排序編號）。
- 顯示端改為 `DailyNumber`：`Views/Order/Index.cshtml`、`Views/Order/Details.cshtml`（標題/H1）、`Views/Order/Create.cshtml`（併桌提示連結文字）、`Services/LanReceiptPrinterService.cs`（出單內容的「訂單編號」）；所有 `asp-route-id` 路由參數維持使用 `Id`，不受影響。

**決策原因**

- `Id` 是 DB auto-increment 主鍵，只增不減、取消訂單也不刪列（軟取消保留稽核），長期會變得很大且不利人員溝通；改用每日重置的流水號給人看，`Id` 仍留給系統內部使用，兩者關注點分離。
- 時區改用 `Asia/Taipei`（IANA ID，.NET 9 跨平台皆可辨識）明確計算，避免依賴容器系統時區設定造成「今天」邊界跑掉。

**驗證結果**

- `dotnet build` 成功；`dotnet ef database update` 套用成功，既有 7 筆訂單已回填流水號；已重建並重啟 Docker `web` 容器。

---

### [2026-09-23] 補齊 RWD：訂單詳情與營收報表表格加上 table-responsive

**變更內容**

- `Views/Order/Details.cshtml` 品項清單表格、`Views/Report/Index.cshtml` 通路營收拆分與品項銷售排行兩張表格，補上 `table-responsive` 包裝；手機上這幾個表格原本會被壓縮或橫向溢出。
- 報表頁「今日/本週/本月」`.btn-group` 加上 `flex-wrap gap-2`，避免窄螢幕手機（約 320px）三個按鈕擠在一起。

**決策原因**

- 抽查全站頁面後發現，先前另一個工作階段做的焦糖橘 Design System 改版已涵蓋 4 個列表頁的 `table-responsive`，但漏了訂單詳情（外場人員最常用的頁面）與營收報表這兩處。

**驗證結果**

- `docker compose build/up` 成功，已重建容器。

---

### [2026-09-23] 修正容器時區為 Asia/Taipei + 清空測試訂單資料

**變更內容**

- `Dockerfile` 新增 `ENV TZ=Asia/Taipei`：容器原本預設 UTC，導致 `Views/Order/Index.cshtml` 的 `CreatedAt.ToLocalTime()`、`ReportController` 的 `DateTime.Today` 等所有依賴伺服器本地時間的邏輯全部偏差 8 小時；改在容器層級設定時區，一次修正所有相關顯示與日期判斷，不需逐一改程式碼。已驗證容器內 `date` 指令顯示為正確的台灣時間（CST）。
- 清空開發資料庫的 `OrderItems`、`Orders` 資料表並重置 `AUTO_INCREMENT`，供使用者重新從頭測試訂單流程（開發/測試環境操作，非正式環境）。

**決策原因**

- 時區問題影響範圍廣（訂單建立時間顯示、每日流水號邊界、營收報表區間），在容器層級一次修正比在各處程式碼加時區轉換更不容易遺漏。

**驗證結果**

- 已重建並重啟 Docker `web` 容器，`docker exec ... date` 確認顯示 `CST` 且時間正確；`Orders`/`OrderItems` 已確認清空為 0 筆。

---

### [2026-09-23] 修正加點/送出表單重複提交（double-submit）

**變更內容**

- `Views/Order/Details.cshtml` 新增全域 JS：頁面上所有 `<form>` 送出時立即停用其 submit 按鈕並改文字為「處理中...」，避免網路較慢時使用者重複點擊造成同一動作送出兩次（例如加點被重複記錄）；若表單有 `onsubmit="return confirm(...)"` 且使用者取消，會透過 `event.defaultPrevented` 判斷跳過，不影響原本的取消行為。
- 同時把加點 Modal 的數量欄位補上 `required` + `step="1"`（延續上次的欄位檢查修正）。

**決策原因**

- 純前端防呆，屬於低風險、不影響後端邏輯的修正；伺服器端本身沒有重複品項的檢查機制，長期若要更嚴謹可考慮加 idempotency key，但目前規模下前端鎖按鈕已足夠解決回報的問題。

**驗證結果**

- `dotnet build` 成功，已重建並重啟 Docker `web` 容器。

---

### [2026-09-23] 加點流程新增「取消」（免理由）+ 修正版面間距

**變更內容**

- `Controllers/OrderController.cs` 新增 `CancelPendingItems`：刪除訂單中所有**尚未出單**（`IsPrinted == false`）的品項並重算金額，免填理由；若刪除後訂單品項歸零（代表這張單從未出過單、廚房從沒收到通知），連同訂單一併標記 `Voided`（系統自動填入 `VoidReason`），不需使用者輸入原因。
- `Views/Order/Details.cshtml`：待出單區塊原本只有「確認出單」，改為「確認訂單」+「取消」兩顆並排按鈕；「新增訂單」與「加點」共用同一組按鈕與 action，依當下是否已出過單自動決定「取消」的實際效果（整單作廢 or 只丟棄本次加點）。
- 版面調整：「結帳」按鈕與下方「取消訂單」卡片原本緊貼，替 `Checkout` 表單加上 `mb-4` 補上間距。

**決策原因**

- 「取消訂單」（`Void`，需填理由）保留給「已出單、需留稽核痕跡」的情境；新的「取消」只處理「還沒出單」的部分，兩者職責分開，避免使用者被要求為根本沒發生過的事填寫理由。

**驗證結果**

- `dotnet build` 成功，已重建並重啟 Docker `web` 容器。

---

### [2026-09-23] Open 訂單可直接取消（擴充 Void 動作）

**變更內容**

- `Controllers/OrderController.cs` 的 `Void` 動作：允許條件由「僅 `Completed`」擴充為「`Open` 或 `Completed`」，讓使用者可在結帳前直接取消訂單（例如誤按新增訂單、未點餐）。
- 作廢通知列印邏輯改為「僅當訂單內有任一品項已出單（`IsPrinted == true`）才列印」，避免對空訂單或尚未送廚房的訂單列印無意義的作廢通知。
- `Views/Order/Details.cshtml`：原本僅 `Completed` 狀態顯示的「作廢訂單」卡片，改為 `Open` 或 `Completed` 皆顯示；`Open` 狀態下文案改為「取消訂單/取消原因」，`Completed` 維持「作廢訂單/作廢原因」，共用同一個 `Void` 表單與稽核紀錄（`VoidReason`/`VoidedByEmployeeId`）。

**決策原因**

- 對照方案 A/B/C：選擇擴充既有 `Void` 動作（方案 A），統一「訂單不成立」的稽核入口，避免日後「取消已加點但未結帳的訂單」還要再開一條新流程；理由欄位維持必填以符合稽核要求（copilot-instructions 4.2 / 5）。

**驗證結果**

- `dotnet build` 成功。
- 已重建並重啟 Docker `web` 容器套用變更。

---

### [2026-09-23] 點餐介面優化：下拉選單改為分類頁籤 + 卡片點選

**變更內容**

- `Views/Order/Details.cshtml` 點餐/加點區塊改版：原本單一 `<select>` 品項下拉選單，改為依 `MenuCategory` 分組的頁籤（吃/喝/其他），每個分類下以卡片方式列出品項（顯示名稱與價格），點擊卡片跳出 Modal 輸入數量與備註後再送出。
- 僅修改 View 層（Razor + 內嵌 JS），`AddItem` 表單欄位（`MenuItemId`/`Quantity`/`Note`）與 `OrderController.AddItem`、`AddOrderItemCommand` 皆未變動，無 Controller / Model / DB 異動。

**決策原因**

- 品項一多，下拉選單需捲動查找，操作效率差且不直觀；改為分類頁籤 + 卡片點選，符合實體 POS 操作習慣，外場加點更快速。
- 選擇沿用既有 `AddItem` 單筆送出流程（而非批次一次送出多品項），維持最小改動、不動後端邏輯與資料流。

**驗證結果**

- `dotnet build` 成功，無編譯錯誤。
- 出單列印相關流程本次未變動（使用者反映紙張浪費疑慮，待與內部討論定案後再調整，暫不處理）。

---

### [2026-09-22] 出單列印模組實作（v3）+ 改為明確「確認出單」觸發

**變更內容**

- 新增 `Services/IReceiptPrinterService.cs`、`LanReceiptPrinterService.cs`：透過 raw TCP socket 直連印表機 `IP:9100`，內容以 Big5 編碼送出；新增 `Models/Options/PrinterOptions.cs` 與 `appsettings.json`/`appsettings.Development.json` 的 `Printer` 設定區塊（預設 `Enabled: false`）；`Program.cs` 註冊 `CodePagesEncodingProvider`（Big5 需要）與服務 DI。
- `Models/Entities/OrderItem.cs` 新增 `Note`（給廚房看的單項備註）與 `IsPrinted`（是否已隨出單列印過）兩個欄位，皆已建立 EF Core Migration 並套用至本機資料庫。
- `Controllers/OrderController.cs`：
  - `AddItem` 僅寫入品項（`IsPrinted = false`），**不再於加點當下自動列印**。
  - 新增 `ConfirmPrint`：由店長主動按「確認出單」按鈕，批次列印自上次確認後新增的所有品項（首次為「全單」，之後為「加點單」），成功後才標記 `IsPrinted = true`。
  - `Checkout` 新增安全網：結帳前若仍有未出單品項，自動嘗試補列印，避免忘記按「確認出單」導致廚房漏單；列印失敗僅顯示警告，不阻擋結帳。
  - `Void` 維持原本作廢時自動列印「作廢通知」（作廢本身已是明確的單一動作，不受本次調整影響）。
  - 新增 `Reprint`：手動重印全單，供印表機故障後備用。
- `Views/Order/Details.cshtml`：品項清單新增「待出單/已出單」badge、加點區塊新增「確認出單（N 項待出單）」按鈕；`_StatusMessage.cshtml` 新增 `TempData["Warning"]` 黃色警告樣式。
- `docs/prd/v3.md`：2.1 節更新為實際採用的 raw TCP socket 方案（非 Star SDK，考量 Linux Docker 容器可攜性）；2.2 節改為「確認出單」批次觸發模型；第 5 節技術確認紀錄同步更新。

**決策原因**

- 原規格「加點時自動列印」會導致每次加點都各自觸發一次列印，多品項訂單會產生大量零碎紙條（使用者反映「亂印」問題），改為使用者主動按「確認出單」統一批次列印較符合實際出餐流程（一次性把當下要送去廚房的品項一起交代清楚）。
- 為避免使用者忘記按「確認出單」導致品項從未送達廚房，於結帳動作加上自動補列印的安全網，僅在真正離開「未結帳」狀態前做最後把關，不影響原本「不阻擋操作」的失敗處理原則。
- 指令串接改採 raw TCP socket 直送（印表機自我測試頁已確認 `TCP#9100: ENABLE`），而非原規劃的 Star 官方 SDK：專案以 Docker Linux 容器部署（見 `docker-compose.prod.yml`），Star 官方 .NET SDK 主要面向 Windows/行動裝置平台，跨平台相容性不明；raw socket 方案功能等價且不受平台限制，風險更低。

**驗證結果**

- `dotnet build`、`dotnet test`（1 個測試）：成功，無 regression。
- `dotnet ef database update`：成功套用 `AddOrderItemNote`、`AddOrderItemIsPrinted` 兩個 migration。
- 尚未有實體印表機可連線（IP 未取得），列印功能僅完成程式邏輯與畫面，實際吐紙效果待印表機接上網路後由使用者實機驗證。

---

### [2026-09-22] 出單列印模組實機確認：改採 Star SDK + Big5 編碼

**變更內容**

- 實機列印印表機自我測試頁確認：LAN 功能正常（`ASB(LAN)`/`NSB(LAN)`: Valid）、字元模式為 `T-Chinese(Big5)`；測試當下尚未取得網路 IP（DHCP 未配發），待實際接上網路後續測連線。
- `docs/prd/v3.md`：2.1 節更新為確定採用 **Star 官方 SDK**（不賭 ESC/POS 相容模式）；新增「中文內容需轉換為 Big5 編碼」風險與因應；新增第 5 節「技術確認紀錄」。

**決策原因**

- 自我測試頁未明確列出 Emulation 欄位，無法 100% 確認 ESC/POS 相容模式是否可用；既然印表機已確認為 Star 原廠機種，直接採用官方 SDK 可跳過此不確定性，不需要再花時間賭測試。
- 字元模式為 Big5 而非 UTF-8，須在送出列印內容前做編碼轉換，否則中文品項名稱會亂碼，故列為需在開發時驗證的風險項目。

**驗證結果**

- 僅完成印表機規格確認與文件更新，尚未進入程式碼實作。

---

### [2026-09-22] 出單列印模組 PRD 定案（v3，尚未開發）

**變更內容**

- 新增 `docs/prd/v3.md`：出單列印模組 PRD（連線方式、觸發時機與內容、失敗處理、明確排除、風險與因應）。
- `BRIEFING.md`：開發階段清單新增本模組為待辦項目。

**決策原因**

- 印表機連線方式選定網路熱感印表機（LAN + ESC/POS），確認實際設備為 Star Micronics mC-Print3（MCP31L，LAN 介面），與方案相符；若機器僅支援原生 StarPRNT，開發時改用 Star 官方 SDK 串接，屬實作細節不影響規格。
- 出單聯內容原本規劃不含金額（僅供廚房參考），因使用者說明目前為店長一人兼點餐/出餐/收銀，改為建單/加點時皆列印訂單目前總金額，方便直接作為結帳依據；作廢通知維持不含金額（用途僅為通知廚房停止製作，非結帳用途）。
- 印表機離線不阻擋操作（僅顯示警告 + 提供補印按鈕），避免單點故障影響現場點餐運作。

**驗證結果**

- 僅完成 PRD 文件，尚未進入程式碼實作，無需編譯/測試驗證。
- 待開發前需在現場確認印表機是否已啟用 ESC/POS 相容模式（PRD 已列為風險項目，非阻塞）。

---

### [2026-09-21] 新增支出記錄（Expense）模組 + 營收報表淨利串接

**變更內容**

- 新增 `docs/prd/v2.md`：支出記錄模組 PRD（範圍、欄位、固定分類清單、明確排除項目）。
- 新增 `Models/Enums/ExpenseCategory.cs`（食材採購/水電瓦斯/房租/人事薪資/設備耗材/其他，固定 6 類）。
- 新增 `Models/Entities/Expense.cs`、`Models/Commands/ExpenseCommands.cs`（Create/Update，`decimal` 金額、`[StringLength]` 備註驗證）、`Models/ExpenseSearchViewModel.cs`。
- `Models/Extensions/EnumDisplayExtensions.cs`：新增 `ExpenseCategory` 中文顯示文字。
- `Data/AppDbContext.cs`：新增 `DbSet<Expense>`，設定 `Amount` 精度 `(10,2)`、`Note` 長度上限 200。
- 新增 EF Core Migration `AddExpense`，已在本機資料庫套用（`dotnet ef database update`）。
- 新增 `Controllers/ExpenseController.cs`（`[Authorize]`）：新增、依日期區間/分類查詢、編輯、刪除（刪除/編輯不做操作稽核，比照 PRD v2 決策）。
- 新增 `Views/Expense/Index.cshtml`、`Create.cshtml`、`Edit.cshtml`，刪除採用 `onsubmit="return confirm(...)"` 比照既有 Order 作廢的確認對話框慣例。
- `Controllers/ReportController.cs`、`Models/ReportViewModel.cs`、`Views/Report/Index.cshtml`：新增「本期支出總額」與「淨利（= 營收 − 支出）」，淨利為負時以紅字顯示。
- `Views/Shared/_Layout.cshtml`、`Views/Home/Index.cshtml`：導覽列與首頁儀表板新增「支出記錄」入口。

**決策原因**

- 分類清單固定為 6 類（不開放自訂），避免自由輸入造成報表統計失真；已與使用者確認清單內容。
- 支出的編輯/刪除不做操作者/原因稽核（與訂單作廢的高風險稽核需求不同），降低這輪開發複雜度，符合 PRD v2 明確排除項目。
- 沿用既有 Reservation/Menu 模組的 Controller/View 慣例（Command record + `[Authorize]` + `TempData["Success"]`），維持專案風格一致。

**驗證結果**

- `dotnet build`：成功。
- `dotnet ef migrations add AddExpense` + `dotnet ef database update`：成功建立 `Expenses` 資料表。
- `docker compose -f docker-compose.yml up -d --build`：重新建置並套用新程式碼。
- 實機以種子帳號登入測試：`/Expense`、`/Report`（含新增的總支出/淨利欄位）皆回應 200；實際透過表單新增一筆支出記錄後於列表正確顯示，測試資料已清除。
- `dotnet test`：1 個測試全數通過，無 regression。

---

### [2026-09-18] 新增正式環境（VPS）部署設定

**變更內容**

- 新增 `docker-compose.prod.yml`：獨立的正式環境部署檔（`web` + `db` + `caddy`），與既有本機開發用 `docker-compose.yml` 分開維護，避免互相干擾。
  - `db` 服務移除對外 port 映射（原開發檔的 `3306:3306` 僅保留於本機開發用檔案），僅供 `web` 透過 Compose 內部網路連線。
  - `web`／`db` 機密資訊（DB 密碼、`SeedAdmin` 帳密、網域、ACME 信箱）改由 `.env`（不進版控，已被 `.gitignore` 的 `*.env` 規則排除）以環境變數注入，新增 `.env.example` 作為範本。
  - `ASPNETCORE_ENVIRONMENT` 設為 `Production`。
  - 新增 `caddy` 服務作為反向代理，綁定 80/443，透過 `Caddyfile` 自動向 Let's Encrypt 申請憑證並轉發至 `web:8080`。
- 新增 `Caddyfile`，網域與憑證信箱皆透過 `{$DOMAIN}`/`{$ACME_EMAIL}` 環境變數帶入。
- `Program.cs`：
  - 新增 `AddDataProtection().PersistKeysToFileSystem(...)`，Key 目錄改為 `/app/keys`（可掛載 volume 持久化），解決容器重啟導致所有登入 session 失效的已知問題。
  - 新增 `UseForwardedHeaders`（信任 `X-Forwarded-For`/`X-Forwarded-Proto`），確保 Caddy 終止 TLS 後，ASP.NET Core 仍能正確判斷原始請求為 HTTPS，讓 Cookie 的 `SecurePolicy = SameAsRequest` 正確生效、並避免 `UseHttpsRedirection` 造成的重導向問題。
- `Dockerfile`：新增 `RUN mkdir -p /app/keys`，確保掛載 DataProtection Key volume 時沿用映像檔內既有目錄權限。
- 新增 `scripts/backup-db.sh`：以 `mysqldump` 備份正式環境資料庫，僅保留最近 7 天備份，供 VPS 排程 cron 呼叫。
- `.gitignore`：新增 `backups/` 排除規則。

**決策原因**

- 正式環境與本機開發環境分成兩份 compose 檔（而非用 override 疊加），避免 Compose 陣列型設定（如 `ports`）合併語意複雜、難以確保 DB port 確實被移除的風險。
- 反向代理選用 Caddy 而非 Nginx + Certbot：Caddy 內建自動 HTTPS 憑證管理，設定檔更精簡，適合小型單店家專案降低維運複雜度。
- DataProtection Key 目錄選在 `/app/keys`（沿用既有 `/app` 權限）而非容器內其他路徑，避免非 root 執行使用者對新掛載目錄無寫入權限的常見問題。

**驗證結果**

- `dotnet build`：成功，無編譯錯誤。
- `docker compose -f docker-compose.prod.yml config --quiet`：語法驗證通過（未設定 `.env` 時僅出現預期的環境變數未設定警告）。
- `docker compose -f docker-compose.yml config --quiet`：確認既有本機開發用設定未受影響，仍可正常解析。
- 尚未在實體 VPS 上完整驗證（憑證申請、防火牆規則、DNS 綁定），待實際租用主機後於現場執行。

---

### [2026-09-18] 安全性複查修正（OWASP Top 10 導向）

**變更內容**

- `Program.cs`：Cookie Authentication 補上 `HttpOnly`、`SecurePolicy = SameAsRequest`、`SameSite = Strict`、`ExpireTimeSpan = 8 小時` + `SlidingExpiration`；新增 `AddMemoryCache()`。
- `Controllers/AccountController.cs`：登入新增失敗次數鎖定機制（同帳號 5 次失敗鎖定 15 分鐘，以 `IMemoryCache` 儲存，鎖定訊息不透露剩餘嘗試次數或帳號是否存在）。
- `Models/Commands/MenuItemCommands.cs`、`OrderCommands.cs`、`ReservationCommands.cs`、`Models/LoginViewModel.cs`：補上 `[StringLength]`，與 DB 欄位長度上限對齊，避免超長輸入直接在 DB 層丟未處理例外。
- `docker-compose.yml`：`db` 服務新增 `MYSQL_USER`/`MYSQL_PASSWORD` 建立最小權限帳號 `mantingeats_app`（僅授權於 `ManTingEatsDb`，非 global），`web` 服務與 `appsettings.Development.json` 的連線字串改用此帳號取代 `root`。

**決策原因**

- Cookie `SecurePolicy` 選用 `SameAsRequest` 而非 `Always`：`Always` 會導致本機 HTTP 開發環境（`dotnet run` 無 HTTPS）無法正常登入；`SameAsRequest` 在正式環境走 HTTPS（`UseHttpsRedirection` 已強制）時會自動套用 Secure，開發環境不受影響。
- 登入鎖定以「帳號」為 key（而非 IP），因內部單店家工具情境下 IP 常見 NAT 共用會誤鎖多人；帳號鎖定的代價（可被用來針對已知帳號做 DoS）在此規模下可接受。
- DB 最小權限帳號改採 MySQL 官方 image 的 `MYSQL_USER`/`MYSQL_PASSWORD` 自動建立機制，避免手寫初始化 SQL script 增加維運複雜度。

**驗證結果**

- `dotnet build`、`dotnet test`：成功，無 regression。
- 重建 `db` 容器（`docker-compose down -v` + `up -d db`）套用新的最小權限帳號設定，`SHOW GRANTS` 確認 `mantingeats_app` 僅有 `ManTingEatsDb.*` 權限，無 global 權限。
- `dotnet ef database update` 用新帳號成功建表，確認權限足夠執行 DDL。
- 實機測試：連續 6 次錯誤密碼登入，第 6 次起正確回傳「登入嘗試次數過多」且不再查詢資料庫（伺服器 log 僅 5 筆 SELECT）；重啟服務清除鎖定快取後，正確密碼登入成功（302 導向）。

---

### [2026-09-18] 修正 MySQL 資料無持久化問題 + 完整 Docker Compose 驗證

**變更內容**

- `docker-compose.yml`：`db` 服務新增具名 volume `mysql-data:/var/lib/mysql`；移除已棄用的 `version: '3.8'` 屬性。
- 執行 `docker-compose up -d --build` 完整啟動 `web` + `db` 兩個服務（首次完整驗證，先前僅驗證過 `db` 單獨啟動）。

**決策原因**

- 完整 Docker Compose 驗證時發現：原本 `db` 服務未掛載任何 volume，資料庫資料存在容器可寫層；執行 `docker-compose down` 後容器被移除，資料庫內所有資料（含種子帳號、菜單、訂單、訂位測試資料）全數遺失。這在正式環境會是嚴重的資料遺失風險，故立即修正。
- 同時發現 Cookie Authentication 的 DataProtection Key 未持久化（`/root/.aspnet/DataProtection-Keys` 僅存在容器內），容器重啟會導致所有登入 session 失效；影響僅為需重新登入，非資料遺失，列入待辦、非本次必要修正。

**驗證結果**

- 修正後重新執行 `docker-compose up -d db` + `dotnet ef database update` 重建資料表。
- 執行 `docker restart mantingeats-db-1` 後以 `SHOW TABLES` 確認資料表仍存在，證實 volume 持久化生效。
- 執行 `docker-compose up -d --build` 完整啟動 `web`+`db`，`GET http://localhost:8080/Account/Login` 回應 200，確認容器化服務可正常運作並連線資料庫。
- 驗證後已 `docker-compose stop web`，僅保留 `db` 容器供本機 `dotnet run` 開發使用。

---

### [2026-09-18] Reporting 模組實作（MVP 五大模組全部完成）

**變更內容**

- 新增 `Models/ReportViewModel.cs`（`ChannelRevenue`/`MenuItemSales`/`ReportViewModel`）。
- 新增 `Controllers/ReportController.cs`（`[Authorize]`）：依日期區間查詢總營收、通路拆分、品項销售排行（依金額降序）。
- 新增 `Views/Report/Index.cshtml`：自訂日期區間表單 + 今日/本週/本月快速篩選。
- 導覽列與首頁儀表板新增「營收報表」連結；首頁儀表板卡片由 `col-md-4` 調整為 `col-md-3` 以容納四個模組入口。

**決策原因**

- 報表統計基準日期采 `Order.CompletedAt`（而非 `CreatedAt`），符合「營收場時點」的語意，且只有 `Completed` 狀態訂單才會有 `CompletedAt`。
- 查詢四層篷選僅限 `Status == Completed`，符合 PRD「報表不含已作廢訂單」的驗收標準。
- 今日/本週/本月快速篩選直接在 View 端計算日期並產生連結，不引入額外 JS 依賴。

**驗證結果**

- `dotnet build`、`dotnet test`：成功，無 regression。
- 實機測試：使用者使用先前建立的訂單資料驗證總營收、通路拆分、品項排行數字正確，確認無誤。

---

### [2026-09-18] 全站 UI/UX 第一輪優化

**變更內容**

- 新增 `Views/Shared/_StatusMessage.cshtml`，統一顯示 `TempData["Success"]`/`TempData["Error"]`，並在 `_Layout.cshtml` 引入，取代原本僅 Order 頁面才有的錯誤提示。
- `MenuController`/`OrderController`/`ReservationController` 的寫入動作（新增、編輯、上下架、加點、移除、結帳、作廢、訂位建立）補上 `TempData["Success"]` 成功訊息。
- `Views/Shared/_Layout.cshtml`：導覽列依目前 Controller 加上 `active` 高亮樣式；移除無關的預設 Privacy 連結。
- `wwwroot/css/site.css` 新增少量自訂樣式（導覽列 active 樣式、頁首間距、dashboard 卡片 hover 效果、表格垂直置中）。
- `Views/Home/Index.cshtml` 改為登入後的模組導覽儀表板（卡片連結至 Menu/Order/Reservation），未登入則顯示登入提示。
- Menu/Order/Reservation/Account 的 Index、Create、Edit、Details 頁面全面改用 Bootstrap `card` 包裝，狀態改用彩色 `badge`（Menu 上下架、Order 三種狀態），金額統一 `$` 前綴格式化；高風險操作（移除品項、結帳、作廢）加上 `confirm()` 對話框；清單為空時顯示提示文字而非空白表格。

**決策原因**

- 使用者反映原本純預設 Bootstrap 樣式的表格/表單「超級陽春」，且缺乏操作回饋（例如新增成功後沒有任何提示）。
- 沿用既有 Bootstrap 5（已內建於 `wwwroot/lib`），不引入額外前端套件/CDN，避免不必要的相依性與 OWASP 風險（第三方 CDN 資源）。
- 高風險操作（結帳、作廢、移除）加確認對話框，降低誤觸風險，屬低成本高效益的 UX 改善。

**驗證結果**

- `dotnet build`、`dotnet test`：成功，無 regression。
- 實機測試：使用者確認菜單/訂位頁面滿意；Order 相關畫面仍反映部分不順手，列入待辦，本輪先不繼續深修。

---

### [2026-09-18] Order 模組實作

**變更內容**

- 新增 `Models/Commands/OrderCommands.cs`（`CreateOrderCommand`/`AddOrderItemCommand`/`VoidOrderCommand`）、`Models/Extensions/EnumDisplayExtensions.cs`（中文化顯示 `OrderChannel`/`OrderStatus`）、`Models/OrderDetailsViewModel.cs`。
- 新增 `Controllers/OrderController.cs`（`[Authorize]`）：`Index`、`Create`、`Details`、`AddItem`、`RemoveItem`、`Checkout`、`Void`。
- 新增 `Views/Order/Index.cshtml`、`Create.cshtml`、`Details.cshtml`。
- `Views/_ViewImports.cshtml` 新增 `ManTingEats.Models.Enums`/`ManTingEats.Models.Extensions` using；`Views/Shared/_Layout.cshtml` 導覽列新增「訂單」連結。

**決策原因**

- 狀態機嚴格按 PRD 2.2：`Open`（可加點）→ `Completed`（鎖定）→ `Voided`（僅限已結帳訂單作廢），不提供 Open 訂單直接作廢/取消的入口（PRD 未提到此需求）。
- `AddItem`/`RemoveItem` 均在單次 `SaveChangesAsync` 內完成品項變更與總額重新計算，符合「多表更新需在同一 transaction」規範。
- `OrderItem.UnitPrice` 於加點當下從 `MenuItem.Price` 快照，不受後續調價影響（已符合 Entity 設計）。
- 作廢需輸入原因且記錄操作者 `VoidedByEmployeeId`，對應 PRD 稽核需求。
- 錯誤處理采 `TempData["Error"]` + redirect 回 Details 頁，避免重建完整 ViewModel 的額外複雜度（內部管理工具，非面對大量使用者的需求）。

**驗證結果**

- `dotnet build`、`dotnet test`：成功，無 regression。
- 實機測試：使用者實際跑過建單、加點、結帳、作廢流程並確認通過。

---

### [2026-09-18] 修正 Menu record Command 驗證屬性位置錯誤

**變更內容**

- `Models/Commands/MenuItemCommands.cs`：移除 `CreateMenuItemCommand`/`UpdateMenuItemCommand` 上 `[property: ...]` 屬性標註的 `property:` target，改為直接標註在 primary constructor 參數上。

**決策原因**

- ASP.NET Core MVC 對 record 型別驗證要求 Data Annotations 必須關聯到建構子參數，而非產生的 property；`[property: ...]` 語法導致執行期丟出 `InvalidOperationException`（新增菜單品項時實測發現）。

**驗證結果**

- `dotnet build`：成功。
- 實機測試：登入、新增菜單品項功能皆正常運作（使用者手動驗證通過）。

---

### [2026-09-18] Auth 最小可用登入 + Menu CRUD 實作

**變更內容**

- `Program.cs`：新增 Cookie Authentication（`LoginPath=/Account/Login`）與 `AddAuthorization()`；註冊 `IPasswordHasher<Employee>`；啟動時呼叫 `DbSeeder.SeedManagerAsync`。
- 新增 `Data/DbSeeder.cs`：啟動時若 `Employees` 表為空，從設定檔 `SeedAdmin:Username`/`SeedAdmin:Password` 種一組 Manager 帳號（密碼雜湊儲存）；`appsettings.json` 留空、`appsettings.Development.json` 提供開發用預設值。
- 新增 `Models/LoginViewModel.cs`、`Controllers/AccountController.cs`（Login/Logout）、`Views/Account/Login.cshtml`。
- 新增 `Models/Commands/MenuItemCommands.cs`（`CreateMenuItemCommand`/`UpdateMenuItemCommand`）、`Controllers/MenuController.cs`（Index/Create/Edit/ToggleActive，皆加 `[Authorize]`）、對應 Views。
- `Views/Shared/_Layout.cshtml` 新增導覽列：已登入顯示帳號與登出、菜單管理連結；未登入顯示登入連結。

**決策原因**

- 密碼雜湊採用 ASP.NET Core 共用框架內建的 `PasswordHasher<TUser>`，不引入完整 ASP.NET Core Identity 系統（PRD 僅需帳密登入，不需要完整使用者管理功能），符合「不過早抽象」原則。
- 種子帳號採「啟動時檢查空表 + 設定檔給值」（選項 A），避免帳密寫死於程式碼或 Migration；正式環境未設定 `SeedAdmin` 時會直接略過種子邏輯，不會產生預設密碼風險。
- Menu 僅支援 Create/Edit/上下架，不做刪除功能，對應 PRD 2.1「已被歷史訂單使用過的品項禁止硬刪除」的驗收標準（本階段尚無 Order，故所有品項皆不提供刪除入口，行為一致且簡單）。
- `MenuItemCommands.cs` 採 `sealed record` + Data Annotations，符合 4.1 節 Command 命名慣例。

**驗證結果**

- `dotnet build`：成功。
- `dotnet test tests/ManTingEats.Tests/ManTingEats.Tests.csproj`：成功，1 個測試通過（無 regression）。
- 實機啟動驗證：種子帳號成功寫入 `Employees` 表；`GET /Account/Login` 回 200；未登入存取 `GET /Menu` 正確 302 導向登入頁，確認 `[Authorize]` 生效。

---

### [2026-09-18] 新開發機環境建置與首次 Migration 套用

**變更內容**

- 於新電腦上安裝 Docker Desktop（含 WSL2）與 `dotnet-ef` 全域工具。
- 執行 `docker-compose up -d db` 啟動本機 MySQL 容器。
- 首次執行 `dotnet ef database update`，將 `20260916081447_InitialCreate` Migration 實際套用到資料庫，建立 `Employees`、`MenuItems`、`Reservations`、`Orders`、`OrderItems` 五張表。
- 未變更任何程式碼或設定檔。

**決策原因**

- 上次（2026-09-16）僅產生 Migration 檔案，尚未實際執行 `database update`；本次為換機重建環境時補做，屬於延續性待辦事項，非新決策。

**驗證結果**

- `dotnet restore`、`dotnet build`：成功。
- `dotnet test tests/ManTingEats.Tests/ManTingEats.Tests.csproj`：成功，1 個測試通過。
- `dotnet ef database update`：成功，資料表已建立於本機 MySQL 容器（`ManTingEatsDb`）。

---

### [2026-09-16] Phase C：資料模型與 EF Core 建置

**變更內容**

- 新增 ADR：[docs/adr/20260916-orm-selection.md](../docs/adr/20260916-orm-selection.md)，決定採用 EF Core（Pomelo.EntityFrameworkCore.MySql provider）。
- `ManTingEats.csproj` 新增套件：`Pomelo.EntityFrameworkCore.MySql`、`Microsoft.EntityFrameworkCore.Design`、`Microsoft.EntityFrameworkCore.Tools`（皆鎖定 9.0.0，對齊 net9.0）。
- 新增 Entities：`Models/Entities/Employee.cs`、`MenuItem.cs`、`Order.cs`、`OrderItem.cs`、`Reservation.cs`；Enums：`Models/Enums/EmployeeRole.cs`、`OrderChannel.cs`、`OrderStatus.cs`。
- 新增 `Data/AppDbContext.cs`，含關聯設定（Order-Employee、Order-OrderItem、OrderItem-MenuItem）與欄位長度/精度限制。
- `Program.cs` 註冊 `AppDbContext`，連線字串改由設定檔讀取。
- `appsettings.json` 新增空白 `ConnectionStrings:DefaultConnection`（正式環境另行管理）；`appsettings.Development.json` 補上本機開發用連線字串（對應 docker-compose 的 MySQL）。
- `docker-compose.yml` 的 `web` 服務新增 `ASPNETCORE_ENVIRONMENT=Development` 與 `ConnectionStrings__DefaultConnection`（指向服務名稱 `db`，區別於本機直接執行 `dotnet run` 時使用的 `localhost`）。
- 新增初版 Migration：`Migrations/20260916081447_InitialCreate.cs`。
- 更新 `copilot-instructions.md` 第 4 節，補上實際資料夾慣例（4.4 節）；更新 `BRIEFING.md` 勾選進度。

**決策原因**

- ORM 選型理由見上述 ADR。
- `OrderItem.UnitPrice` 採快照設計（下單當下寫入售價），避免菜單日後調價影響歷史訂單金額，符合報表資料一致性要求。
- `Order.TableNumber` 為單純字串欄位（非正式桌位管理），對應 PRD 2.2 的加點識別需求。
- 目前不建立 Repository/Service 層，Controller 未來會直接使用 `AppDbContext`；待後續模組數量增加、業務邏輯變複雜時再抽出 Service 層，避免現階段過度設計。

**驗證結果**

- `dotnet build ManTingEats.csproj`：成功。
- `dotnet test tests/ManTingEats.Tests/ManTingEats.Tests.csproj`：成功，1 個測試通過。
- Migration 已產生對應的資料表結構（`Employees`、`MenuItems`、`Orders`、`OrderItems`、`Reservations`），尚未實際對資料庫執行 `dotnet ef database update`（建議下次啟動 `docker-compose up` 後執行）。

---

### [2026-09-16] Phase B：PRD 需求盤點定案

**變更內容**

- 完成與使用者的需求訪談，產出 [docs/prd/mvp.md](../docs/prd/mvp.md)，涵蓋 Menu、Order、Reservation、Reporting、Auth 五大模組的使用者故事與驗收標準。
- 更新 `.github/copilot-instructions.md` 第 7.1／7.2 節，新增 PRD 文件的必讀清單項目與維護規則。
- 更新 `.github/BRIEFING.md`：專案定位改為已確認版本、開發階段勾選 PRD 完成、移除已解決的待確認問題。

**決策原因**

- PRD 屬於產品文件，範本規則未涵蓋此類型，決定放在 `docs/prd/` 資料夾（比照技術文件慣例），以資料夾＋版本檔名管理，避免未來模組擴充時覆蓋歷史版本。
- 確定 MVP 範圍：不含庫存管理、外送 API 串接、多元支付、發票、桌位衝突檢查、訂位提醒、結帳找零計算，避免過度設計。
- 內用訂單加入「桌號」欄位以解決加點時無法辨識訂單對象的風險。

**驗證結果**

- 本次僅為文件變更，無程式碼異動，無需重新建置/測試。

---

### [2026-09-16] Phase A：工程基礎建設

**變更內容**

- 修正 `Dockerfile` 的 SDK/Runtime image 版本，由 8.0 改為 9.0，與 `ManTingEats.csproj` 的 `net9.0` 對齊。
- 新增 `.gitignore`、`.editorconfig`、`README.md`。
- 新增 `.github/copilot-instructions.md`（依團隊提供範本改編）、`.github/BRIEFING.md`、本文件 `.github/MEMORY.md`。
- 新增測試專案骨架 `tests/ManTingEats.Tests`（xUnit）。

**決策原因**

- Dockerfile 與 csproj 版本不一致會導致容器建置/執行期不相容，優先修正。
- 專案目前處於範本階段，先建立文件與規範骨架，讓後續 PM／工程師 Agent 的產出有一致依循基準。
- 暫緩建立 `CONTRIBUTING.md`、`docs/architecture.md`、`docs/api-spec.md`、`docs/adr/`，避免產生無內容的空殼文件，待對應階段有實際內容時再建立。

**驗證結果**

- `dotnet build ManTingEats.csproj`：成功。
- `dotnet test tests/ManTingEats.Tests/ManTingEats.Tests.csproj`：成功，1 個測試通過。
- 修正過程中發現：`ManTingEats.csproj` 預設會遞迴 glob 到 `tests/` 下的原始碼，導致與測試專案重複編譯（`CS0579`）並缺少 `xunit` 套件（`CS0246`）。已在 `ManTingEats.csproj` 加入 `<Compile Remove="tests/**/*.cs" />` 等排除規則修正。
- `docker-compose up` 尚未實機驗證（本機無 Docker 執行環境可驗證，建議使用者本機執行 `docker-compose up --build` 確認）。
