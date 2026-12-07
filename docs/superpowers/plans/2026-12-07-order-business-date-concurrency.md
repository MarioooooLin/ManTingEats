# 營業日欄位、單號唯一限制、訂單並行控制、舊單顯示日期（v43.3）Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 同一營業日的單號由資料庫保證不重複、兩台裝置同時改同一張單時後存的被擋下，且前幾天的單在畫面上顯示日期。

**Architecture:** `Order` 新增 `BusinessDate`（唯一索引 `(BusinessDate, DailyNumber)`）與整數並行欄位 `Version`；`AppDbContext.SaveChanges` 在訂單或其品項、加料有變動時統一把 `Version` + 1。`OrderController` 開單撞號自動重試、各寫入動作接住 `DbUpdateConcurrencyException`（加點與出單標記自動重做一次，其餘提示重新整理）。單號顯示文字集中在 `OrderNumberText`。

**Tech Stack:** ASP.NET Core 10 MVC、EF Core 9（Pomelo MySQL 8；測試 SQLite `EnsureCreated`）、xUnit。

**Spec:** `docs/prd/v43.md` 第 8 節

## Global Constraints

- 程式碼註解繁體中文，說明「為什麼」，標註 `（v43.3）`；命名與風格比照鄰近程式。
- 專案規定：**程式、測試、文件（含 MEMORY）放同一個 commit**，commit／push 前先問使用者；各 Task 不各自 commit，最後 Task 6 一次 commit。
- Migration 一律用 `dotnet ef migrations add`（本機已有 dotnet-ef 10.0.12），只新增欄位、回填、建索引，不刪資料。
- 營業日換算：`BusinessDate = DATE(CreatedAt + 2 小時)`（`CreatedAt` 為 UTC；台北 UTC+8、06:00 切換）。
- 取號撞號最多重試 3 次；仍失敗提示「開單失敗，請再按一次」並記錄日誌。
- 並行衝突提示文字：「訂單剛被其他裝置修改，請重新整理後再操作。」
- 舊單顯示格式：`#3（12/06）`（全形括號、`MM/dd`）；今天營業日的單只顯示 `#3`。
- 找到前幾天的單時提示：「這是 12/06 的單，今天沒有 #3。」（`TempData["Warning"]`）
- 出單（`_Ticket.cshtml`）與顧客聯不印日期。
- 列表、日結、報表的營業日判斷本次不改（仍用開單／結帳時間）。

## 與 spec 的一處調整（需在 Task 6 寫回 PRD 8.4）

spec 8.4 寫「並行衝突時不存任何東西、提示後回訂單頁，本次點餐清單不清掉」。但「本次點餐」清單只存在畫面上（未存 sessionStorage），任何導回訂單頁都會清掉。因此：
- **加點（AddItems）與出單標記（MarkPrinted）** 遇到衝突時，自動重新讀取訂單再做一次（加點與標記出單不怕與別人的改動疊加；重做時照樣檢查訂單狀態與待出單上限），清單照常送出，店員不會看到錯誤。
- 其他動作（結帳、作廢、取消、移除、改通路）照 spec 擋下並提示。

## Review Focus

1. **舊資料本來就有同營業日重複單號** → 部署時建唯一索引失敗、網站起不來。Migration 先補號再建索引；Task 1 在本機 Docker MySQL 塞入重複資料實測 Migration（見 Task 1 Step 7）。
2. **06:00 邊界** → 05:59 開的單算前一天、06:00 算當天，回填 SQL 與程式換算一致。Task 1 測試 `BusinessDateOfUtc_SixAmBoundary`，Step 7 在 MySQL 驗回填。
3. **結帳與加點交錯** → 後存的結帳被擋，訂單維持未結帳且總額含新品項；不得出現「已結帳＋待出單品項」。Task 3 測試 `Checkout_ConcurrentAddItems_BlockedAndOrderStaysOpen`。
4. **加點時別人剛標記出單** → 加點自動重做成功，不出錯也不重複新增。Task 3 測試 `AddItems_ConcurrentChange_RetriesOnceAndSavesOnce`。
5. **測試共用的 `SeedOrder` 單號都是 1** → 唯一索引上線後同一測試建多張單會撞號。Task 1 改 `SeedOrder` 自動取號，既有測試全部照常通過。

---

### Task 1: 資料欄位、版本號遞增、Migration

