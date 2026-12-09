# v46 修改品項與改單出單 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 未送出與已送出的品項都能修改加料、份數、辣度、備註；已出單的改完印「改單」給廚房。

**Architecture:**
- `OrderItem` 新增 `PrintedSnapshot` 欄位，記下改單前廚房手上的內容；已出單品項被修改時 `IsPrinted` 設回 false，沿用既有「待出單」機制出改單、擋結帳。
- 「出過單」的判斷改用 `OrderItem.SentToKitchen`（`IsPrinted || PrintedSnapshot != null`）。
- 修改由 `OrderController.EditItem` 處理，驗證放在 `OrderItemFactory.ApplyEditAsync`，比較與差異放在純函式服務 `OrderItemSnapshot`。
- 出單時把待出單品項分成改單與加點兩區，印在同一張。

**Tech Stack:** ASP.NET Core 10 MVC、EF Core 9（Pomelo MySQL；測試 SQLite in-memory）、xUnit、System.Text.Json。

**Spec:** `docs/prd/v46.md`

## Global Constraints

- 註解、畫面文字用繁體中文，註解說明「為什麼」；改到的頁面同步更新「？說明」（DEVELOPMENT 7.2）。
- 只限未結帳（`OrderStatus.Open`）訂單；內用、外帶規則相同。
- 份數 1～99，不能改成 0（要刪請按「移除」）；加料每份數量 1～99；辣度 1～7；備註 ≤100 字（`OrderItem.Note`），用 `TextInput.Clean`。
- 待出單上限 `OrderLimits.MaxPendingItems`（20 列）；訂單總額上限 `OrderLimits.MaxOrderTotal`。
- 計價：品項 `UnitPrice` 維持快照；原有加料維持名稱與價格快照，只改數量；新加的加料用目前價格且須 `IsActive`。
- 下架品項（`MenuItem.IsActive=false`）可減份數、改辣度與備註、拿掉加料，不可加份數或加量；停用加料可保留、減量、移除，不可加量。
- 辣度只在原本 `SpiceLevel != null` 時可改；原本為 null 時忽略送來的辣度。
- 出單標題字串照用：`全　單`、`加　點`、`改　單`、`改單＋加點`（全形空白）。改單有變的欄位印「原 → 新」並加粗。
- 修改已出單品項時寫 Information log（店員、單號、品項、各欄位原 → 新、金額原 → 新）。
- 成功訊息格式：`已修改。金額 $240 → $120（少 $120）`；增加時寫「多 $N」；金額不變時只寫「已修改。」。
- SQLite 測試不支援 decimal 彙總：金額取回記憶體再加總。觸控目標 44px。
- 已出單品項被移除不印取消單（維持 v43.4）；結帳後不能修改。

## Review Focus

1. 唯一一道已出單品項被修改後還沒印改單：整張單不可被「取消」刪除、作廢不可刪掉它、仍不可當最後一道移除、出單不可再印全單與顧客聯 → Task 1 測試。
2. 修改後還沒印改單就按結帳 → 擋下（待出單規則） → Task 2 測試 `Checkout_EditedPrintedItemNotReprinted_Blocked`。
3. 兩台 iPad 同時修改同一道：後存的被 `baseline` 擋下，不得蓋掉前者；改不同道則自動重試成功 → Task 2 測試。
4. 修改已出單品項兩次才出單：改單的「原」是第一次修改前的內容（廚房手上的） → Task 2 測試。
5. 已停用加料或下架品項的修改：保留、減量可，加量擋下且不丟例外 → Task 2 測試。

---

### Task 1：原內容欄位、OrderItemSnapshot、「出過單」判斷改用 SentToKitchen

**Files:**
- Modify: `Models/Entities/OrderItem.cs`（新增 `PrintedSnapshot`、`SentToKitchen`）
- Modify: `Data/AppDbContext.cs`（`PrintedSnapshot` 用 text 型別，不設長度）
- Create: `Migrations/*_AddOrderItemPrintedSnapshot.cs`（`dotnet ef migrations add AddOrderItemPrintedSnapshot`）
- Create: `Services/OrderItemSnapshot.cs`
- Modify: `Services/OrderTicket.cs`（`IsFirstBatch`、`MarkPrinted`）
- Modify: `Controllers/OrderController.cs`（`CancelPendingItems` :670、`RemoveItem` :717/:725、`Void` :873/:887）
- Modify: `Views/Order/Details.cshtml`（:98 `hasPrintedItems`、:532 移除確認、:546 作廢區塊）
- Test: `tests/ManTingEats.Tests/OrderItemSnapshotTests.cs`（新）、`OrderTicketTests.cs`、`OrderControllerTests.cs`

