# 員工餐與 header 選單加大 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 員工在 iPad 點員工餐（只記品項與份數），店長在支出記錄逐筆補成本產生「員工餐」支出，營收報表品項排行加「員工餐」欄；同時加大 header 選單。

**Architecture:** 新增 `StaffMeal`／`StaffMealItem` 兩張表（Migration 只新增）；`StaffMealController` 負責點選與送出（所有登入者），填成本放在 `ExpenseController`（店長），以 `StaffMeal.ExpenseId` 連結自動產生的支出（支出刪除時 SET NULL，員工餐回到待填）。報表在 `MenuItemSales` 加 `StaffMealQuantity`。

**Tech Stack:** ASP.NET Core 10 MVC、EF Core 9（Pomelo MySQL；測試 SQLite EnsureCreated）、Bootstrap 5、xUnit。

**Spec:** `docs/prd/v41.md`

## Global Constraints

- 程式碼註解繁體中文，說明「為什麼」，標註 `（v41）`；命名與風格比照鄰近程式。
- 專案規定：**程式、測試、文件（含 MEMORY）放同一個 commit**，commit／push 前先問使用者；因此各 Task 不各自 commit，最後 Task 7 一次 commit。
- 營業日一律用 `TaipeiTime.BusinessToday`（06:00 切換）。
- 員工餐上限：每筆最多 20 種品項、單品最多 20 份（常數 `StaffMealLimits.MaxLines = 20`、`MaxQuantity = 20`）。
- 成本金額檢查同一般支出：1～10,000,000 的整數（沿用 `Range` 與 `[WholeAmount]`）。
- 支出備註上限 200 字；自動備註超過時截斷並以「…」結尾。
- 新列舉值 `ExpenseCategory.StaffMeal` 加在最後，顯示文字「員工餐」。
- 本次不碰點餐頁（`Views/Order/Details.cshtml`）的行為。

## Review Focus

1. 兩台裝置同時對同一筆員工餐按「填入」→ 只能產生一筆支出（第二次回「此筆員工餐已填成本」）。Task 3 加測試 `FillStaffMealCost_Twice_CreatesOneExpense`。
2. 品項在員工餐送出後被改名或下架 → 舊紀錄、支出備註、報表份數仍正確（品名用快照，報表以 MenuItemId 統計、已下架品項有員工餐份數時仍列出）。Task 4 加測試 `Report_InactiveItemWithStaffMeal_IsListed`。
3. 竄改送出同一品項兩行、份數 0 或負數、不存在的品項 → 擋下或合併，不得存出 0 份。Task 2 加測試 `Create_DuplicateLines_AreMerged_AndInvalidRejected`。
4. 跨營業日：凌晨 01:00 送出的員工餐算前一晚營業日，報表與支出日期一致。Task 2 測試斷言 `BusinessDate == TaipeiTime.BusinessToday`；Task 3 斷言支出日期＝員工餐營業日（非填成本當天）。
5. 一般員工直接 POST 填成本或刪除 → 403（`[Authorize(Roles = AppRoles.Manager)]`）。Task 2／3 以 `AccountPermissionTests` 的反射方式加測試。

---

### Task 1: 資料表與支出分類

**Files:**
- Create: `Models/Entities/StaffMeal.cs`、`Models/Entities/StaffMealItem.cs`
- Modify: `Models/Enums/ExpenseCategory.cs`、`Models/Extensions/EnumDisplayExtensions.cs`、`Data/AppDbContext.cs`
- Create: `Migrations/<timestamp>_AddStaffMeal.cs`（`dotnet ef migrations add AddStaffMeal`）
- Test: `tests/ManTingEats.Tests/StaffMealControllerTests.cs`（新檔，本 Task 先放資料層測試）

**Interfaces:**
- Produces:
  - `StaffMeal { int Id; DateTime BusinessDate; DateTime CreatedAt = DateTime.UtcNow; int CreatedByEmployeeId; Employee? CreatedByEmployee; int? ExpenseId; Expense? Expense; List<StaffMealItem> Items }`
  - `StaffMealItem { int Id; int StaffMealId; int MenuItemId; MenuItem? MenuItem; string MenuItemName (max 100); int Quantity }`
  - `AppDbContext.StaffMeals`、`AppDbContext.StaffMealItems`
  - `ExpenseCategory.StaffMeal`（顯示「員工餐」）
- 關聯：`StaffMeal.Expense` `OnDelete(DeleteBehavior.SetNull)`；`Items` cascade；`StaffMealItem.MenuItem` Restrict；`StaffMeal.BusinessDate` 加索引。

