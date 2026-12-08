# v44 顧客手機點餐 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 顧客掃店內 QR 用手機點餐，送出成為「待確認點單」，店員在 iPad 確認後才成為正式訂單並出單；分三版完成，第三版與 Cloudflare 代理完成後才上線。

**Architecture:**
- 新增匿名的 `MobileController`（路徑 `/m`），以 DataProtection 簽章的 cookie 識別手機。
- 待確認點單存在獨立資料表 `MobileOrder`。店員確認時呼叫從 `OrderController` 抽出的共用服務建立正式訂單，取號沿用 v43.3 撞號重試、併單沿用 `Order.Version` 並行控制。
- 店員端有兩處：
  - 全站提醒 ViewComponent，前端每 10 秒輪詢。
  - 點餐頁的佇列區。
- 店長設定集中在新的「手機點餐」頁。

**Tech Stack:** ASP.NET Core 10 MVC、EF Core 9（Pomelo MySQL；測試 SQLite in-memory）、xUnit。新增套件 `QRCoder`（MIT，伺服器端產生 QR 的 SVG；CSP 不允許外部腳本）。

**Spec:** `docs/prd/v44.md`

## 分版

| 版本 | 內容 | 可否上線 |
|---|---|---|
| **v44.1** 核心 | 全站預設需登入、資料表、手機點餐設定頁（金鑰、QR、暫停）、顧客點餐與送出、狀態頁、iPad 提醒與佇列、確認轉單與出單、刪除、逾時 | 部署但不上線（不產生金鑰、不貼 QR） |
| **v44.2** 加點與提醒 | 加點／打包加點／再點一單／原單已結帳改開新單、提示音循環、卡片倒數 | 同上 |
| **v44.3** 防護 | IP 頻率限制、封鎖與封鎖名單、佇列風險標示、IP 7 天清除、上線檢查清單 | 完成這版＋Cloudflare 代理＋安全審查後才產生金鑰、貼 QR |

每版各自一個分支（`feature/v44.1` 等）、各自壓成一個 commit 合併、各自更新 MEMORY 與部署。

## Global Constraints

- 註解、畫面文字、文件用繁體中文，註解說明「為什麼」；改到的頁面同步更新「？說明」（DEVELOPMENT 7.2）。
- 營業日一律用 `TaipeiTime.BusinessToday`、`TaipeiTime.BusinessDateOfUtc`（06:00 切換）；時間存 UTC。
- 受理時間 **17:30–01:00**（台北時間），暫停到**隔天 06:00** 自動恢復（spec §2）。
- 顧客端：
  - 單品最多 **30 份**、每單最多 **20 項**。
  - 顧客備註最多 **20 字**；快選備註須為店長設定的 QuickNote（適用該品項分類或共用）。
  - 價格只由伺服器計算（spec §3、§6）。
- 取件代碼：1 個字母＋1 個數字。字母排除 I、O、L，數字排除 0、1；同營業日不重複，隨機產生（spec §9.1）。
- 逾時：內用 **10 分鐘**、外帶 **20 分鐘**。同一支手機最多 **3 張**待確認、全店最多 **15 張**待確認（spec §6）。
- 出單備註格式：快選以「、」連接；有顧客備註時接「顧客備註：xxx」；打包加點再加「打包」。各段以「；」分隔，總長仍受 `OrderItem.Note` 100 字限制。
- cookie：
  - 名稱 `mte_m`，HttpOnly、Secure（Development 依請求）、SameSite=Lax、Path=`/m`。
  - 內容以 `IDataProtector`（purpose `"MobileOrder.Device"`）保護：手機代碼（128-bit 亂數）、金鑰版本、到期時間（隔天 06:00）。
  - 資料庫只存手機代碼的 SHA-256。