**Interfaces:**
- Produces:
  - `OrderItem.PrintedSnapshot : string?`（JSON；只在已出單品項被改、改單未印時有值）
  - `OrderItem.SentToKitchen : bool`（`[NotMapped]` 唯讀：`IsPrinted || PrintedSnapshot != null`）
  - `sealed record ItemContent(int Quantity, int? SpiceLevel, string? Note, IReadOnlyList<ItemAddOnContent> AddOns)`
  - `sealed record ItemAddOnContent(int AddOnId, string Name, int Quantity)`
  - `sealed record FieldDiff(string Label, string Before, string After, bool Changed)`
  - `static class OrderItemSnapshot`：
    - `ItemContent Capture(OrderItem item)`
    - `string Serialize(ItemContent content)`（`JavaScriptEncoder.UnsafeRelaxedJsonEscaping`）
    - `ItemContent? Parse(string? json)`（null 或無法解析回 null，不丟例外）
    - `bool SameContent(ItemContent a, ItemContent b)`（加料依 AddOnId 排序後比較；Note null 與空字串視為相同）
    - `IReadOnlyList<FieldDiff> Diff(ItemContent before, ItemContent after)`（固定四列，Label 依序為「份數」「辣度」「加料」「備註」；加料格式 `名稱 x數量` 以「、」連接，無加料為「不加」；備註空為「（無）」；辣度 null 為「—」）
    - `string Fingerprint(OrderItem item)`（Capture 後 Serialize 的 SHA-256 前 16 個十六進位字元）
  - `OrderTicket.MarkPrinted` 標記時一併把 `PrintedSnapshot` 設為 null。

- [ ] **Step 1: 寫失敗測試**
  - `OrderItemSnapshotTests`：
    - `Capture_RoundTripsThroughJson_WithChinese`：Serialize 結果含「起司」原字（不含 `\u`），Parse 後 `SameContent` 為 true。
    - `SameContent_AddOnOrderIgnored`
    - `SameContent_NullAndEmptyNoteEqual`
    - `Diff_QuantityDecrease_ShowsBeforeAfter`：份數 2→1 → `("份數","2","1",true)`。
    - `Diff_AddOnRemoved_ShowsNone`：`("加料","蛋 x1","不加",true)`。
    - `Diff_NoteCleared`：`("備註","不要蔥","（無）",true)`。
    - `Parse_Garbage_ReturnsNull`
    - `Fingerprint_ChangesWhenAnyFieldChanges`（份數、辣度、備註、加料數量各改一次都不同）
  - `OrderTicketTests`：
    - `IsFirstBatch_EditedPrintedItemOnly_ReturnsFalse`（唯一品項 `IsPrinted=false`、`PrintedSnapshot` 有值）
    - `MarkPrinted_ClearsSnapshot`
    - `MarkPrinted_IdNotInList_KeepsSnapshot`
  - `OrderControllerTests`（建一張只有一道品項、`IsPrinted=false`、`PrintedSnapshot` 有值的未結帳單）：
    - `CancelPendingItems_OnlyEditedPrintedItem_Blocked`：訂單仍存在。
    - `Void_EditedPrintedItem_NotDeleted`：作廢成功且品項仍在。
    - `RemoveItem_LastSentToKitchenItemEdited_Blocked`

- [ ] **Step 2: 執行確認失敗**
  Run: `dotnet test tests/ManTingEats.Tests --filter "FullyQualifiedName~OrderItemSnapshot|FullyQualifiedName~OrderTicketTests|FullyQualifiedName~OrderControllerTests"`
  Expected: 編譯失敗或上列測試 FAIL。

- [ ] **Step 3: 實作**
  - 實體欄位、`SentToKitchen`、AppDbContext 欄位型別、Migration（檢查 Up 只 AddColumn、Down 只 DropColumn）。
  - `OrderItemSnapshot`（`Services/OrderItemSnapshot.cs`，三個 record 放同檔）。
  - 把「廚房收過這道」的判斷改用 `SentToKitchen`：`OrderTicket.IsFirstBatch`；`OrderController` 的 `CancelPendingItems`（:670）、`RemoveItem`（:717 最後一道、:725 寫 log 的判斷）、`Void`（:873 是否成立、:887 只刪 `!SentToKitchen` 的品項）；`Details.cshtml` 的 `hasPrintedItems`（:98）、移除確認（:532）、作廢區塊（:546）。
  - 「待出單」判斷（`!IsPrinted`）一律不動。