- [ ] **Step 1: 寫失敗測試** `DeletingLinkedExpense_ReturnsStaffMealToPending`：建立 Expense 與 `ExpenseId` 指向它的 StaffMeal，刪除 Expense 後 `Assert.Null(db.StaffMeals.Single().ExpenseId)`，且 `db.StaffMealItems.Count()` 不變。
- [ ] **Step 2:** `dotnet test --filter StaffMeal` → 編譯失敗（型別不存在）。
- [ ] **Step 3:** 實作實體、列舉、顯示文字、DbContext 設定，產生 Migration（檢查只有 CreateTable／CreateIndex，Down 為 DropTable）。
- [ ] **Step 4:** `dotnet test` → 全部通過。

### Task 2: 員工餐送出與刪除（StaffMealController）

**Files:**
- Create: `Controllers/StaffMealController.cs`、`Models/Commands/StaffMealCommands.cs`、`Models/StaffMealViewModel.cs`
- Test: `tests/ManTingEats.Tests/StaffMealControllerTests.cs`、`tests/ManTingEats.Tests/AccountPermissionTests.cs`

**Interfaces:**
- Consumes: Task 1 實體。
- Produces:
  - `public static class StaffMealLimits { MaxLines = 20; MaxQuantity = 20 }`
  - `public sealed record StaffMealLine(int MenuItemId, int Quantity);`
  - `public sealed record CreateStaffMealCommand(List<StaffMealLine> Items);`
  - `StaffMealController`：類別 `[Authorize]`（所有登入者）；
    - `Task<IActionResult> Index()` → `StaffMealViewModel { List<MenuCategory> Categories（只含啟用分類，各自 Items 為上架品項，依 SortOrder, Name）; List<StaffMeal> Today（今天營業日，含 Items、CreatedByEmployee，新的在前） }`
    - `[HttpPost, ValidateAntiForgeryToken] Task<IActionResult> Create(CreateStaffMealCommand command)` → 成功 `TempData["Success"] = "已記錄員工餐（N 份）。"`，導回 `Index`；失敗 `TempData["Error"]`，導回 `Index`。
    - `[HttpPost, ValidateAntiForgeryToken, Authorize(Roles = AppRoles.Manager)] Task<IActionResult> Delete(int id)` → 已填成本（`ExpenseId != null`）時 `TempData["Error"] = "已填成本的員工餐請先到支出記錄刪除該筆支出。"`。
  - 規則：同一品項多行合併份數；份數 < 1 或合併後 > 20、品項不存在或已下架、合併後超過 20 種、空清單 → 整筆擋下；`MenuItemName` 存當時品名；`BusinessDate = TaipeiTime.BusinessToday`；`CreatedByEmployeeId` 取 `ClaimTypes.NameIdentifier`。

- [ ] **Step 1: 寫失敗測試**（測試建立 controller 比照 `OrderControllerTestHost.CreateController` 的 HttpContext／TempData 寫法，另加 Manager 角色 claim 的版本）：
  - `Create_SavesItemsWithNameSnapshot_BusinessDate_AndEmployee`：送出 `[(SimpleItemId,2),(CustomItemId,1)]` → 1 筆 StaffMeal，`BusinessDate == TaipeiTime.BusinessToday`、`CreatedByEmployeeId == EmployeeId`、品名與份數正確、`ExpenseId == null`、TempData Success 含「3 份」。
  - `Create_DuplicateLines_AreMerged_AndInvalidRejected`：`[(Simple,1),(Simple,2)]` 存成 1 行 3 份；`[(Simple,0)]`、`[(InactiveItemId,1)]`、`[(999,1)]`、空清單、`[(Simple,21)]`、21 種品項 → 皆不存、TempData Error 有值。
  - `Delete_PendingMeal_Removes_LinkedMeal_IsBlocked`：未填成本可刪（含 Items）；設了 ExpenseId 的不刪且有 Error。
  - `AccountPermissionTests`：`StaffMealController` 類別無角色限制、`Delete` 方法標 `AppRoles.Manager`。
- [ ] **Step 2:** `dotnet test --filter StaffMeal` → 失敗。
- [ ] **Step 3:** 實作上述介面。
- [ ] **Step 4:** `dotnet test` → 通過。

### Task 3: 填成本產生支出（ExpenseController）

**Files:**
- Modify: `Controllers/ExpenseController.cs`、`Models/ExpenseSearchViewModel`（所在檔案以 `grep -rn "class ExpenseSearchViewModel"` 找）、`Views/Expense/Create.cshtml`、`Views/Expense/Edit.cshtml`
- Create: `Services/StaffMealNote.cs`
- Test: `tests/ManTingEats.Tests/ExpenseControllerTests.cs`