**Files:**
- Modify: `Models/Entities/Order.cs`、`Data/AppDbContext.cs`、`Services/TaipeiTime.cs`
- Create: `Migrations/<timestamp>_AddOrderBusinessDateAndVersion.cs`（`dotnet ef migrations add AddOrderBusinessDateAndVersion`）
- Modify: `tests/ManTingEats.Tests/OrderControllerTestHost.cs`、`tests/ManTingEats.Tests/OrderControllerTests.cs`（`SeedOrderAt`、`Find` 測試）
- Test: `tests/ManTingEats.Tests/OrderConcurrencyTests.cs`（新檔）

**Interfaces:**
- Produces:
  - `Order.BusinessDate`（`DateTime`，只有日期；資料庫型別 `date`）
  - `Order.Version`（`int`，`IsConcurrencyToken()`）
  - `TaipeiTime.BusinessDateOfUtc(DateTime utc) : DateTime`
  - `OrderControllerTestHost.SeedOrder(...)` 自動給同營業日下一個單號；新增多載 `SeedOrder(DateTime createdAtUtc, int dailyNumber, OrderStatus status, params OrderItem[] items)`
  - `OrderControllerTestHost.CreateController(params IInterceptor[] interceptors)`、`CreateDbContext(params IInterceptor[] interceptors)`（測試用，模擬另一個請求在存檔前插隊）

- [ ] **Step 1: 寫失敗的測試**（`OrderConcurrencyTests.cs`）

```csharp
[Theory]
[InlineData("2026-12-06T21:59:00Z", "2026-12-06")]   // 台北 12/07 05:59 → 前一營業日
[InlineData("2026-12-06T22:00:00Z", "2026-12-07")]   // 台北 12/07 06:00 → 當天
[InlineData("2026-12-07T17:30:00Z", "2026-12-07")]   // 台北 12/08 01:30 跨午夜仍算 12/07
public void BusinessDateOfUtc_SixAmBoundary(string utc, string expected) =>
    Assert.Equal(DateTime.Parse(expected), TaipeiTime.BusinessDateOfUtc(DateTime.Parse(utc).ToUniversalTime()));

[Fact] public void SameBusinessDateAndNumber_RejectedByDatabase()
// 用 db 直接新增兩張 BusinessDate 相同、DailyNumber 相同的單 → SaveChanges 丟 DbUpdateException

[Fact] public void Version_IncrementsWhenOrderOrItemChanges()
// SeedOrder 一張含 1 品項 → 改 TableNumber 存檔 Version 1；改品項 IsPrinted 存檔 Version 2；
// 新增品項 Version 3；刪除品項 Version 4（每次用新的 DbContext 讀取驗證）

[Fact] public void StaleVersion_SaveThrowsConcurrencyException()
// 兩個 DbContext 讀同一張單 → A 改 TotalAmount 存檔成功 → B 改 Status 存檔丟 DbUpdateConcurrencyException
```

- [ ] **Step 2: 執行確認失敗**

Run: `dotnet test tests/ManTingEats.Tests --filter FullyQualifiedName~OrderConcurrencyTests`
Expected: 編譯失敗（`BusinessDateOfUtc`、`BusinessDate`、`Version` 不存在）

- [ ] **Step 3: 實作**
  - `TaipeiTime.BusinessDateOfUtc(DateTime utc)`：轉台北時間後呼叫既有 `BusinessDateOf`。
  - `Order` 加 `BusinessDate`、`Version`（附註解說明用途與 v43.3）。
  - `AppDbContext`：`BusinessDate` 設 `HasColumnType("date")`；`HasIndex(e => new { e.BusinessDate, e.DailyNumber }).IsUnique()`；`Version` 設 `IsConcurrencyToken()`。
  - 覆寫 `SaveChanges()` 與 `SaveChangesAsync(CancellationToken)`，存檔前呼叫私有 `BumpOrderVersions()`：收集 `Modified` 的 `Order`，以及 `Added`／`Modified`／`Deleted` 的 `OrderItem`（用 `OrderId`）與 `OrderItemAddOn`（經由所屬 `OrderItem` 找 `OrderId`）所屬的訂單；每張訂單只 +1 一次。所屬訂單沒被追蹤時用 `Orders.Find(orderId)` 載入再 +1。`Added` 與 `Deleted` 的訂單本身不處理。
  - 測試 host：`SeedOrder` 依 `CreatedAt`（預設現在）算 `BusinessDate`，`DailyNumber` 取該營業日最大值 + 1；新增指定時間與單號的多載；`CreateDbContext`／`CreateController` 接受 `IInterceptor[]` 並以 `AddInterceptors` 掛上。
  - `OrderControllerTests.SeedOrderAt` 改用新多載（不再先建再改）。