- [ ] **Step 4: 執行確認通過**，再跑完整測試 `dotnet test tests/ManTingEats.Tests`（基準 572）。

- [ ] **Step 5: Commit** `feat: 品項原內容欄位與出過單判斷（v46 Task 1）`

---

### Task 2：EditItem（修改已送出品項）

**Files:**
- Modify: `Models/Commands/OrderCommands.cs`（新增 `EditOrderItemCommand`）
- Modify: `Services/OrderItemFactory.cs`（新增 `ApplyEditAsync`，抽出加料讀取檢查與 `BuildAsync` 共用）
- Modify: `Controllers/OrderController.cs`（新增 `EditItem`、`ApplyEditItemAsync`）
- Test: `tests/ManTingEats.Tests/OrderControllerTests.cs`、`OrderConcurrencyTests.cs`

**Interfaces:**
- Consumes: Task 1 的 `OrderItemSnapshot.Capture/Serialize/Parse/SameContent/Diff/Fingerprint`、`OrderItem.PrintedSnapshot`。
- Produces:
  - `sealed record EditOrderItemCommand([Range(1, 99)] int Quantity, [StringLength(100)] string? Note, [Range(1, 7)] int? SpiceLevel, List<AddOnSelectionCommand>? AddOns)`
  - `Task<string?> OrderItemFactory.ApplyEditAsync(OrderItem item, EditOrderItemCommand c)`：回傳錯誤訊息或 null；直接修改 `item`（含 `AddOns` 增刪，刪除時 `_db.OrderItemAddOns.Remove`）；不處理快照與 `IsPrinted`。
  - `[HttpPost, ValidateAntiForgeryToken] Task<IActionResult> OrderController.EditItem(int orderId, int orderItemId, string? baseline, EditOrderItemCommand command)` → 一律導回 `Details/{orderId}`（`TempData["Error"]`／`TempData["Success"]`）。
  - 已出單品項修改成功且為 iPad 時設 `TempData["AutoPrint"] = true`（判斷 iPad 的方式沿用 `AddItems` 送出即出單的既有寫法）；手機時成功訊息加「請到 iPad 出改單」。

- [ ] **Step 1: 寫失敗測試**（`OrderControllerTests`，用 `OrderControllerTestHost`）
  - 修改狀態：
    - `EditItem_PendingItem_UpdatesInPlaceWithoutSnapshot`
    - `EditItem_PrintedItem_SetsPendingAndCapturesSnapshot`：`IsPrinted=false`、`Parse(PrintedSnapshot)` 等於修改前內容。
    - `EditItem_PrintedItemEditedTwice_KeepsFirstSnapshot`
    - `EditItem_RevertToSnapshot_ClearsSnapshotAndMarksPrinted`
    - `EditItem_NoChange_NotSaved`：`TempData["Error"]=="沒有變更"`、`Version` 不變。
  - 計價與限制：
    - `EditItem_RecalculatesTotal_WithAddOnsPerServing`：單價 100、加料 20 x1、份數 2→3 → TotalAmount 360、成功訊息 `已修改。金額 $240 → $360（多 $120）`。
    - `EditItem_ExistingAddOn_KeepsSnapshotPrice`（加料目前價格已改，舊加料數量 +1 仍用快照價）
    - `EditItem_NewAddOn_UsesCurrentPrice`
    - `EditItem_NewInactiveAddOn_Rejected`
    - `EditItem_ExistingInactiveAddOn_CanKeepOrDecreaseButNotIncrease`
    - `EditItem_InactiveMenuItem_CanDecreaseButNotIncrease`
    - `EditItem_SpiceIgnoredWhenItemHasNoSpice`
    - `EditItem_QuantityZero_Rejected`
    - `EditItem_OverMaxPendingItems_Rejected`（已有 20 列待出單，修改已出單品項 → 擋下，訂單不變）
    - `EditItem_OverMaxOrderTotal_Rejected`
  - 狀態與並行：
    - `EditItem_CompletedOrVoidedOrder_Rejected`
    - `EditItem_StaleBaseline_Rejected`：錯誤含「請重新整理」。
    - `EditItem_PrintedItem_SetsAutoPrintOnIPad`、`EditItem_PendingItem_NoAutoPrint`
    - `Checkout_EditedPrintedItemNotReprinted_Blocked`
  - `OrderConcurrencyTests`：
    - `EditItem_ConcurrentChangeOnOtherItem_RetriesOnce`
    - `EditItem_ConflictsTwice_ShowsConflict`
    - `Version_EditItem_IncrementsOnce`