- 金鑰 ≥128-bit，資料庫只存 SHA-256，用 `CryptographicOperations.FixedTimeEquals` 比對，金鑰不進 repo 也不寫日誌。
- 金鑰在網址上只出現一次：首次進入就換成 cookie，並以 303 導向去掉 `k`（Referrer-Policy 已是 `no-referrer`）。
- 店長限定用 `[Authorize(Roles = AppRoles.Manager)]`；所有 POST 都要 `[ValidateAntiForgeryToken]`（匿名頁也要）。
- SQLite 測試不支援 decimal 彙總：金額取回記憶體再加總。觸控目標 44px。
- 正式訂單、日結、報表規則不變。建單員工記為**按確認的店員**，所以 `Order.CreatedByEmployeeId` 維持不可為空。

## Review Focus

1. 顧客端竄改送出內容（價格欄位、不存在或停用的品項／加料、不屬於該分類的快選、份數 0 或 31、21 項）→ 全部擋下或忽略，價格照伺服器算 → Task 1.5 測試。
2. 兩台 iPad 同時按同一張點單的「確認並出單」→ 只建一張訂單，另一台提示「這張點單已被處理」→ Task 1.7 測試 `Confirm_Twice_CreatesOneOrder`。
3. 點單送出後店長把品項下架，再按確認 → 擋下並提示刪單，點單維持待確認 → Task 1.7 測試。
4. 沒有 cookie 或 cookie 被竄改、金鑰已更換的舊 cookie → 顯示「QR Code 已失效，請重新掃描店內 QR Code」，不丟例外 → Task 1.4 測試。
5. 營業日 06:00 切換前後的待確認點單 → 逾時判斷照 UTC 送出時間計算；跨日的待確認點單不會變成隔天的訂單 → Task 1.6 測試。

---

## v44.1 核心

### Task 1.1：全站預設需登入

**Files:** Modify `Program.cs`（`AddAuthorization`）、`Controllers/AccountController.cs`、`Controllers/HomeController.cs`（`Error`、`Privacy`）；Test `tests/ManTingEats.Tests/AccountPermissionTests.cs`

- 設定 `FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build()`。
- 只有登入、登出後頁面、拒絕存取、錯誤頁加 `[AllowAnonymous]`。之後的 `MobileController` 也會加。
- 靜態檔：`MapStaticAssets` 預設不受 FallbackPolicy 影響。須確認未登入時 `/css/site.css` 仍回 200，並寫進測試或手動驗證步驟。
- [ ] 測試：
  - `Controllers_WithoutAllowAnonymous_RequireAuthentication`：反射掃描所有 Controller，只有白名單裡的 action 帶 `AllowAnonymous`。
  - `Login_IsAnonymous`。
- [ ] 實作 → 全部測試通過 → commit `feat(v44.1): 全站預設需登入`。

### Task 1.2：資料表與 Migration

**Files:** Create `Models/Enums/MobileOrderStatus.cs`、`Models/Entities/MobileOrder.cs`、`MobileOrderItem.cs`、`MobileOrderItemAddOn.cs`、`MobileOrderBlock.cs`、`AppSetting.cs`；Modify `Models/Entities/Order.cs`（`DateTime? SubmittedAt`）、`Data/AppDbContext.cs`；Migration `AddMobileOrdering`；Test `tests/ManTingEats.Tests/MobileOrderModelTests.cs`

**Interfaces（Produces）：**
- `enum MobileOrderStatus { Pending = 0, Confirmed = 1, CustomerCancelled = 2, StoreDeleted = 3, Expired = 4 }`
- `MobileOrder`
  - 識別與狀態：`Id`、`OrderChannel Channel`、`string? PickupCode`（2 字）、`MobileOrderStatus Status`
  - 時間：`DateTime SubmittedAt`、`DateTime ExpiresAt`（UTC）、`DateTime BusinessDate`（date）
  - 手機與來源：`string DeviceHash`（64 字 hex）、`string? IpAddress`（45 字，7 天後清空）、`int KeyVersion`
  - 併單與轉單：`int? TargetOrderId`、`bool IsPackaging`、`int? ResultOrderId`
  - 處理紀錄：`int? ConfirmedByEmployeeId`、`DateTime? ConfirmedAt`、`int? DeletedByEmployeeId`
  - 金額與明細：`decimal TotalAmount`、`List<MobileOrderItem> Items`