- [ ] **Step 4: 調整 `Find_PrefersTodayThenOldOpenOrder`**：唯一索引上線後「今天兩張 #7」不可能存在，移除 #7 情境，其餘斷言不變。

- [ ] **Step 5: 產生 Migration**

Run: `dotnet ef migrations add AddOrderBusinessDateAndVersion`
產生後**只在 `Up` 的 AddColumn 與 CreateIndex 之間插入兩段 SQL**（產生的程式碼其餘不動，比照專案「勿手動編輯 Migration」的例外：資料回填）：

```sql
-- 回填營業日：CreatedAt 為 UTC，台北 UTC+8、06:00 切換
UPDATE Orders SET BusinessDate = DATE(DATE_ADD(CreatedAt, INTERVAL 2 HOUR));

-- 舊資料若已有同營業日重複單號，較晚建立的往該營業日最大單號之後補號，否則唯一索引建不起來
UPDATE Orders o
JOIN (
  SELECT d.Id, m.MaxNo + ROW_NUMBER() OVER (PARTITION BY d.BusinessDate ORDER BY d.Id) AS NewNo
  FROM (SELECT Id, BusinessDate, ROW_NUMBER() OVER (PARTITION BY BusinessDate, DailyNumber ORDER BY Id) AS rn FROM Orders) d
  JOIN (SELECT BusinessDate, MAX(DailyNumber) AS MaxNo FROM Orders GROUP BY BusinessDate) m ON m.BusinessDate = d.BusinessDate
  WHERE d.rn > 1
) x ON x.Id = o.Id
SET o.DailyNumber = x.NewNo;
```

`Down` 由工具產生（移除索引與兩個欄位），不還原補號。

- [ ] **Step 6: 執行全部測試**

Run: `dotnet test tests/ManTingEats.Tests`
Expected: 全部通過（含既有 349 項）

- [ ] **Step 7: 本機 Docker MySQL 實測 Migration**
  1. 本機資料庫目前是 v43.2 的結構（尚未套用新 Migration）。先在新程式建置前，直接以 `docker compose exec db mysql ...` 插入三張測試單（`TableNumber` 標「測試-v43.3」方便清除）：`CreatedAt` = `2026-12-01 21:59:00`（UTC）#5、`2026-12-01 22:00:00` #5、`2026-12-01 23:00:00` #5。
  2. `docker compose up -d --build`（web 啟動時自動 Migrate）。
  3. 查詢驗證：21:59 那張 `BusinessDate` = 2026-12-01、單號仍 #5；22:00 與 23:00 兩張 `BusinessDate` = 2026-12-02，22:00 那張維持 #5、23:00 那張補成該日最大號 + 1；`(BusinessDate, DailyNumber)` 唯一索引存在。
  4. 先做 Task 5 Step 2 需要的查詢驗證（可在步驟 1 之後、步驟 2 之前跑），再以 `TableNumber = '測試-v43.3'` 條件刪除這三張測試單，回報清除結果。

---

### Task 2: 開單取號改用營業日、撞號重試

**Files:**
- Modify: `Controllers/OrderController.cs`（`Create`、`GetNextDailyNumberAsync`、`Find`）
- Test: `tests/ManTingEats.Tests/OrderConcurrencyTests.cs`

**Interfaces:**
- Consumes: Task 1 的 `BusinessDate`、測試 host 的 interceptor 多載
- Produces: `Create` 行為不變（成功導向 `Details`）；`Find` 以 `BusinessDate == TaipeiTime.BusinessToday` 判斷今天

- [ ] **Step 1: 寫失敗的測試**

```csharp
[Fact] public async Task Create_SetsBusinessDateAndSequentialNumbers()
// 連續 Create 兩次 → DailyNumber 1、2，BusinessDate == TaipeiTime.BusinessToday

[Fact] public async Task Create_NumberTakenBetweenReadAndSave_RetriesWithNextNumber()
// interceptor 第一次 SavingChanges 時用另一個 DbContext 插入今天 #1 → Create 結果訂單為 #2，且只多一張（共 2 張）

[Fact] public async Task Create_CollidesFourTimes_ShowsErrorWithoutSaving()
// interceptor 每次 SavingChanges 都先插入同號 → TempData["Error"] == "開單失敗，請再按一次。"，Create 建的單不存在
```

