# iPad 點餐體驗修正（v48）Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 修正 iPad 點餐 4 項缺陷（防連點、送出被擋保留清單、手機點單提醒不推版面、改版通知），並加做 B1 送出鈕固定、B3 結帳後回點餐頁大字找零、B4 出單失敗中文紅框、B7 空單直接取消。

**Architecture:** 後端只動 `OrderController`（結帳導向、出單失敗訊息、加點成功旗標、列表空單）與一個新的純函式 `PrintFailureMessage`；其餘為 Razor 版面、`wwwroot/js/site.js` 共用防連點、`Details.cshtml` 清單暫存與捲動、`site.css` 樣式。無 Migration。

**Tech Stack:** ASP.NET Core MVC（.NET 10）、Razor、Bootstrap 5、原生 JS、xUnit。

**Spec:** `docs/prd/v48.md`（已定案 2026-12-10）

## Global Constraints

- 全程繁體中文（訊息、註解、commit）；註解比照既有風格，以「（v48）」標版本。
- 無 Migration、不改資料表。
- 測試指令：`dotnet test tests/ManTingEats.Tests`，全部通過（基準 679 項）。
- 每個 Task 一個 commit，訊息格式比照專案：`feat(v48): ...`／`fix(v48): ...`；最後由主控 squash 成 `fix: iPad 點餐體驗修正（v48）`。
- 文字常數照抄 PRD：「處理中...」「清單已保留，請修正後再送出」「已還原上次未送出的清單」「某某已下架，已從清單移除」「#12 已結帳　找零 $120」「空單」「取消 #12（空單）？」。
- 不動 v40 內用出單後 1.5 秒停用、v14 送出即出單、v47 限內用規則、v44.2／v47 提示音三種狀態規則。
- 不修改無關程式；`Details.cshtml` 既有的整頁防連點腳本保留不動。

## Review Focus

1. **送出成功卻被還原**：加點成功→自動出單→PassPRNT→回訂單頁，清單絕不能再被還原（會重複點餐）。Task 5 測 `CartAccepted` 旗標，Chrome 實測涵蓋。
2. **防連點把確認對話框取消的送出也鎖住**：手機點單「刪除」的 `confirm()` 按取消後按鈕必須仍可按。Task 1 實測項目。
3. **選單列在 1024px 換行**：徽章出現使選單列變兩行等於又推動版面。Task 7 實測 1024×768。
4. **空單判斷誤把有待出單品項的單當空單**：Task 3 測試涵蓋。
5. **結帳失敗卻導到列表**：只有成功才回列表，失敗與並行衝突維持回訂單頁。Task 2 測試涵蓋。

---

### Task 1：防連點（缺陷 1）

**Files:**
- Modify: `wwwroot/js/site.js`（新增共用防連點，事件委派）
- Modify: `Views/Order/Index.cshtml:47-60`（兩個一鍵開單表單加 `data-submit-once`）
- Modify: `Views/Shared/Components/MobileQueue/Default.cshtml`（`StopAccepting`、`StartAccepting`、`ConfirmAsNew`、`Confirm`、`Delete` 表單加 `data-submit-once`）

**Interfaces:**
- Produces: 屬性 `data-submit-once`——任何 POST 表單加上即獲得防連點；Task 3 的「取消」表單沿用。

- [ ] **Step 1:** 在 `site.js` 加一段：`document.addEventListener('submit', handler)`（bubble 階段，讓表單自己的 `onsubmit="return confirm(...)"` 先跑）；`event.defaultPrevented` 時不處理；`form.matches('[data-submit-once]')` 才處理；已標記送出中（`form.dataset.submitting === 'true'`）則 `preventDefault()`；否則標記並把 `event.submitter`（無則表單內第一個 `button[type=submit]`）停用、文字改「處理中...」並把原文字存在 `data-original-text`。
- [ ] **Step 2:** `window.addEventListener('pageshow', e => { if (e.persisted) ... })`：還原所有 `[data-submit-once]` 表單的標記、按鈕 `disabled` 與文字（Safari 上一頁 bfcache）。注意不要解除 v40 `data-create-cooldown` 的停用（該停用由頁面自己的計時器處理；bfcache 還原時 cooldown 早已過，解除亦可，但以按鈕上有 `data-original-text` 為準才還原）。
- [ ] **Step 3:** 標記 Index 兩個開單表單與佇列 5 種表單。佇列區由 `MobileOrderAlert` 局部重載（innerHTML 置換），事件委派在 document 上，新載入表單自動有效。
- [ ] **Step 4:** `dotnet build` 通過；`dotnet test tests/ManTingEats.Tests` 全過。
- [ ] **Step 5:** Commit `fix(v48): 開單與手機點單佇列防連點`。