- [ ] **Step 2: 執行確認失敗**
  Run: `dotnet test tests/ManTingEats.Tests --filter "FullyQualifiedName~EditItem|FullyQualifiedName~Checkout_EditedPrinted"`
  Expected: 編譯失敗或 FAIL。

- [ ] **Step 3: 實作 `ApplyEditAsync`**
  - 讀品項以 `MenuItemId` 查、不加 `IsActive` 條件；下架時份數不可大於原份數。
  - 加料：同一 AddOnId 重複送來時合併數量（上限 99）；既有加料保留快照、只改數量；停用的既有加料不可加量；新加料須啟用、用目前名稱與價格；不在命令中的既有加料移除。
  - 品項目前不開放加料（`SupportsAddOns=false`）時不可新增加料，既有的照停用規則。
  - 辣度：原本 null 時忽略；備註 `TextInput.Clean`。

- [ ] **Step 4: 實作 `EditItem` / `ApplyEditItemAsync`**
  - `SaveWithOneRetryAsync(orderId, nameof(EditItem), ...)`；在 loadAndApply 內依序：找不到 → NotFound；ModelState 無效 → 錯誤；非 Open → 「訂單已鎖定，無法修改」；`baseline != Fingerprint(item)` → 「這道剛被其他裝置修改，請重新整理後再操作。」。
  - 記下 `before = Capture(item)`、原金額、原 `IsPrinted`、`snapshot = Parse(item.PrintedSnapshot)`；呼叫 `ApplyEditAsync`；`SameContent(before, Capture(item))` → 「沒有變更」不存檔。
  - 快照規則：原 `IsPrinted` 為 true → `PrintedSnapshot = Serialize(before)`、`IsPrinted=false`；已有快照 → 保留；修改後與快照 `SameContent` → `PrintedSnapshot=null`、`IsPrinted=true`。
  - 上限：`pendingCount + (原 IsPrinted 且修改後仍待出單 ? 1 : 0) > MaxPendingItems` 擋下；重算 `TotalAmount`（`ComputeTotal`）超過 `MaxOrderTotal` 擋下。
  - 成功後寫 log（已出單或改單待出時用 Information，含 `Diff` 各欄位原 → 新與金額），設成功訊息與 AutoPrint。

- [ ] **Step 5: 執行確認通過**，再跑完整測試。

- [ ] **Step 6: Commit** `feat: 修改已送出品項（v46 Task 2）`

---

### Task 3：改單出單

**Files:**
- Modify: `Controllers/OrderController.cs`（`ConfirmPrint` :470-495）
- Modify: `Models/PrintTicketViewModel.cs`
- Modify: `Views/Order/_Ticket.cshtml`
- Test: `tests/ManTingEats.Tests/OrderControllerTests.cs`、`OrderTicketTests.cs`

**Interfaces:**
- Consumes: Task 1 的 `ItemContent`、`FieldDiff`、`OrderItemSnapshot.Parse/Capture/Diff`、`OrderTicket.MarkPrinted` 清快照。
- Produces:
  - `PrintTicketViewModel.ChangedItems : IReadOnlyList<ChangedTicketItem>`（預設空清單）
  - `sealed record ChangedTicketItem(OrderItem Item, IReadOnlyList<FieldDiff> Diffs)`（放 `Models/PrintTicketViewModel.cs`）
  - `static string OrderTicket.Title(bool isFirstBatch, bool hasChanged, bool hasAdded)`：依 Global Constraints 回傳四種標題之一。

- [ ] **Step 1: 寫失敗測試**
  - `OrderTicketTests`：`Title_ReturnsExpected`（四種組合，全單優先）。
  - `OrderControllerTests`：
    - `ConfirmPrint_ChangedAndNewItems_TitleAndSections`：標題 `改單＋加點`、`ChangedItems` 1 筆且 Diffs 份數 Changed、`Items` 只含新加點品項、回呼 items 參數含兩者 Id。
    - `ConfirmPrint_ChangedOnly_TitleIsChangeTicket`
    - `MarkPrinted_AfterChangeTicket_ClearsSnapshot`（走 `PrintResult`/`MarkPrinted` 流程）
    - `MarkPrinted_TakeoutAfterChangeTicket_AutoCheckout`

- [ ] **Step 2: 執行確認失敗**（`--filter "FullyQualifiedName~ConfirmPrint|FullyQualifiedName~Title_|FullyQualifiedName~AfterChangeTicket"`）