- `MobileOrderItem`：`Id`、`MobileOrderId`、`MenuItemId`、`string MenuItemName`（送出當下名稱，供佇列顯示）、`decimal UnitPrice`、`int Quantity`、`int? SpiceLevel`、`string? QuickNotes`（以「、」連接）、`string? CustomerNote`（≤20）、`List<MobileOrderItemAddOn> AddOns`
- `MobileOrderItemAddOn`：`Id`、`MobileOrderItemId`、`AddOnId`、`string AddOnName`、`decimal UnitPrice`、`int Quantity`
- `MobileOrderBlock`：`Id`、`MobileBlockKind Kind`（`Device`、`Ip`）、`string ValueHash`、`DateTime ExpiresAt`、`int CreatedByEmployeeId`、`DateTime CreatedAt`。資料表 v44.1 先建好，v44.3 才使用，避免多一次 Migration。
- `AppSetting`：`string Key`（PK，≤50）、`string Value`（≤200）
- 索引：
  - `MobileOrder (Status, SubmittedAt)`
  - `MobileOrder (DeviceHash, BusinessDate)`
  - `MobileOrder (BusinessDate, PickupCode)` 唯一（PickupCode 非 null）
  - `MobileOrderBlock (Kind, ValueHash)`
- Migration 只新增資料表與 `Orders.SubmittedAt`（nullable），不動既有資料。
- [ ] 測試：
  - `PickupCode_UniquePerBusinessDate`（同日重複丟 DbUpdateException、不同日可重複）
  - `Order_SubmittedAt_NullableForCounterOrders`
- [ ] 實作 → `dotnet ef migrations add AddMobileOrdering`（**不執行 database update**）→ 確認 Up 只有新增 → commit。

### Task 1.3：手機點餐設定與「手機點餐」頁

**Files:** Create `Services/MobileOrderSettings.cs`、`Services/MobileOrderHours.cs`、`Controllers/MobileOrderAdminController.cs`、`Views/MobileOrderAdmin/Index.cshtml`；Modify `Views/Shared/_Layout.cshtml`（帳號下拉加「手機點餐」）、`ManTingEats.csproj`（加 `QRCoder`）；Test `tests/ManTingEats.Tests/MobileOrderSettingsTests.cs`

**Interfaces：**
- `static class MobileOrderHours`
  - `bool IsAccepting(DateTime taipeiTime)`：≥17:30 或 <01:00
  - `const string Text = "17:30～01:00"`
- `sealed class MobileOrderSettings(AppDbContext db)`，以 Scoped 註冊。
  - 金鑰
    - `Task<string> RotateKeyAsync()`：產生 16 bytes 金鑰，轉成 Base64Url。存 `MobileOrder.KeyHash`（SHA-256 hex），`MobileOrder.KeyVersion` 加 1。回傳明文供本次顯示 QR，不另存。
    - `Task<int?> VerifyKeyAsync(string key)`：比對成功回傳目前版本，失敗回傳 null。
    - `Task<int> CurrentKeyVersionAsync()`
  - 暫停
    - `Task<bool> IsPausedAsync(DateTime utcNow)`：讀 `MobileOrder.PausedUntil`（UTC），現在早於它代表暫停中。
    - `Task PauseAsync(DateTime utcNow)`：設定為隔天 06:00（台北）對應的 UTC，也就是 `TaipeiTime.BusinessDayStartUtc(BusinessDateOfUtc(utcNow).AddDays(1))`。
    - `Task ResumeAsync()`
  - `Task<bool> IsAcceptingAsync(DateTime utcNow)`：受理時間內、未暫停、且已產生金鑰。
- `MobileOrderAdminController`（店長）
  - `Index`：顯示受理狀態、金鑰版本、暫停狀態。
  - `RotateKey`（POST）：顯示 QR 的 SVG、網址，以及「列印」按鈕。列印版附「手機點餐，送出後店員確認才成立」。明文只在這次回應顯示；換金鑰前確認「換了之後店內所有 QR 都要重印」。
  - `Pause`、`Resume`（POST）。
  - 「？說明」：換金鑰時機、QR 每桌一張＋櫃台一張、暫停到隔天 06:00 自動恢復。