- [ ] **Step 2: 執行確認失敗**

Run: `dotnet test tests/ManTingEats.Tests --filter FullyQualifiedName~OrderConcurrencyTests.Create_`
Expected: FAIL（尚未設 BusinessDate、撞號時丟 DbUpdateException）

- [ ] **Step 3: 實作**
  - `GetNextDailyNumberAsync()` 改以 `BusinessDate == TaipeiTime.BusinessToday` 取最大值 + 1。
  - `Create`：新單設 `BusinessDate = TaipeiTime.BusinessToday`；存檔包在最多 3 次的迴圈，接住 `DbUpdateException`（非 `DbUpdateConcurrencyException`）時把該訂單 `Entry.State` 設回 `Detached` 後重取單號重試；3 次都失敗記 `LogWarning` 並設 `TempData["Error"] = "開單失敗，請再按一次。"`，導回 `Index`。
  - `Find`：今天的判斷改用 `BusinessDate`（查詢順序同 v43.2）。

- [ ] **Step 4: 執行全部測試**

Run: `dotnet test tests/ManTingEats.Tests`
Expected: 全部通過

---

### Task 3: 各寫入動作處理並行衝突

**Files:**
- Modify: `Controllers/OrderController.cs`（`AddItems`、`MarkPrinted`、`ChangeChannel`、`CancelPendingItems`、`RemoveItem`、`Checkout`、`Void`）
- Test: `tests/ManTingEats.Tests/OrderConcurrencyTests.cs`

**Interfaces:**
- Consumes: Task 1 的 `Version` 與 interceptor 多載
- Produces: 私有 `IActionResult ConcurrencyConflict(int orderId)`：設 `TempData["Error"]` 為 Global Constraints 的提示文字並導回 `Details`

- [ ] **Step 1: 寫失敗的測試**（插隊一律用 interceptor：controller 存檔前，另一個 DbContext 先改同一張單並存檔）

```csharp
[Fact] public async Task Checkout_ConcurrentAddItems_BlockedAndOrderStaysOpen()
// 已出單 1 項的單；插隊：新增一項未出單品項並重算 TotalAmount → Checkout 後
// TempData["Error"] == "訂單剛被其他裝置修改，請重新整理後再操作。"；Status == Open；CompletedAt == null；TotalAmount 含新品項

[Fact] public async Task Void_ConcurrentRemoveItem_Blocked()
// 插隊：改 TotalAmount（模擬移除） → Void 後狀態仍為 Open、VoidReason == null、出現衝突提示

[Fact] public async Task AddItems_ConcurrentChange_RetriesOnceAndSavesOnce()
// 插隊（只在第一次存檔）：把既有品項標成已出單 → AddItems 成功（TempData["Success"] 有值）、新品項只新增一次、TotalAmount 正確

[Fact] public async Task ChangeChannel_ConcurrentChange_Returns409()
// 插隊：改 TotalAmount → 回 409，通路不變

[Fact] public async Task RemoveItem_ConcurrentChange_Blocked()
// 插隊：改 TotalAmount → 品項仍在、出現衝突提示
```

- [ ] **Step 2: 執行確認失敗**

Run: `dotnet test tests/ManTingEats.Tests --filter FullyQualifiedName~OrderConcurrencyTests`
Expected: FAIL（`DbUpdateConcurrencyException` 未處理）

- [ ] **Step 3: 實作**
  - `Checkout`、`Void`、`CancelPendingItems`、`RemoveItem`：`SaveChangesAsync` 包 `try`，接住 `DbUpdateConcurrencyException` → `return ConcurrencyConflict(id)`（記 `LogInformation` 含訂單 Id 與動作名稱）。
  - `ChangeChannel`：衝突時回 `409` 並附同一句提示（沿用該動作既有的 409 回應方式）。
  - `AddItems`、`MarkPrinted`：衝突時把追蹤中的實體清掉（`_db.ChangeTracker.Clear()`），重新讀取訂單、重跑一次原本的檢查與變更再存檔；第二次仍衝突才 `ConcurrencyConflict`。實作方式：把現有的「讀取＋檢查＋變更」抽成私有方法，外層呼叫最多 2 次（不複製整段程式）。

- [ ] **Step 4: 執行全部測試**