### Task 2：結帳後回點餐頁、大字找零（B3）

**Files:**
- Modify: `Controllers/OrderController.cs:1071-1075`（`Checkout` 成功分支）
- Modify: `Views/Order/Index.cshtml:34-44`（橫幅與 cooldown）
- Modify: `Views/Order/Details.cshtml:76` 及其他提到結帳後畫面的「？說明」文字（若有）
- Test: `tests/ManTingEats.Tests/OrderControllerTests.cs`

**Interfaces:**
- Produces: TempData 鍵 `CheckedOutOrderNumber`（string，`OrderNumberText.Format(order, TaipeiTime.BusinessToday)` 的結果，與列表顯示一致）、`CheckedOutChange`（string，找零整數，如 `"120"`）、`CheckedOutDiscountNote`（string?，有折扣時 `"折扣 $X，應收 $Y"`）。

- [ ] **Step 1: 失敗測試** `Checkout_AllPrintedAndPaid_CompletesOrder` 改為斷言 `RedirectToActionResult.ActionName == "Index"`、`TempData["CheckedOutOrderNumber"]` 為該單號、`TempData["CheckedOutChange"] == "<收款-應收>"`；新增 `Checkout_WithDiscount_SetsDiscountNote`（`"折扣 $X，應收 $Y"`）、`Checkout_ExactAmount_ChangeIsZero`（`"0"`）。既有的失敗案例（收款不足、並行衝突、未出單擋下）仍斷言導回 `Details`。
- [ ] **Step 2:** 跑測試確認失敗。
- [ ] **Step 3:** `Checkout` 成功時設上述三個 TempData、`RedirectToAction(nameof(Index))`；移除原 `TempData["Success"]` 結帳訊息。`Index.cshtml`：`createCooldown = printedOrderNumber is not null || checkedOutOrderNumber is not null`；結帳橫幅沿用 `printed-banner` 樣式：大字 `#單號 已結帳　找零 $N`，有 `CheckedOutDiscountNote` 時下方小字。
- [ ] **Step 4:** 測試全過。
- [ ] **Step 5:** Commit `feat(v48): 結帳後回點餐頁並大字顯示找零`。

### Task 3：空單直接取消（B7）

**Files:**
- Modify: `Models/OrderSearchViewModel.cs`（`OrderIndexViewModel`）
- Modify: `Controllers/OrderController.cs`（`Index` 組 ViewModel 處，約 :51-60）
- Modify: `Views/Order/Index.cshtml:95-124`
- Test: `tests/ManTingEats.Tests/OrderControllerTests.cs`

**Interfaces:**
- Consumes: Task 1 的 `data-submit-once`。
- Produces: `OrderIndexViewModel.EmptyOrderIds`（`IReadOnlySet<int>`，預設空集合）。

- [ ] **Step 1: 失敗測試** `Index_EmptyOrderIds_OnlyOrdersWithoutItems`：三張未結帳單——無品項、有待出單（未出單）品項、已出單品項——只有第一張在 `EmptyOrderIds`。另加 `CancelPendingItems_EmptyOrder_RedirectsToIndex`（若既有測試已涵蓋則斷言即可，不重複）。
- [ ] **Step 2:** 跑測試確認失敗。
- [ ] **Step 3:** `Index` 以一次查詢取得 `Status == Open && !Items.Any()` 的訂單 Id 填入。列表：在 `EmptyOrderIds` 中的單顯示灰色「空單」標籤（`badge` 灰色系，比照既有 badge 樣式），右側放 `CancelPendingItems` 表單（`orderId` hidden、`data-submit-once`、`onsubmit="return confirm('取消 #單號（空單）？');"`），按鈕「取消」，樣式比照 `open-order-checkout` 位置（需疊在 stretched-link 之上，同既有結帳按鈕的做法）。
- [ ] **Step 4:** 測試全過。
- [ ] **Step 5:** Commit `feat(v48): 未結帳列表空單標示並可直接取消`。

### Task 4：出單失敗中文紅框（B4）

**Files:**
- Create: `Services/PrintFailureMessage.cs`
- Modify: `Controllers/OrderController.cs:553-560`（`PrintResult` 失敗分支）
- Modify: `Views/Order/Details.cshtml`（「確認訂單」表單上方 :257 一帶、「補印出單」:659 一帶）
- Test: `tests/ManTingEats.Tests/PrintFailureMessageTests.cs`、`OrderControllerTests.cs:952`（`PrintResult_Failed_ShowsWarningAndRedirects`）

**Interfaces:**
- Produces: `public static class PrintFailureMessage { public static string For(string? printCode, bool isReprint); }`；TempData 鍵 `PrintFailure`（string）。