- [ ] 測試：
  - `RotateKey_StoresHashOnly_VersionIncrements`
  - `VerifyKey_WrongOrOldKey_Null`
  - `Pause_UntilNext0600_AutoResumes`（以固定 UTC 時間呼叫）
  - `IsAccepting_OutsideHours_False`（台北 17:29 為 false，17:30、00:59 為 true，01:00 為 false）
  - `IsAccepting_NoKeyYet_False`
  - `Admin_RequiresManager`
- [ ] 實作 → 全部測試通過 → commit。

### Task 1.4：顧客進入與手機 cookie

**Files:** Create `Services/MobileDevice.cs`、`Controllers/MobileController.cs`（`[AllowAnonymous]`，`[Route("m")]`）、`Views/Mobile/_Layout.cshtml`（精簡、無員工選單、大字）、`Views/Mobile/Invalid.cshtml`；Test `tests/ManTingEats.Tests/MobileEntryTests.cs`

**Interfaces：**
- `sealed record MobileDeviceTicket(string DeviceId, int KeyVersion, DateTime ExpiresUtc)`
- `sealed class MobileDevice(IDataProtectionProvider dp)`
  - `string Protect(MobileDeviceTicket t)`
  - `MobileDeviceTicket? Unprotect(string? cookie)`：竄改或過期時回 null。
  - `static string Hash(string deviceId)`：SHA-256 hex。
- `MobileController`
  - `GET /m?k=`：
    - 驗證金鑰。手機原本已有同版本且未過期的票時沿用，否則發新票。
    - 設定 cookie，回 `303` 導向 `/m`。
  - `GET /m`（無 k）：
    - 票無效、或版本不等於目前金鑰版本 → `Invalid` 頁「QR Code 已失效，請重新掃描店內 QR Code」。
    - 不在受理時間或暫停中 → 「目前不受理手機點餐，請到櫃台點餐」。
  - 其他情況進入點餐頁（Task 1.5）。
- [ ] 測試：
  - `Entry_ValidKey_SetsCookieAnd303WithoutQuery`（檢查 Set-Cookie 屬性 HttpOnly、SameSite=Lax、Path=/m）
  - `Entry_InvalidKey_InvalidPage`
  - `Menu_NoCookie_InvalidPage`
  - `Menu_TamperedCookie_InvalidPage`
  - `Menu_OldKeyVersion_InvalidPage`
  - `Menu_Paused_ClosedMessage`
- [ ] 實作 → 全部測試通過 → commit。

### Task 1.5：顧客點餐頁與送出

**Files:** Create `Models/Commands/MobileOrderCommands.cs`、`Services/MobileOrderLimits.cs`、`Services/PickupCode.cs`、`Services/MobileOrderBuilder.cs`、`Views/Mobile/Menu.cshtml`；Modify `MobileController`（`Submit`）；Test `tests/ManTingEats.Tests/MobileSubmitTests.cs`、`PickupCodeTests.cs`

**Interfaces：**
- `static class MobileOrderLimits`：
  - `MaxQuantity = 30`、`MaxItems = 20`、`MaxCustomerNoteLength = 20`
  - `MaxPendingPerDevice = 3`、`MaxPendingTotal = 15`
  - `DineInTimeout = 10 分`、`TakeoutTimeout = 20 分`
  - `HighAmountThreshold = 2000m`
- `record MobileSubmitItem(int MenuItemId, int Quantity, int? SpiceLevel, List<int>? QuickNoteIds, string? CustomerNote, List<AddOnSelectionCommand>? AddOns)`
- `record MobileSubmitCommand(OrderChannel Channel, List<MobileSubmitItem> Items)`
  - 前端把購物車轉成 `Items[i].xxx` 表單欄位，比照 `Details.cshtml` 的寫法。
