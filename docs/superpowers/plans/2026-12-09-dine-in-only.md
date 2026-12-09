# v47 限內用品項 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 店長可把品項（例如啤酒）設為「限內用」，外帶單（店員與顧客手機）不能點這些品項。

**Architecture:**
- `MenuItem.DineInOnly`（bool，預設 false）。Migration 只新增欄位。
- 驗證放在「知道通路」的地方：店員端在 `OrderController` 的加點與改通路，手機端在 `MobileOrderBuilder`（送出）與 `MobileOrderConfirmer`（確認時依當下菜單重驗）。`OrderItemFactory` 不知道通路，不改。
- 共用一個小工具產生錯誤訊息（列出品名），三處一致。

**Tech Stack:** ASP.NET Core 10 MVC、EF Core 9（Pomelo MySQL；測試 SQLite in-memory）、xUnit。

**Spec:** 使用者 2026-12-09 已同意的設計（記在 `.github/MEMORY.md` v44.5 條目「v47 限內用品項」）；本版另寫 `docs/prd/v47.md`（Task 1）。

## Global Constraints

- 品項逐一設定，不做分類層級。只新增欄位，不動既有資料；既有品項全部維持可外帶。
- 店員端（iPad）：外帶單的訂單頁上，限內用品項卡片顯示「限內用」且不可點；伺服器加點時再擋。訂單含限內用品項時不能改外帶（外帶改內用照常）。
- 手機端：菜單上的限內用品項顯示「限內用」標籤、照常可加入購物車；選外帶送出時擋下；伺服器送出時擋；店員確認外帶點單時依當下菜單重驗（比照下架，擋下並提示刪單請客人到櫃台）。加點一律內用，不受影響。
- 舊訂單、報表、日結、結帳不變。
- 錯誤訊息格式（品名去 emoji、以「、」連接）：
  - 店員加點：`「啤酒、台啤」限內用，外帶單不能點`
  - 改外帶：`這張單有限內用品項（啤酒），不能改外帶`
  - 手機送出：`「啤酒」限內用，請改選內用或移除`
  - 確認外帶點單：`「啤酒」已改為限內用，請刪除此單並請客人到櫃台點餐`
- 註解繁中說明為什麼；改到的頁面更新「？說明」；觸控 44px；SQLite 金額取回記憶體加總。

## Review Focus

1. 編號快速輸入（例如 `12*2`）在外帶單點限內用品項 → 伺服器擋下，訊息清楚，不出錯 → Task 2 測試。
2. 同一批加點混合一般品項與限內用品項（外帶單）→ 整批擋下，不能只加一半 → Task 2 測試。
3. 店長在外帶點單送出後才把品項改成限內用 → 確認時擋下、點單維持待確認 → Task 3 測試。
4. 訂單裡的限內用品項已被移除後，改外帶應允許 → Task 2 測試。
5. 改單（v46 EditItem）不會讓外帶單出現限內用品項（品項不變），不需另外處理；確認既有 EditItem 測試不受影響。

---

### Task 1：資料欄位、Migration、菜單管理、PRD

**Files:**
- Modify: `Models/Entities/MenuItem.cs`（`DineInOnly`）
- Create: `Migrations/*_AddMenuItemDineInOnly.cs`（`dotnet ef migrations add AddMenuItemDineInOnly`，Up 只 AddColumn bool not null default false）
- Modify: `Models/Commands/MenuItemCommands.cs`（Create／Update 命令加 `[property: Display(Name = "限內用（不可外帶）")] bool DineInOnly = false`）
- Modify: `Controllers/MenuController.cs`（:74 建立、:94 編輯載入、:126 更新時帶入）
- Modify: `Views/Menu/Create.cshtml`、`Views/Menu/Edit.cshtml`（比照「開放調整辣度」的 switch，加說明小字「啤酒等外帶不能賣的品項；外帶單與手機外帶都不能點」）
- Modify: `Views/Menu/Index.cshtml`（:67 一帶標籤區加「限內用」標籤）
- Create: `docs/prd/v47.md`（背景、使用者決定、規則、驗收；狀態已定案）
- Create: `Services/DineInOnlyRule.cs`
- Test: 既有菜單管理測試檔（搜尋 MenuController 測試）、新 `DineInOnlyRuleTests.cs`

**Interfaces:**
- Produces:
  - `MenuItem.DineInOnly : bool`
  - `static class DineInOnlyRule`：
    - `string? TakeoutViolationNames(IEnumerable<MenuItem> items)`：回傳限內用品名（`OrderTicket.StripEmoji` 後去重、以「、」連接），沒有時 null。
    - `const` 或方法產生 Global Constraints 的四種訊息：`StaffAddMessage(names)`、`ChangeToTakeoutMessage(names)`、`MobileSubmitMessage(names)`、`MobileConfirmMessage(names)`。