- [ ] **Step 1: 失敗測試**（文字照抄）：
  - `For("4", false)` == `出單失敗：連不到印表機。請檢查印表機電源與 USB 線，再按下方「確認訂單」重印。`
  - `For("1", false)` == `出單失敗：請檢查紙張、蓋子、電源與 USB 線，再按下方「確認訂單」重印。（代碼 1）`
  - `For("4", true)` == `補印失敗：連不到印表機。請檢查印表機電源與 USB 線，再按下方「補印出單」重印。`
  - `For("1", true)` == `補印失敗：請檢查紙張、蓋子、電源與 USB 線，再按下方「補印出單」重印。（代碼 1）`
  - `For(null, false)`／`For("", false)`：同一般文字但不附「（代碼 …）」。
  - `PrintResult_Failed_ShowsWarningAndRedirects` 改為斷言 `TempData["PrintFailure"] == PrintFailureMessage.For("1", false)` 且 `TempData["Warning"]` 為 null、仍導回 `Details`。
- [ ] **Step 2:** 跑測試確認失敗。
- [ ] **Step 3:** 實作；`PrintResult` 改設 `TempData["PrintFailure"]`，日誌不變。`Details.cshtml`：讀 `TempData["PrintFailure"]`，在「確認訂單」表單（或補印按鈕）正上方輸出 `alert alert-danger`（無關閉鈕、`role="alert"`）。若頁面此時沒有該按鈕（例如另一台已出完單），在頁面上方以同樣紅框顯示，不可遺失訊息。
- [ ] **Step 4:** 測試全過。
- [ ] **Step 5:** Commit `fix(v48): 出單失敗改中文說明並顯示在按鈕旁`。

### Task 5：送出被擋時保留清單（缺陷 2）

**Files:**
- Modify: `Controllers/OrderController.cs:370-383`（`AddItems` 成功分支）
- Modify: `Views/Order/Details.cshtml`（清單腳本 :946 起、`renderCart` :1054、`data-discards-cart` 表單處理、`cartForm` 資料屬性）
- Test: `tests/ManTingEats.Tests/OrderControllerTests.cs`

**Interfaces:**
- Produces: TempData 鍵 `CartAccepted`（bool true，只在加點存檔成功時設定，iPad 與手機都設）；`cartForm` 上 `data-cart-accepted="true|false"`、`data-order-open="true|false"`、`data-has-error="true|false"`（本次載入是否有 `TempData["Error"]`）。sessionStorage 鍵 `mte-cart-<orderId>`，值 `{ savedAt: <ms>, lines: cart }`。
- Consumes: Task 6 會在 `renderCart` 中加捲動標亮，兩者都改 `renderCart`，Task 6 在本任務之後。

- [ ] **Step 1: 失敗測試** `AddItems_Success_SetsCartAccepted`（iPad 與手機各一）；`AddItems_Blocked_DoesNotSetCartAccepted`（例如下架品項或超過待出單上限）。
- [ ] **Step 2:** 跑測試確認失敗。
- [ ] **Step 3:** 後端加 `TempData["CartAccepted"] = true`。前端：
  - `saveCart()`：`cart` 為空則 `removeItem`，否則寫入；在 `renderCart()` 結尾呼叫（所有變動都經過 renderCart）。所有 `sessionStorage` 存取包 try/catch，失敗時當作沒有暫存。
  - 載入時（建立 `cart` 後、第一次 `renderCart` 前）：`data-cart-accepted` 為 true 或 `data-order-open` 為 false → 刪除暫存；否則讀暫存，`Date.now() - savedAt > 3*60*60*1000` → 刪除；否則逐列檢查 `document.querySelector('.menu-item-card[data-menu-item-id="<id>"]')`（以實際卡片屬性為準），找不到的列移除並收集品名；其餘放回 `cart`。
  - 還原後在清單上方顯示提示（`#cartRestoreNotice`，`text-success small` 或 info 樣式）：`data-has-error` 為 true →「清單已保留，請修正後再送出」，否則「已還原上次未送出的清單」；有移除品項時另起一行「某某、某某已下架，已從清單移除」（品名比照 v47 去 emoji、以「、」連接，可用頁面上既有的品名資料）。
  - `data-discards-cart` 的表單送出時（取消訂單、作廢等既有標記）刪除暫存。
  - 送出加點時不刪除（成功由伺服器旗標決定）。
- [ ] **Step 4:** 測試全過。
- [ ] **Step 5:** Commit `fix(v48): 送出被擋下時保留本次點餐清單`。

### Task 6：送出按鈕固定在右側底部、新品項捲到並標亮（B1）

**Files:**
- Modify: `Views/Order/Details.cshtml:227-245`（本次點餐卡片結構）、`renderCart`／加入清單處
- Modify: `wwwroot/css/site.css:562-591`（≥992px 規則）