- `static class PickupCode`
  - `const string Letters = "ABCDEFGHJKMNPQRSTUVWXYZ"`（23 個）、`const string Digits = "23456789"`
  - `string? Next(IReadOnlySet<string> usedToday, RandomNumberGenerator rng)`：全部用完時回 null。
- `sealed class MobileOrderBuilder(AppDbContext db)`
  - `Task<(MobileOrder? Order, string? Error)> BuildAsync(MobileSubmitCommand cmd, string deviceHash, string? ip, int keyVersion, DateTime utcNow)`
  - 驗證項目：
    - 品項啟用、**分類啟用**。
    - 加料限支援加料的品項，且加料要啟用。
    - 辣度限支援辣度的品項，未給時用 `OrderLimits.DefaultSpiceLevel`。
    - QuickNote 存在，且適用該分類或共用。
    - 顧客備註經 `TextInput.Clean`，最多 20 字。
    - 份數 1～30、1～20 項。
  - 價格由菜單與加料重算，存送出當下的名稱與單價。外帶產生取件代碼，`ExpiresAt` 依通路計算。
- `POST /m/Submit`：
  - 受理檢查。
  - 同手機待確認未逾時 ≥3 時擋下「已有 3 張點單等待確認，請稍候或洽櫃台」。
  - 全店 ≥15 時擋下「目前點單較多，請到櫃台點餐」。
  - 取件代碼遇唯一索引衝突時重取，最多 3 次。
  - 成功後導向狀態頁 `/m/Order/{id}`。
- 點餐頁：
  - 依分類列出文字菜單，客製化面板（辣度、加料、快選、顧客備註 20 字）。
  - 「我的點單」顯示原價合計；購物車存 `localStorage`（鍵含營業日，重新整理後保留，送出成功後清空）。
  - 字體與按鈕放大；送出前選內用或外帶。
- [ ] 測試：
  - `Submit_PriceComputedByServer`（送出時夾帶的價格欄位被忽略）
  - `Submit_InactiveItemOrCategory_Rejected`
  - `Submit_AddOnOnUnsupportedItem_Rejected`
  - `Submit_QuickNoteOfOtherCategory_Rejected`
  - `Submit_CustomerNoteOver20_Rejected`
  - `Submit_Quantity31_Or21Items_Rejected`
  - `Submit_Takeout_GetsPickupCodeAnd20MinExpiry`
  - `Submit_DineIn_10MinExpiry_NoPickupCode`
  - `Submit_FourthPendingFromSameDevice_Rejected`
  - `Submit_16thPendingInStore_Rejected`
  - `Submit_Paused_Rejected`
  - `PickupCode_ExcludesConfusingChars_AndSkipsUsed`
  - `PickupCode_AllUsed_ReturnsNull`
- [ ] 實作 → 全部測試通過 → `dotnet build`（Razor）→ commit。

### Task 1.6：顧客狀態頁、取消、逾時

**Files:** Create `Services/MobileOrderExpiry.cs`、`Views/Mobile/Status.cshtml`；Modify `MobileController`；Test `tests/ManTingEats.Tests/MobileStatusTests.cs`

**Interfaces：**
- `static class MobileOrderExpiry`
  - `Task<int> ExpireDueAsync(AppDbContext db, DateTime utcNow)`：把 `Pending` 且 `ExpiresAt <= utcNow` 的點單改成 `Expired`。
  - 呼叫時機：狀態查詢、送出、佇列查詢、提醒查詢。不另開背景服務。
- `GET /m/Order/{id}`：只允許 `DeviceHash` 相符的手機查看，不符回 404。
- `GET /m/Order/{id}/State`：回 JSON `{ status, dailyNumber, pickupCode, isPaid }`，前端每 5 秒輪詢。
- 狀態頁顯示依 spec §3 狀態表。v44.1 先做這幾種：
  - 等待確認（可取消、外帶顯示取件代碼）
  - 已確認（大字單號）
  - 店家未受理（刪除或逾時）