**Interfaces:**
- Consumes: Task 1 實體。
- Produces:
  - `public static class StaffMealNote { public static string Build(IEnumerable<StaffMealItem> items, int maxLength = 200); }` → `"員工餐：品名×份數、品名×份數"`，超過 `maxLength` 時截到 `maxLength - 1` 再加「…」。
  - `ExpenseSearchViewModel.PendingStaffMeals : List<StaffMeal>`（`ExpenseId == null`，含 Items 與 CreatedByEmployee，依營業日、Id 由舊到新；不受查詢條件影響）。
  - `[HttpPost, ValidateAntiForgeryToken] Task<IActionResult> FillStaffMealCost(int staffMealId, decimal amount)`（類別已是店長限定）：
    - 金額檢查同 `CreateExpenseCommand.Amount`（1～10,000,000、整數），不符 → `TempData["Error"]`。
    - 已填（`ExpenseId != null`）→ `TempData["Error"] = "此筆員工餐已填成本。"`，不新增支出。
    - 成功：新增 `Expense { Date = meal.BusinessDate, Category = StaffMeal, Amount, Note = StaffMealNote.Build(meal.Items) }`，設 `meal.Expense`，同一次 `SaveChanges`；`TempData["Success"] = "已填入員工餐成本 $N。"`；導回 `Index`。
  - `Create`：`command.Category == ExpenseCategory.StaffMeal` → ModelState 錯誤「員工餐支出請從上方『員工餐待填成本』填入」。
  - `Edit`：原本不是 StaffMeal 卻改成 StaffMeal → 同上錯誤；原本是 StaffMeal 可維持。
  - `Create.cshtml` 選單排除 `StaffMeal`；`Edit.cshtml` 只有目前值是 StaffMeal 時才列出。

- [ ] **Step 1: 寫失敗測試**：
  - `FillStaffMealCost_CreatesStaffMealExpense_OnMealBusinessDate`：員工餐 `BusinessDate = 營業日-1`，填 150 → 支出 Date 為該日、Category StaffMeal、Amount 150、Note 以「員工餐：」開頭含「×2」；`meal.ExpenseId` 指向它。
  - `FillStaffMealCost_Twice_CreatesOneExpense`：連填兩次 → `db.Expenses.Count() == 1`、第二次有 Error。
  - `FillStaffMealCost_InvalidAmount_Rejected`：0、10.5 → 不新增。
  - `Create_StaffMealCategory_IsRejected`、`Edit_ToStaffMealCategory_IsRejected_KeepingStaffMealIsAllowed`。
  - `StaffMealNote_TruncatesTo200WithEllipsis`：長品名 30 種 → 長度 200、結尾「…」。
  - `Index_ListsOnlyPendingStaffMeals`。
- [ ] **Step 2:** `dotnet test --filter Expense` → 失敗。
- [ ] **Step 3:** 實作。
- [ ] **Step 4:** `dotnet test` → 通過。

### Task 4: 營收報表員工餐欄

**Files:**
- Modify: `Models/ReportViewModel.cs`、`Controllers/ReportController.cs`、`Views/Report/Index.cshtml`
- Test: `tests/ManTingEats.Tests/ReportControllerTests.cs`

**Interfaces:**
- Consumes: Task 1 實體。
- Produces:
  - `MenuItemSales(string MenuItemName, int Quantity, decimal Amount, int DeliveryQuantity = 0, int StaffMealQuantity = 0)`；`TotalQuantity => Quantity + DeliveryQuantity + StaffMealQuantity`；`IsUnsold => Quantity + DeliveryQuantity == 0`。
  - `CategorySales.StaffMealQuantity`（Items 加總），`TotalQuantity` 含員工餐。
  - `ReportViewModel.PendingStaffMealCount : int`（期間內 `ExpenseId == null` 的員工餐筆數）。
  - Controller：`staffMealByItem`＝期間內（`BusinessDate` 在 `[startDate, endExclusive)`）`StaffMealItems` 依 `MenuItemId` 加總；併入 `soldItemIds`（份數 > 0 的已下架品項也列出）。
  - View：排行欄位「品項／店內／外送／員工餐／合計／金額／占比」，分類小計列同步；`PendingStaffMealCount > 0` 時在支出／淨利附近顯示「尚有 N 筆員工餐待填成本，未計入支出」並連到支出記錄。

- [ ] **Step 1: 寫失敗測試**：
  - `Report_StaffMealQuantity_InTotal_NotInAmount`：店內 1 份 + 員工餐 2 份 → StaffMealQuantity 2、TotalQuantity 3、Amount 與占比只算店內。
  - `Report_ItemWithOnlyStaffMeal_IsStillUnsold`。
  - `Report_InactiveItemWithStaffMeal_IsListed`。
  - `Report_PendingStaffMealCount_CountsUnfilledInRange`。