Run: `dotnet test tests/ManTingEats.Tests`
Expected: 全部通過

---

### Task 4: 舊單顯示日期

**Files:**
- Create: `Services/OrderNumberText.cs`
- Modify: `Views/Order/Details.cshtml`（第 4、19、404 行的單號）、`Views/Order/Index.cshtml`（第 91 行）、`Controllers/OrderController.cs`（`Find`）
- Test: `tests/ManTingEats.Tests/OrderNumberTextTests.cs`（新檔）、`tests/ManTingEats.Tests/OrderControllerTests.cs`

**Interfaces:**
- Consumes: Task 1 的 `BusinessDate`
- Produces: `OrderNumberText.Format(Order order, DateTime businessToday) : string`

- [ ] **Step 1: 寫失敗的測試**

```csharp
// OrderNumberTextTests
Format(今天 #3) == "#3"
Format(12/06 的 #3, businessToday: 12/07) == "#3（12/06）"

// OrderControllerTests
[Fact] public async Task Find_OldOpenOrder_ShowsDateWarning()
// 只有前一營業日未結帳 #6 → 導向該單，TempData["Warning"] == $"這是 {昨天:MM/dd} 的單，今天沒有 #6。"
// 今天的單找到時 TempData["Warning"] 為 null
```

- [ ] **Step 2: 執行確認失敗**

Run: `dotnet test tests/ManTingEats.Tests --filter "FullyQualifiedName~OrderNumberTextTests|FullyQualifiedName~Find_"`
Expected: FAIL

- [ ] **Step 3: 實作**
  - `OrderNumberText.Format`：`BusinessDate.Date == businessToday.Date` 回 `#N`，否則 `#N（MM/dd）`（`CultureInfo.InvariantCulture`）。
  - 兩個 View 的單號改用 `OrderNumberText.Format(order, TaipeiTime.BusinessToday)`；`ViewData["Title"]` 同步。
  - `Find`：從前幾天未結帳單找到時設 `TempData["Warning"]`。

- [ ] **Step 4: 執行全部測試**

Run: `dotnet test tests/ManTingEats.Tests`
Expected: 全部通過

- [ ] **Step 5: 本機 Chrome 實測**：`docker compose up -d --build` 後，開一張今天的單看標題 `#N`；把一張未結帳單的 `BusinessDate` 改成昨天（本機資料庫），確認訂單頁標題與點餐頁未結帳列表顯示 `#N（MM/dd）`、輸入單號找單出現黃色提示。測完把該單還原或刪除並回報。

---

### Task 5: 部署前查詢腳本

**Files:**
- Create: `scripts/check-duplicate-daily-numbers.sql`
- Modify: `docs/operations.md`（部署段落加一行：v43.3 部署前先跑此查詢）

- [ ] **Step 1: 寫查詢**（只回營業日、單號、筆數與訂單 Id，不含個資）

```sql
SELECT DATE(DATE_ADD(CreatedAt, INTERVAL 2 HOUR)) AS BusinessDate, DailyNumber,
       COUNT(*) AS Cnt, GROUP_CONCAT(Id ORDER BY Id) AS OrderIds
FROM Orders
GROUP BY BusinessDate, DailyNumber
HAVING COUNT(*) > 1;
```

- [ ] **Step 2: 在本機 Docker MySQL 執行一次**：在 Task 1 Step 7 插入測試單後、套用 Migration 前執行，應列出 2026-12-02 #5 那組（2 筆）。

---

### Task 6: 文件與 commit

**Files:**
- Modify: `docs/prd/v43.md`（8.4 改寫成「與 spec 的一處調整」的內容；8.1 補部署查詢腳本路徑）、`.github/MEMORY.md`（目前進度＋變更紀錄，依 `DEVELOPMENT.md` 7.3）

- [ ] **Step 1: 更新 PRD 與 MEMORY**（MEMORY 註明：含 Migration `AddOrderBusinessDateAndVersion`、部署前跑 `scripts/check-duplicate-daily-numbers.sql` 並備份、尚未部署）
- [ ] **Step 2: 執行全部測試與建置**

Run: `dotnet build && dotnet test tests/ManTingEats.Tests`
Expected: 0 錯誤、全部通過

- [ ] **Step 3: 列出要 commit 的檔案給使用者確認後 commit**

```bash
git commit -m "feat(order): 營業日欄位與單號唯一限制、訂單並行控制、舊單顯示日期（v43.3）"
```