- `POST /m/Order/{id}/Cancel`：限 `Pending` 且是同一支手機。
- [ ] 測試：
  - `Status_OtherDevice_404`
  - `State_ConfirmedShowsDailyNumber`
  - `Cancel_OnlyWhenPending`
  - `Expire_DineIn10Min_Takeout20Min`
  - `Expire_AcrossBusinessDayBoundary_UsesUtc`（05:55 送出的內用單，06:05 仍會逾時）
- [ ] 實作 → 全部測試通過 → commit。

### Task 1.7：確認轉單服務（從 OrderController 抽出共用邏輯）

**Files:** Create `Services/OrderItemFactory.cs`、`Services/OrderCreator.cs`、`Services/MobileOrderConfirmer.cs`；Modify `Controllers/OrderController.cs`（`BuildOrderItemAsync`、`Create` 取號迴圈改呼叫共用服務，**行為不變**）；Test `tests/ManTingEats.Tests/MobileConfirmTests.cs`（既有 OrderController 測試必須全過，作為重構保護）

**Interfaces：**
- `sealed class OrderItemFactory(AppDbContext db)`
  - `Task<(OrderItem? Item, string? Error)> BuildAsync(AddOrderItemCommand c)`
  - 從 `OrderController.BuildOrderItemAsync` 原封不動搬出；OrderController 改成呼叫它。
- `sealed class OrderCreator(AppDbContext db, ILogger<OrderCreator> log)`
  - `Task<Order?> CreateAsync(OrderChannel channel, string? tableNumber, int employeeId, DateTime? submittedAt, Func<Order, Task>? beforeSave = null)`
  - 撞號重試 3 次，邏輯從 `Create` 搬出。`beforeSave` 讓呼叫端在同一次存檔內加入品項、更新點單。失敗回 null。
- `sealed class MobileOrderConfirmer(AppDbContext db, OrderItemFactory f, OrderCreator c)`
  - `Task<ConfirmResult> ConfirmAsync(int mobileOrderId, int employeeId, DateTime utcNow)`
  - `ConfirmResult(bool Success, int? OrderId, string? Error)`
  - 流程（新單）：
    1. 確認點單仍是 `Pending` 且未逾時。
    2. 用目前菜單重建品項：快選、顧客備註組成 `Note`（見 Global Constraints）。任何品項失敗時回錯誤「『{品名}』已下架或加料已停用，請刪除此單並請客人到櫃台點餐」，點單不變。
    3. 透過 `OrderCreator` 建單：`SubmittedAt` 等於點單送出時間，建單員工為確認者。在 `beforeSave` 內把點單改為 `Confirmed`，並記錄 `ResultOrderId`、確認者、確認時間。
  - **只成功一次**：點單狀態更新用條件式 `ExecuteUpdateAsync(Status == Pending → Confirmed)`，受影響列數 0 時整筆取消，回「這張點單已被處理」。SQLite 測試也要可測，必要時改用交易加重讀。
  - 待出單 20 種上限、訂單總額上限沿用 `OrderLimits`。
- [ ] 測試：
  - `Confirm_CreatesOrderWithSubmittedAtAndConfirmer`
  - `Confirm_NoteFormat_QuickNotesAndCustomerNote`
  - `Confirm_Twice_CreatesOneOrder`
  - `Confirm_ItemDeactivatedAfterSubmit_RejectedAndStaysPending`
  - `Confirm_Expired_Rejected`
  - `Confirm_DailyNumberCollision_Retries`（沿用 v43.3 的 interceptor 測試方式）
  - 既有 `OrderControllerTests` 全過
- [ ] 實作 → 全部測試通過 → commit。

### Task 1.8：iPad 提醒、佇列、確認與刪除

**Files:** Create `ViewComponents/MobileOrderAlertViewComponent.cs`、`Views/Shared/Components/MobileOrderAlert/Default.cshtml`、`Controllers/MobileQueueController.cs`（`[Authorize]`）、`Views/Order/_MobileQueue.cshtml`；Modify `Views/Shared/_Layout.cshtml`（登入時在待出單提醒旁呼叫）、`Views/Order/Index.cshtml`（找單表單之後、「未結帳」之前插入佇列）、`Controllers/OrderController.cs`（Index 的 view model 帶佇列資料）；Test `tests/ManTingEats.Tests/MobileQueueTests.cs`