**Interfaces:**
- Consumes: Task 5 後的 `renderCart`。

- [ ] **Step 1:** ≥992px：送出表單（含 `#cartDineInOnlyWarning`、`#cartLimitWarning`、`#cartSubmit`）放在右側面板可視範圍底部固定（`position: sticky; bottom: 0` 於 `.order-side-panel` 捲動框內，加背景與上邊線），不隨清單長度移動。按鈕文字已含份數與金額（v24，`送出並出單 N 份（$X）`），即 PRD「本次合計」，不另加一行。
- [ ] **Step 2:** 加入新列或份數合併到既有列時，該列 `scrollIntoView({ block: 'nearest' })` 並加 `cart-line-flash` class 約 1 秒（CSS 淡出背景）。只在「加入」時觸發；改份數、改備註、刪除、還原（Task 5）不觸發。
- [ ] **Step 3:** <992px（直放、手機）版面不變。
- [ ] **Step 4:** `dotnet build`、測試全過；本機 Chrome 於 1024×768、1180×820 確認（主控實測時做）。
- [ ] **Step 5:** Commit `feat(v48): 送出按鈕固定在右側底部並標亮新加入品項`。

### Task 7：手機點單提醒移到選單列（缺陷 3）

**Files:**
- Modify: `Views/Shared/_Layout.cshtml`（:127-129 移除內容區的元件呼叫；選單列 brand 與 toggler 之間或右側、collapse 之外放元件）
- Modify: `Views/Shared/Components/MobileOrderAlert/Default.cshtml`（標記改成精簡徽章與圖示按鈕；腳本邏輯保留）
- Modify: `wwwroot/css/site.css`
- Modify: `Views/Order/Index.cshtml:30`（「？說明」中「提醒列旁」等文字）

- [ ] **Step 1:** 元件改為輸出於選單列，在 `.navbar-collapse` 之外，任何寬度都看得到（直放時位於收合按鈕旁）。
  - 徽章：`📱 N` 加「待確認」字樣（窄寬度可只顯示 `📱 N`），連結不變（`Order/Index#mobile-queue`），閃動 flash 不變。
  - 提示音：三種狀態以 44px 圖示按鈕呈現——紅色 🔇（未開啟且有待確認）、低調開啟按鈕（未開啟、無待確認、僅點餐頁）、🔔（已開啟）。
  - 錯誤文字 `#mobileOrderSoundError` 改為 `position: fixed` 的浮動提示，不佔版面。
  - 既有的 id 與 data 屬性保留，腳本只做必要調整。
- [ ] **Step 2:** 徽章與按鈕出現、消失時選單列高度不變、內容區不移動：用 `visibility`／固定寬度或選單列 `flex-wrap: nowrap` 的方式確保 1024px 不換行；以實測為準。
- [ ] **Step 3:** 移除內容區原本的提醒條與提示音列；更新「？說明」文字（提醒在畫面上方選單列）。
- [ ] **Step 4:** `dotnet build`、測試全過（`MobileOrderAlert` 相關測試若斷言標記，依新標記調整，不刪除測試意圖）。
- [ ] **Step 5:** Commit `fix(v48): 手機點單提醒移到選單列，不再推動版面`。

### Task 8：改版通知與文件（缺陷 4）

**Files:**
- Modify: `Views/Shared/_WhatsNew.cshtml`（版本鍵 `v48` 與內容，照 PRD 第 5 節 6 條）
- Modify: `docs/operations.md`（部署步驟加「有店員看得到的變動，就更新 `_WhatsNew` 的版本鍵和內容」）
- Modify: `.github/MEMORY.md`（進度行、v48 條目：變更內容、決策原因、驗證結果、**尚未部署**、無 Migration；店內需知）

- [ ] **Step 1:** 更新 `_WhatsNew`，註解比照既有（說明 v48 合併 v43～v48 的變動）。
- [ ] **Step 2:** 更新 `operations.md`、`MEMORY.md`（驗證結果待主控實測後補，先寫測試數與審查結果的位置）。
- [ ] **Step 3:** `dotnet build`、測試全過。
- [ ] **Step 4:** Commit `docs(v48): 改版通知 v48 與文件`。

---

## 驗證（主控於最終審查後執行）

- `dotnet test tests/ManTingEats.Tests` 全過。
- 本機以 worktree 重建 web，Chrome 實測 PRD 第 12 節各項（連點、清單還原 5 種情境、選單列徽章與提示音、改版通知、1024×768／1180×820 送出鈕、結帳橫幅、出單失敗紅框（以 `PrintResult?passprnt_code=4` 模擬）、空單取消）。測試資料測完刪除並回報。