- [ ] **Step 2:** `dotnet test --filter Report` → 失敗。
- [ ] **Step 3:** 實作。
- [ ] **Step 4:** `dotnet test` → 通過。

### Task 5: 員工餐頁與支出待填區塊（畫面）

**Files:**
- Create: `Views/StaffMeal/Index.cshtml`
- Modify: `Views/Expense/Index.cshtml`、`wwwroot/css/site.css`

**Interfaces:**
- Consumes: Task 2 `StaffMealViewModel`、`CreateStaffMealCommand`（表單欄位 `Items[i].MenuItemId`、`Items[i].Quantity`）；Task 3 `PendingStaffMeals`、`FillStaffMealCost`。
- 畫面規則（spec 3.1～3.3）：
  - 員工餐頁：頁首「員工餐」＋說明「只記品項與份數，不出單，請口頭告訴廚房」；分類分頁＋品項卡片（點一下 +1、角標份數，沿用點餐頁的卡片 class 讓外觀一致，不改點餐頁）；有品項編號時提供編號輸入（輸入編號按 Enter 加 1 份；`12*2` 加 2 份，比照點餐頁）；清單（−／＋／✕、總份數）與「送出員工餐」按鈕（空清單 disabled）；清單有內容時離開頁面提醒（`beforeunload`，送出時解除）；下方「今天的員工餐」表格（時間、送出者、品項摘要、成本狀態「待填成本」或「$N」；店長看到「刪除」，未填成本才有，按下 `confirm`）。
  - 前端上限同 `StaffMealLimits`，超過時不再加並提示；後端仍會再檢查。
  - 支出頁：`PendingStaffMeals` 有資料時在總額卡片上方顯示「員工餐待填成本（N 筆）」卡片，每列營業日、送出者、品項摘要、金額輸入（`inputmode=numeric`、min 1、step 1）＋「填入」。
- [ ] **Step 1:** 實作兩個畫面與樣式。
- [ ] **Step 2:** `dotnet build` 無錯誤；`docker compose up -d --build`。
- [ ] **Step 3:** Chrome 驗證（本機可建立測試資料，測完清除）：送出 2 項 3 份 → 成功訊息與今天列表出現；空清單無法送出；支出頁填 150 → 待填消失、支出列出「員工餐 $150」；報表員工餐欄有份數；刪除該支出 → 員工餐回到待填。

### Task 6: header 選單

**Files:**
- Modify: `Views/Shared/_Layout.cshtml`、`wwwroot/css/site.css`

**Interfaces:**
- 規則（spec 第 4 節）：
  - 右側：「員工餐」連結（所有登入者，`currentController == "StaffMeal"` 時 active）＋使用者名稱下拉（Bootstrap dropdown，`dropdown-menu-end`）：店長多「帳號管理」，所有人有「登出」（表單 POST 不變）。
  - `.navbar-nav .nav-link`（lg 以上）：`min-height: 48px; min-width: 64px; padding: 0 .9rem; font-size: 1.0625rem; justify-content: center; border-radius: .5rem;` 項目間距 4px；active 改 `background: var(--brand-primary-light)`（移除底線 `::after`）；`:active` 加深背景。
  - 992～1279px：品牌只顯示 🐶🐱（文字包 `<span class="navbar-brand-text">`，此區間 `display:none`）。
  - 991px 以下（收合）：每項 `min-height: 52px`、分隔線；toggler 48×48。
- [ ] **Step 1:** 實作。
- [ ] **Step 2:** `dotnet test`（`AccountPermissionTests` 等不受影響）→ 通過。
- [ ] **Step 3:** Chrome 驗證：以 `resize_window` 1024×768、1180×820、820×1180 截圖；量測每個選項 ≥ 48×64；1024 寬時一行放得下（`navbar` 高度 < 80px）；下拉可開、登出可用、帳號管理只有店長看得到。

### Task 7: 文件與 commit

**Files:**
- Modify: `docs/prd/v41.md`（狀態改「已定案」）、`.github/MEMORY.md`（進度清單＋變更紀錄 v41）

- [ ] **Step 1:** 更新文件。
- [ ] **Step 2:** `dotnet test` 全過，記下總數。
- [ ] **Step 3:** 列出檔案給使用者，經同意後一次 commit（`feat: 員工餐、header 選單加大（v41）`）並 push；部署（非營業時段、含 Migration `AddStaffMeal`）、tag `v41`、`docs(memory)` 記錄部署。