**Interfaces：**
- `MobileQueueController`
  - `GET Count`：回 JSON `{ count }`。查詢前先 `ExpireDueAsync`。
  - `POST Confirm/{id}`：
    - 成功時，非手機請求設 `TempData["AutoPrint"]=true`，手機請求提示「請到 iPad 按確認訂單」，再導向 `Order/Details/{orderId}`。外帶出單後沿用 `MarkPrinted` 自動開結帳。
    - 失敗時 `TempData["Error"]`，導回 `Order/Index`。
  - `POST Delete/{id}`：`Pending` 改為 `StoreDeleted`，記錄刪除者。
- 全站提醒：
  - 「📱 手機點單 N 張待確認」，點了跳到 `Order/Index#mobile-queue`。
  - 每 10 秒 fetch `Count`，數量增加時加 CSS 閃動 class。
  - 沒有待確認時不顯示。
- 佇列卡片（依送出時間排序）：
  - 外帶取件代碼或「內用」、送出幾分鐘前、品項明細（快選與「顧客備註：」分開）、原價合計。
  - 金額超過 `HighAmountThreshold` 時標紅。
  - 按鈕：「確認並出單」（主要）、「刪除」。
- 佇列標題旁顯示受理狀態，並有「暫停／恢復手機點餐」按鈕（spec §4），呼叫 `MobileOrderSettings.PauseAsync`／`ResumeAsync`。店員就能操作，不限店長，因為太忙時要能立刻暫停。暫停中顯示「已暫停，到明早 06:00 自動恢復」。
- 「？說明」（點餐頁）：手機點單要店員確認才成單，以及確認、刪除、逾時、暫停的規則。
- [ ] 測試：
  - `Count_ExcludesExpired`
  - `Confirm_RedirectsToDetailsWithAutoPrint`
  - `Confirm_FromPhone_NoAutoPrint`
  - `Delete_MarksStoreDeleted`
  - `Queue_RequiresLogin`
  - `PauseFromQueue_StaffAllowed`
- [ ] 實作 → 全部測試通過 → `dotnet build` → commit。

### Task 1.9：文件

- 依 DEVELOPMENT 7.3 在 MEMORY 新增 v44.1 條目，註明「部署但未上線（尚未產生金鑰）」。
- PRD 註記實作調整。
- `docs/operations.md` 加「手機點餐上線檢查清單」草稿，v44.3 完成。
- commit。

---

## v44.2 加點與提醒（v44.1 合併後另開分支）

### Task 2.1：加點與打包加點

**Files:** Modify `MobileSubmitCommand`（加 `int? TargetOrderId`、`bool IsPackaging`）、`MobileOrderBuilder`、`MobileController`（狀態頁「加點」按鈕帶入目標單、加點頁「這次要打包帶走」勾選）、`MobileOrderConfirmer`（併單分支）；Test `MobileAddOnOrderTests.cs`

- 加點限制：
  - 目標單須為同一支手機確認過的單（`ResultOrderId` 屬於這支手機的點單）。
  - 須為內用、`Open`。
  - 打包只在加點時可選。
- 確認併單：
  - 以 `Order.Version` 並行控制，比照 `SaveWithOneRetryAsync` 重讀重試一次。
  - 仍衝突時回「訂單剛被其他裝置修改，請重新整理後再操作。」，點單維持待確認。
  - 打包品項的 Note 加「打包」。
- [ ] 測試：
  - `AddOn_MergesIntoSameOrder_SameDailyNumber`
  - `AddOn_PackagingAddsNote`
  - `AddOn_TargetOfOtherDevice_Rejected`
  - `AddOn_ConcurrentEdit_RetriesThenBlocks`
  - `AddOn_TargetTakeout_Rejected`

### Task 2.2：再點一單、原單已結帳改開新單