- [ ] 寫失敗測試：`Create_DineInOnly_Saved`、`Update_DineInOnly_Saved`、`DineInOnlyRule_Names_StripEmojiAndJoin`、`DineInOnlyRule_NoneReturnsNull`
- [ ] 實作上列；Migration 檢查只新增欄位
- [ ] 完整測試通過（基準 655）；commit `feat: 品項限內用設定（v47 Task 1）`

### Task 2：店員端（加點、改通路、訂單頁卡片）

**Files:**
- Modify: `Controllers/OrderController.cs`（`ApplyAddItemsAsync`：訂單為外帶時，批次中有 `DineInOnly` 品項就整批擋下；`ChangeChannel` 改外帶時檢查現有品項）
- Modify: `Views/Order/Details.cshtml`（:179 一帶菜單卡片：外帶單時限內用品項卡片加「限內用」標示並 `disabled`，點擊不加入；編號快速輸入在前端也提示，伺服器仍為準；內用單只顯示小標示不禁用）、「？說明」加一條
- Test: `OrderControllerTests.cs`

**Interfaces:**
- Consumes: Task 1 的 `MenuItem.DineInOnly`、`DineInOnlyRule`。

- [ ] 寫失敗測試：
  - `AddItems_TakeoutWithDineInOnly_Rejected`（訊息 `「啤酒」限內用，外帶單不能點`，訂單無新增）
  - `AddItems_TakeoutMixedBatch_RejectedWhole`
  - `AddItems_DineInWithDineInOnly_Allowed`
  - `ChangeChannel_ToTakeoutWithDineInOnlyItem_Rejected`（回應與既有 ChangeChannel 錯誤回應方式一致，通路不變）
  - `ChangeChannel_ToTakeoutAfterDineInOnlyRemoved_Allowed`
  - `ChangeChannel_ToDineIn_Unaffected`
- [ ] 實作；前端卡片禁用與標示
- [ ] 完整測試；commit `feat: 店員外帶單不能點限內用品項（v47 Task 2）`

### Task 3：手機端（菜單標示、送出、確認）

**Files:**
- Modify: `Models/MobileMenuViewModel.cs`（`MobileMenuItem` 加 `DineInOnly`）與建立它的查詢
- Modify: `Views/Mobile/Menu.cshtml`（品項名旁「限內用」標籤；送出時若選外帶且購物車有限內用品項，擋下並在通路選項上方顯示 `MobileSubmitMessage`，比照 v44.5 的「請先選內用或外帶」提示樣式）
- Modify: `Services/MobileOrderBuilder.cs`（:44 一帶通路決定後：外帶且有限內用品項 → 回 `MobileSubmitMessage`；加點強制內用不受影響）
- Modify: `Services/MobileOrderConfirmer.cs`（確認外帶點單、非改開新單時，依當下菜單檢查限內用 → 回 `MobileConfirmMessage`，點單維持待確認）
- Modify: `Views/Order/Index.cshtml`「？說明」（手機點單可能因限內用被擋）、`docs/operations.md` 視需要
- Test: `MobileSubmitTests.cs`、`MobileConfirmTests.cs`

- [ ] 寫失敗測試：
  - `Submit_TakeoutWithDineInOnly_Rejected`
  - `Submit_DineInWithDineInOnly_Allowed`
  - `Submit_AddOnWithDineInOnly_Allowed`
  - `Confirm_TakeoutItemBecameDineInOnly_RejectedStaysPending`
  - `ConfirmAsNew_DineInOnly_Allowed`（改開新單一律內用）
  - `Menu_DineInOnlyFlagPassedToView`
- [ ] 實作；前端提示
- [ ] 完整測試；commit `feat: 手機外帶不能點限內用品項（v47 Task 3）`

---

## 收尾（控制者）

- 最終審查、本機 Chrome 實測：菜單管理設定啤酒限內用 → iPad 外帶單卡片不可點、改外帶被擋 → 手機選外帶送出被擋、選內用可送 → 送出外帶單後改限內用再確認被擋。測完把啤酒改回、清測試資料並回報。
- `.github/MEMORY.md` 新增 v47 條目與進度（部署需套用 Migration `AddMenuItemDineInOnly`；店內需知：到菜單管理把啤酒等勾「限內用」）。
- squash 成 `feat: 限內用品項（v47）`；commit、合併、push、部署前都先問使用者。