- [ ] **Step 3: 實作**
  - `ConfirmPrint`：第一次出單維持全單（`Items` 為全部）；否則待出單品項中 `PrintedSnapshot != null` 的轉成 `ChangedTicketItem`（`Diff(Parse(snapshot), Capture(item))`），其餘放 `Items`；`ResultPath` 的 items 仍為全部待出單品項 Id。`TotalLabel` 非全單時沿用「訂單目前總金額」。
  - `_Ticket.cshtml`：`ChangedItems` 不為空時先印「改單」區塊：每道一行品名（`StripEmoji`）＋新份數＋新金額，再四行「標籤：值」，`Changed` 時印 `原 → 新` 並 `<strong>`，原、新值都先 `StripEmoji`；區塊後虛線，再印既有加點區塊；`Items` 為空時不印加點區塊。

- [ ] **Step 4: 執行確認通過**，再跑完整測試。

- [ ] **Step 5: Commit** `feat: 改單出單（v46 Task 3）`

---

### Task 4：前端修改介面與說明

**Files:**
- Modify: `Views/Order/Details.cshtml`
- Test: 前端行為不寫自動測試；若伺服器端新增 view model 欄位或 data 屬性來源，補對應測試。

**Interfaces:**
- Consumes: Task 2 的 `EditItem` 表單欄位（`orderId`、`orderItemId`、`baseline`、`Quantity`、`Note`、`SpiceLevel`、`AddOns[j].AddOnId`、`AddOns[j].Quantity`）；Task 1 的 `SentToKitchen`、`OrderItemSnapshot.Fingerprint/Parse`。

- [ ] **Step 1: 未送出「本次點餐」清單可修改**
  - 點清單中某一列（品名區域，不含 −／＋／✕／備註連結）打開客製化面板，帶入該列的辣度、加料、備註、份數；面板按鈕改為「儲存修改」；儲存後更新該列；若與另一列內容完全相同則合併份數（沿用加入清單的比對函式）。只動前端購物車，不送伺服器。

- [ ] **Step 2: 已送出品項的「修改」**
  - 明細表每列在「移除」旁加「修改」按鈕（44px、與移除隔開，只在 `Open` 顯示），以 `data-*` 帶入：品項 Id、MenuItemId、分類 Id、品名、單價快照、份數、辣度（null 表示不可調）、備註、加料 JSON（Id、名稱、快照價、數量、目前是否啟用）、`SentToKitchen`、`baseline`（`Fingerprint`）、品項是否下架。
  - 客製化面板編輯模式：標題「修改：品名（$單價）」、按鈕「儲存修改」；辣度區只在原本有辣度時顯示；加料區在品項開放加料或原本有加料時顯示；停用加料臨時插入一列並標「（已停用）」（關閉面板時移除），停用與下架時不可加量；份數最小 1，旁加小字「不要了請按移除」；下架品項份數上限為原份數。
  - 面板改為未結帳就產生（目前只在有上架品項時產生）；快選備註函式改為可直接傳分類 Id。
  - 送出：組隱藏表單 POST `EditItem`；`SentToKitchen` 時先 `confirm('這道已出單，儲存後會印改單給廚房。確定修改？')`。
  - 有 `PrintedSnapshot` 的品項在明細與右側摘要標「改單待出」，並以小字顯示「原：份數・辣度・加料・備註」；右側摘要連結文字「明細／移除」改「明細／修改」；結帳下方提示改為「尚有 N 份未出單（含改單）」（有改單時）。

- [ ] **Step 3: 「？說明」**（Details.cshtml :46-55）新增：「已送出的品項要改份數、辣度、加料或備註：在下方明細按**修改**，改好按**儲存修改**。已出單的會自動印一張**改單**給廚房；改單沒印出來前不能結帳。不要了請按**移除**。」另一條：「右側本次點餐清單點品名可修改辣度、加料、備註。」

- [ ] **Step 4: 建置與完整測試** `dotnet build && dotnet test tests/ManTingEats.Tests`

- [ ] **Step 5: Commit** `feat: 修改品項介面與說明（v46 Task 4）`

---

## 收尾（控制者）

- 最終整支分支審查、本機 Chrome 實測（PRD 第 8 節本機實測項目），測完刪除測試資料並回報。
- `.github/MEMORY.md` 新增 v46 條目與「目前進度與下一步」（部署需套用 Migration `AddOrderItemPrintedSnapshot`；店內需知「點錯直接按修改，已出單的會多印一張改單」）。
- squash 成 `feat: 修改品項與改單出單（v46）`；commit、合併、push 前先問使用者。