- 狀態頁：
  - 外帶已確認、或原單已結帳時，顯示「再點一單」，進入全新點餐。
  - 原單已結帳顯示「已結帳，謝謝光臨」。
- 佇列：
  - 加點的目標單已非 `Open` 時，卡片顯示「原單已結帳」與「改開新單」按鈕。
  - 按下後呼叫 `ConfirmAsNewAsync`，以內用新單建立：`ResultOrderId` 記新單，`TargetOrderId` 保留原單。
- [ ] 測試：
  - `State_OriginalPaid_ShowsReorder`
  - `Queue_TargetClosed_ShowsConfirmAsNew`
  - `ConfirmAsNew_CreatesNewOrderKeepsTarget`

### Task 2.3：提示音循環與卡片倒數

- 提示音：
  - 提醒列旁有「開啟提示音」按鈕，以 Web Audio 解鎖。
  - 只要 `count > 0`，每 30 秒叮一次；開啟狀態只存在頁面記憶體。
  - 未開啟時顯示「🔇 提示音未開啟，點此開啟」。
- 卡片倒數：
  - 依 `ExpiresAt` 顯示「剩 N 分」，剩 3 分鐘內變紅；前端每 30 秒更新，不必重新載入。
- [ ] 本機實測步驟（前端行為不寫自動測試）：
  - 開啟提示音後連續兩張點單，確認重複響。
  - 重新整理後出現 🔇。
  - 倒數變紅。
- 文件、MEMORY、commit。

---

## v44.3 防護（v44.2 合併後另開分支；完成後才可上線）

### Task 3.1：IP 頻率限制

- 送出時計算同一 IP 10 分鐘內的點單數，≥5 張擋下「送出太頻繁，請稍後再試或洽櫃台」。
  - IPv6 以 /64 前綴計算，IPv4 以完整位址。
  - 以資料庫 `MobileOrder.IpAddress` 計算，重新啟動不歸零。
- `static string MobileIp.Normalize(IPAddress?)` 回傳計算用的鍵。
- [ ] 測試：
  - `Submit_SixthFromSameIpIn10Min_Rejected`
  - `Ipv6_SamePrefix64_CountedTogether`
  - `Submit_AfterWindow_Allowed`

### Task 3.2：封鎖與封鎖名單

- 刪除時的勾選：
  - 「封鎖這支手機」預設勾選，到隔天 06:00。
  - 「封鎖 IP」預設不勾，1 小時；旁邊提示「同一電信基地台的其他客人可能一起被擋」。
- 被封鎖的手機送出、或查看狀態時，顯示「目前無法受理手機點餐，請洽櫃台」。
- 「手機點餐」頁加封鎖名單：類型、到期時間、建立者，可逐筆解除。不顯示 IP 明文，只顯示雜湊的前 8 碼。
- [ ] 測試：
  - `Delete_DefaultBlocksDeviceOnly`
  - `BlockedDevice_SubmitRejected_UntilNext0600`
  - `IpBlock_OneHour`
  - `Unblock_RemovesBlock`
  - `Blocklist_RequiresManager`

### Task 3.3：佇列風險標示與 IP 清除

- 卡片標示：
  - 「這支手機今天被刪過單」
  - 「同 IP 10 分鐘內多張」（≥3 張）
  - 金額超過 NT$2,000（v44.1 已有）
- `MobileOrderExpiry` 同時清空送出超過 7 天的點單 IP，呼叫時機同逾時。
- [ ] 測試：
  - `RiskFlags_DeletedToday_SameIpBurst`
  - `IpPurgedAfter7Days`

### Task 3.4：上線檢查清單

- `docs/operations.md` 完成「手機點餐上線」步驟：
  1. Cloudflare 改橘雲。
  2. 確認日誌為真實 IP。
  3. 執行 `/security-review`。
  4. 店長產生金鑰。
  5. 列印 QR：每桌＋櫃台。
  6. 店內實測：iPhone Safari、Android Chrome。
- MEMORY、PRD 狀態改「已定案、待上線」，commit。
