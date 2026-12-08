# v45 日結記錄天氣、節日與活動 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 日結時記錄天氣、體感與活動標籤，節日自動帶入；首頁提醒今明兩天的節日／活動與上次營收，日結紀錄顯示每日資訊，營收報表比較不同條件的平均營收。

**Architecture:** 天氣與活動存在新表 `DayInfo`（每營業日一筆）與 `DayInfoEventTag`，與 `DailyClosing` 分開，讓未來活動可事先登記、事後修改不影響日結。節日不入庫：`HolidayCalendar`（靜態類別）讀內嵌的政府日曆 JSON，並以規則與 `TaiwanLunisolarCalendar` 算出不放假節日。統計為純函式 `ImpactAnalysis`，營收取每營業日最後一次日結的 `TotalSales`。

**Tech Stack:** ASP.NET Core 10 MVC、EF Core 9（Pomelo MySQL；測試 SQLite in-memory `EnsureCreated`）、xUnit。

**Spec:** `docs/prd/v45.md`

## Global Constraints

- 程式碼註解、畫面文字、文件用繁體中文；註解說明「為什麼」（CLAUDE.md）。
- 營業日一律用 `TaipeiTime.BusinessToday`（06:00 切換）；日期欄位 `HasColumnType("date")`，比照 `Order.BusinessDate`。
- SQLite 測試不支援 decimal 彙總：金額取回記憶體再加總（同 `HomeController`）。
- 每個營業日可能有多次日結（重新日結會新增一筆）；營收一律取該日 **Id 最大**那筆的 `TotalSales`（店內＋外送）。
- 店長限定用 `[Authorize(Roles = AppRoles.Manager)]`。
- 觸控目標 44px（`btn-touch` 或既有樣式）。
- 改到的頁面都要同步更新「？說明」（DEVELOPMENT 7.2）：日結頁、日結明細、營收報表、今日概況、新的活動頁。
- 天氣選項與顯示文字（spec 第 4 節）：☀️晴、☁️陰、🌦️短暫雨、🌧️雨、⛈️大雨、🌀颱風；體感：🥶冷、🙂舒適、🥵熱。
- 預設活動標籤（spec 5.1）：🎪附近活動或廟會、🎤演唱會或球賽、📚考試週、💰發薪日、🎉自家促銷、👥團體或包場。標籤名稱最多 20 字、不可重複。
- 多個項目串接顯示時用「 · 」分隔，例如「🌧️雨 · 🥶冷 · 西洋情人節 · 🎪附近活動或廟會」。
- 分支 `feature/v45`（worktree）；完成後由使用者決定 squash 合併回 main（使用者要求功能完成後才 commit 到 main）。

## Review Focus

1. 跨年連假（12/31～1/1 分屬兩個年度資料檔）要標成同一段連假 → Task 1 測試 `For_LongWeekendAcrossYearBoundary`。
2. 已停用的標籤若已記在某天，日結重填與事後修改時要維持勾選、不被默默移除 → Task 4、5 測試。
3. 竄改表單送出不存在或已停用（且當天沒記）的標籤 Id → 忽略，不報錯 → Task 2 測試 `Apply_IgnoresUnknownAndNewlyInactiveTags`。
4. 竄改表單登記過去日期的活動 → 擋下 → Task 3 測試 `Register_PastDate_Rejected`。
5. 報表區間內沒有任何日結 → 區塊顯示「此區間沒有日結資料」，不除以零 → Task 7 測試。

---

### Task 1: 節日計算 `HolidayCalendar` 與政府日曆資料檔

**Files:**
- Create: `Services/HolidayCalendar.cs`
- Create: `Data/Holidays/2026.json`、`Data/Holidays/2027.json`
- Create: `scripts/dev-data/convert-gov-calendar.md`（說明每年如何下載與轉檔；不寫轉檔程式也可，步驟須可重現）
- Modify: `ManTingEats.csproj`（`<EmbeddedResource Include="Data/Holidays/*.json" />`）
- Test: `tests/ManTingEats.Tests/HolidayCalendarTests.cs`

**Interfaces:**
- Produces（namespace `ManTingEats.Services`）：
  - `public enum HolidayKind { NationalHoliday, LongWeekend, MakeupWorkday, Festival }`
  - `public sealed record Holiday(string Name, HolidayKind Kind);`
  - `public sealed record OfficialDay(DateTime Date, string? Name, bool IsHoliday);`
  - `public static class HolidayCalendar`
    - `public static IReadOnlyList<Holiday> For(DateTime date)`：用內嵌資料
    - `public static IReadOnlyList<Holiday> For(DateTime date, IReadOnlyDictionary<DateTime, OfficialDay> official)`：測試用
    - `public static bool HasOfficialData(int year)`
    - `public static readonly IReadOnlyList<string> FestivalOrder`：依 spec 3.2 的順序，`["西洋情人節","母親節","父親節","萬聖節","七夕","中元節","平安夜","聖誕節","跨年夜","尾牙季"]`

**規則：**
- JSON 只存「例外日」：`[{"date":"2026-01-01","name":"開國紀念日","isHoliday":true}, ...]`。
  - 平日放假（含彈性放假）存 `isHoliday:true`。
  - 週末補班存 `isHoliday:false`。
  - 落在週末且有節日名稱的放假日也要存。
- 判斷是否放假：`official[d]?.IsHoliday ?? 是否為週末`。
- 回傳順序：國定假日 → 連假 → 補班日 → 不放假節日（依 `FestivalOrder`）。
  - **國定假日**：`official` 有該日、`IsHoliday` 為 true 且 `Name` 非空。`Holiday.Name` 用資料檔名稱，Kind 為 `NationalHoliday`。
  - **連假**：包含該日、連續放假天數 ≥3 的區間。名稱為 `連假（N 天）`。往前後找時可跨年度，兩個年度的資料要合併查。
  - **補班日**：`official` 有該日、`IsHoliday` 為 false 且是週六或週日。名稱為「補班日」。
- 不放假節日規則見 spec 3.2，以 `TaiwanLunisolarCalendar` 換算。
  - 月份正規化：`leap = GetLeapMonth(year)`；若 `leap > 0 && m >= leap`，則 `m - 1`。`m == leap` 就是閏月本身。
  - 七夕、中元：正規化月為 7、非閏月、日為 7 或 15。
  - 尾牙季：正規化月為 12（閏十二月也算），且隔天不是農曆 1/1（除夕不算）。

- [ ] **Step 1：取得政府日曆並轉檔**
  - 從政府資料開放平臺「中華民國政府行政機關辦公日曆表」（data.gov.tw dataset 14718）下載 2026、2027 年的 CSV，轉成上述 JSON。
  - 步驟寫進 `scripts/dev-data/convert-gov-calendar.md`。
  - 下載不到（無網路）時回報 BLOCKED，**不可自行編造日期**。

- [ ] **Step 2：寫失敗測試**（`official` 用測試內自建字典，除最後兩個以外）

```csharp
[Fact] public void For_NamedWeekdayHoliday_IsNationalHoliday()        // 2026-01-01 週四、Name="開國紀念日" → 含 ("開國紀念日", NationalHoliday)
[Fact] public void For_FourDayLongWeekend_EveryDayLabelled()          // 週四、週五放假＋週末 → 四天都含 ("連假（4 天）", LongWeekend)
[Fact] public void For_NormalWeekend_IsNotLongWeekend()               // 一般週六 → 不含 LongWeekend
[Fact] public void For_MakeupSaturday_IsMakeupWorkday()               // 週六 IsHoliday=false → ("補班日", MakeupWorkday)，且不算放假
[Fact] public void For_LongWeekendAcrossYearBoundary()                // 2027-12-31（週五）放假＋2028-01-01 週六、01-02 週日 → 三天皆「連假（3 天）」
[Theory]
[InlineData("2026-02-14", "西洋情人節")] [InlineData("2026-05-10", "母親節")] [InlineData("2027-05-09", "母親節")]
[InlineData("2026-08-08", "父親節")] [InlineData("2026-10-31", "萬聖節")]
[InlineData("2026-12-24", "平安夜")] [InlineData("2026-12-25", "聖誕節")] [InlineData("2026-12-31", "跨年夜")]
public void For_FixedAndRuleFestivals(string date, string name)       // 含 (name, Festival)
[Fact] public void For_LunarFestivals_2026()                          // 七夕 2026-08-19、中元 2026-08-27（以 TaiwanLunisolarCalendar 驗算後寫死）
[Fact] public void For_LeapMonthYear_OnlyNonLeapSeventhMonth()        // 找一個有閏六月或閏七月的年份（如 2025 閏六月），七夕只出現一天
[Fact] public void For_WeiyaSeason_StartsLunarTwelfthFirstEndsBeforeEve() // 2026 農曆年（2027 春節 2027-02-06）：農曆 12/1 當天含「尾牙季」、前一天不含；除夕 2027-02-05 不含、2027-02-04 含
[Fact] public void For_MultipleOnSameDay_OrderedByKind()              // 同日國定假日＋連假＋節日 → 順序 National, LongWeekend, Festival
[Fact] public void EmbeddedData_KnownHolidays()                       // 內嵌資料：2026-01-01、2027-01-01 含 NationalHoliday；2026-10-10 含名稱有「國慶」的 NationalHoliday
[Fact] public void HasOfficialData_TrueFor2026And2027_FalseFor2030()
```

- [ ] **Step 3：執行測試確認失敗** `dotnet test tests/ManTingEats.Tests --filter HolidayCalendarTests`，預期編譯失敗。
- [ ] **Step 4：實作 `HolidayCalendar`**：內嵌資源用 `Assembly.GetManifestResourceStream` 讀，第一次使用時載入成靜態 `Lazy` 字典。
- [ ] **Step 5：測試通過**，再跑全部測試。
- [ ] **Step 6：Commit** `feat(v45): 節日計算與政府日曆資料`

---

### Task 2: 資料表、顯示文字與 `DayInfoStore`

**Files:**
- Create: `Models/Enums/Weather.cs`、`Models/Enums/Feel.cs`
- Create: `Models/Entities/DayInfo.cs`、`Models/Entities/EventTag.cs`、`Models/Entities/DayInfoEventTag.cs`
- Create: `Services/DayLabels.cs`、`Services/DayInfoStore.cs`
- Modify: `Data/AppDbContext.cs`
- Create: Migration `AddDayInfoAndEventTags`（`dotnet ef migrations add AddDayInfoAndEventTags`）
- Test: `tests/ManTingEats.Tests/DayInfoStoreTests.cs`

**Interfaces:**
- Produces：
  - `public enum Weather { Sunny = 1, Cloudy = 2, Showers = 3, Rain = 4, HeavyRain = 5, Typhoon = 6 }`
  - `public enum Feel { Cold = 1, Comfortable = 2, Hot = 3 }`
  - `DayInfo { int Id; DateTime BusinessDate; Weather? Weather; Feel? Feel; List<DayInfoEventTag> EventTags; int? UpdatedByEmployeeId; Employee? UpdatedByEmployee; DateTime UpdatedAt }`
    - `BusinessDate` 為 date、唯一索引。
  - `EventTag { int Id; required string Name; bool IsActive = true; int SortOrder }`：Name 最長 20、唯一索引。
  - `DayInfoEventTag { int DayInfoId; DayInfo? DayInfo; int EventTagId; EventTag? EventTag }`：複合主鍵 `(DayInfoId, EventTagId)`。
  - `AppDbContext`：`DbSet<DayInfo> DayInfos`、`DbSet<EventTag> EventTags`、`DbSet<DayInfoEventTag> DayInfoEventTags`。
  - 預設 6 個標籤以 `HasData` 種入（Id 1～6、SortOrder 1～6、名稱見 Global Constraints），SQLite 測試也會有。
  - `public static class DayLabels`
    - `string Text(Weather w)`、`string Text(Feel f)`
    - `string Summary(DayInfo? info, IEnumerable<Holiday> holidays)`：依序為天氣、體感、節日名稱、活動標籤（依 SortOrder）。全部沒有時回 `""`。
  - `public static class DayInfoStore`
    - `Task<Dictionary<DateTime, DayInfo>> LoadAsync(AppDbContext db, DateTime start, DateTime endInclusive)`：Include 標籤。
    - `Task<DayInfo> ApplyAsync(AppDbContext db, DateTime date, Weather? weather, Feel? feel, IReadOnlyCollection<int> tagIds, int employeeId)`
      - 新增或更新該日資料，標籤整組換成 `tagIds`。
      - 只接受「啟用中」或「該日已記錄」的標籤，其餘 Id 忽略。
      - 寫入 `UpdatedByEmployeeId` 和 `UpdatedAt = DateTime.UtcNow`。
      - **不呼叫 SaveChanges**，由呼叫端與其他變更一起存。
    - `Task AddTagsAsync(AppDbContext db, DateTime date, IReadOnlyCollection<int> tagIds, int employeeId)`
      - 登記活動用：只加不減、只接受啟用中的標籤、不動天氣。
      - 同樣不 SaveChanges。

- [ ] **Step 1：寫失敗測試**

```csharp
[Fact] public void SeededTags_AreSixDefaultsInOrder()                 // 名稱與順序同 Global Constraints
[Fact] public async Task Apply_CreatesThenUpdatesSameDay()            // 兩次 Apply 同日 → DayInfos 只有 1 筆，值為第二次
[Fact] public async Task Apply_ReplacesTagSet()                       // {1,2} → {2,3}
[Fact] public async Task Apply_IgnoresUnknownAndNewlyInactiveTags()   // Id 999、當天未記錄的停用標籤 → 不寫入、不丟例外
[Fact] public async Task Apply_KeepsInactiveTagAlreadyOnDay()         // 當天已有標籤 2，之後停用 2，再 Apply {2} → 仍保留
[Fact] public async Task AddTags_UnionsAndKeepsWeather()
[Fact] public void Summary_JoinsInOrder()                              // Rain＋Cold＋[西洋情人節]＋[🎪附近活動或廟會] → "🌧️雨 · 🥶冷 · 西洋情人節 · 🎪附近活動或廟會"
[Fact] public void Summary_Empty_ReturnsEmptyString()
```

- [ ] **Step 2：執行測試確認失敗。**
- [ ] **Step 3：實作 entity、DbContext 設定、`DayLabels`、`DayInfoStore`，並產生 migration。**
  - 確認 Up 只有 CreateTable、CreateIndex、InsertData。
- [ ] **Step 4：測試通過，再跑全部測試。**
- [ ] **Step 5：Commit** `feat(v45): 營業日資訊與活動標籤資料表`

---

### Task 3: 活動頁 `EventController`（未來活動＋活動標籤）

**Files:**
- Create: `Controllers/EventController.cs`、`Models/Commands/EventCommands.cs`、`Models/EventViewModels.cs`
- Create: `Views/Event/Index.cshtml`（兩個分頁：未來活動、活動標籤）、`Views/Event/EditTag.cshtml`
- Test: `tests/ManTingEats.Tests/EventControllerTests.cs`

**Interfaces:**
- Consumes：`DayInfoStore.AddTagsAsync`、`HolidayCalendar.For`、`DayLabels`。
- Produces（整個 controller 為 `[Authorize(Roles = AppRoles.Manager)]`）：
  - `Index(string? tab)`：`tab` 為 `"events"`（預設）或 `"tags"`。
    - 未來活動列表：今天以後有標籤的 DayInfo，依日期排序。每列顯示日期、星期、標籤（各有移除按鈕）、該日節日。
    - 標籤列表：全部標籤依 SortOrder，顯示啟用狀態。
  - `Register(RegisterEventCommand command)` POST，`RegisterEventCommand(DateTime Date, IReadOnlyList<int>? EventTagIds)`：
    - 日期早於今天時提示「只能登記今天以後的活動。」
    - 沒勾標籤時提示「請選擇活動。」
    - 成功提示「已登記 MM/dd 的活動。」，導回 Index。
  - `RemoveRegistration(DateTime date, int eventTagId)` POST：只限今天以後，移除該日的這個標籤。
  - `CreateTag(string name)` POST：名稱去頭尾空白，必填（「請輸入標籤名稱」）、最多 20 字（「標籤名稱不得超過 20 字」）、不可重名（「已有同名標籤」）。SortOrder 為目前最大值 + 1。
  - `EditTag(int id)` GET／`EditTag(int id, string name)` POST：驗證同上，排除自己。
  - `ToggleTag(int id)` POST：切換啟用。
  - `MoveTag(int id, int direction)` POST：-1 上移、1 下移，與相鄰標籤交換 SortOrder，比照 `MenuController.MoveQuickNote`。
  - 「？說明」寫明：這裡登記的活動會出現在首頁提醒，日結時也會預先勾好；停用的標籤不會出現在快選，但已記錄的日子照常顯示。

- [ ] **Step 1：寫失敗測試**

```csharp
[Fact] public async Task Register_FutureDate_AddsTags()
[Fact] public async Task Register_PastDate_Rejected()                 // TempData["Error"] == "只能登記今天以後的活動。"，無資料寫入
[Fact] public async Task Register_NoTags_Rejected()
[Fact] public async Task RemoveRegistration_RemovesOnlyThatTag()
[Fact] public async Task CreateTag_TrimsAndAppendsSortOrder()
[Fact] public async Task CreateTag_DuplicateOrTooLong_Rejected()
[Fact] public async Task ToggleTag_InactiveTagStillShownOnRecordedDay() // 停用後，Index 未來活動列表仍顯示該日的這個標籤
[Fact] public async Task MoveTag_SwapsWithNeighbor()
[Fact] public void Controller_RequiresManagerRole()                   // 以反射檢查 Authorize Roles，比照 DailyClosingControllerTests.HistoryActions_RequireManagerRole
```

- [ ] **Step 2：執行測試確認失敗。** **Step 3：實作 controller 與 view。** **Step 4：測試通過。**
- [ ] **Step 5：Commit** `feat(v45): 活動頁（登記未來活動、管理標籤）`

---

### Task 4: 日結表單點選天氣、體感、活動

**Files:**
- Modify: `Models/Commands/DailyClosingCommands.cs`
  - `CloseDayCommand` 結尾新增 `Weather? Weather = null`（`[Required(ErrorMessage = "請選擇天氣")]`）、`Feel? Feel = null`、`IReadOnlyList<int>? EventTagIds = null`。
- Modify: `Controllers/DailyClosingController.cs`（`Close`、`BuildViewModelAsync`）、`Models/DailyClosingViewModels.cs`、`Views/DailyClosing/Index.cshtml`
- Test: `tests/ManTingEats.Tests/DailyClosingControllerTests.cs`

**Interfaces:**
- Consumes：`DayInfoStore.ApplyAsync`、`DayInfoStore.LoadAsync`、`HolidayCalendar.For`、`DayLabels`。
- `DailyClosingViewModel` 新增：
  - `IReadOnlyList<Holiday> Holidays`
  - `IReadOnlyList<EventTag> TagOptions`：啟用中的標籤，加上該日已記錄但已停用的標籤，依 SortOrder。
  - 表單預填：天氣、體感、已勾標籤。來源是 POST 失敗時送回的值，或該日 DayInfo（包含事先登記的活動，以及重新日結時上次的選擇）。
- `Close` 成功時，在同一次 `SaveChangesAsync` 內呼叫 `ApplyAsync(date, Weather, Feel, EventTagIds ?? [], CurrentEmployeeId)`。
- 重新日結的「需填原因」規則不變：只改天氣或活動不算補填外送，仍依現行規則判斷。
- 畫面：
  - 天氣、體感用單選按鈕群組（44px），活動用可複選的切換按鈕。
  - 節日以文字顯示在日結頁上方（例如「今天：西洋情人節」）。
  - 店長才顯示「管理標籤」連結，連到 `/Event?tab=tags`。
  - 「？說明」補上天氣必填、活動可複選、事先登記的活動會預先勾好。

- [ ] **Step 1：寫失敗測試**

```csharp
[Fact] public async Task Close_WithoutWeather_IsRejected()            // ModelState 有 Form.Weather「請選擇天氣」，未新增 DailyClosing
[Fact] public async Task Close_SavesWeatherFeelAndTagsToDayInfo()
[Fact] public async Task Index_PrefillsPreRegisteredTags()            // 事先 AddTags {1} → Index 的預填含 1
[Fact] public async Task Index_Reclose_PrefillsWeatherFromDayInfo()
[Fact] public async Task Index_TagOptions_IncludeInactiveTagRecordedThatDay()
[Fact] public async Task Close_Reclose_KeepsInactiveTagWhenResubmitted()
```

- 既有的 `Close_*` 測試補上 `Weather: Weather.Sunny`，否則會被必填擋下。

- [ ] **Step 2：執行測試確認失敗。** **Step 3：實作。** **Step 4：全部測試通過。**
- [ ] **Step 5：Commit** `feat(v45): 日結點選天氣、體感與活動`

---

### Task 5: 日結紀錄欄位、明細顯示與事後修改

**Files:**
- Modify: `Controllers/DailyClosingController.cs`（`History`、`Details`，新增 `EditDay`）
- Modify: `Models/DailyClosingViewModels.cs`
  - `DailyClosingHistoryRow` 加 `string DayText`。
  - 新增 `EditDayInfoViewModel`。
- Modify: `Models/Commands/DailyClosingCommands.cs`
  - 新增 `EditDayInfoCommand(DateTime BusinessDate, Weather? Weather, Feel? Feel, IReadOnlyList<int>? EventTagIds)`。修改時天氣**選填**，因為舊日結本來就沒填。
- Modify: `Views/DailyClosing/History.cshtml`（加一欄「天氣／節日／活動」）、`Views/DailyClosing/Details.cshtml`（顯示資訊與「修改天氣與活動」按鈕）
- Create: `Views/DailyClosing/EditDay.cshtml`
- Test: `tests/ManTingEats.Tests/DailyClosingControllerTests.cs`

**Interfaces:**
- `EditDay(DateTime date)` GET／`EditDay(EditDayInfoCommand command)` POST：
  - `[Authorize(Roles = AppRoles.Manager)]`。
  - 該日沒有任何日結時回 `NotFound()`。
  - 成功後呼叫 `ApplyAsync`，接著 `SaveChangesAsync`，提示「已更新 yyyy-MM-dd 的天氣與活動。」，導回 `Details`。
  - **不新增也不修改** `DailyClosing`。
- `Details` 的「？說明」補上：修改天氣與活動不必重新日結，也不影響金額。

- [ ] **Step 1：寫失敗測試**

```csharp
[Fact] public async Task History_RowHasDayText()                      // 有 DayInfo 與節日的日子，DayText 等於 DayLabels.Summary 的結果
[Fact] public async Task EditDay_UpdatesDayInfoWithoutTouchingClosing() // DailyClosings 筆數與金額不變
[Fact] public async Task EditDay_NoClosing_NotFound()
[Fact] public async Task EditDay_KeepsInactiveTag()
[Fact] public void EditDay_RequiresManagerRole()
```

- [ ] **Step 2～4：** 確認失敗 → 實作 → 全部測試通過。
- [ ] **Step 5：Commit** `feat(v45): 日結紀錄顯示與事後修改天氣活動`

---

### Task 6: 首頁提醒與上次參考

**Files:**
- Create: `Services/DayReminders.cs`
- Modify: `Controllers/HomeController.cs`、`Models/TodayOverviewViewModel.cs`、`Views/Home/Index.cshtml`
- Test: `tests/ManTingEats.Tests/HomeControllerTests.cs`

**Interfaces:**
- Produces：
  - `public sealed record ReminderItem(string Name, string? Reference);`
  - `public sealed record DayReminder(DateTime Date, string Label, IReadOnlyList<ReminderItem> Items);`：Label 為「今天」或「明天」。
  - `public static class DayReminders`
    - `Task<IReadOnlyList<DayReminder>> BuildAsync(AppDbContext db, DateTime today)`
    - `string? CalendarWarning(DateTime today)`
  - `TodayOverviewViewModel` 新增 `IReadOnlyList<DayReminder> Reminders`、`string? CalendarWarning`。
- 規則：
  - Items 依序為該日節日（`HolidayCalendar.For`），再來是該日登記的活動標籤（依 SortOrder）。沒有 Items 的日子不列。
  - **上次參考**的營收用該日最後一次日結的 `TotalSales`，格式 `$12,300`（`N0`）。
    - 國定假日、不放假節日（尾牙季除外）：往前 300～400 天內找同名節日、且有日結的日子，顯示「去年 $12,300」。
    - 連假、補班日、尾牙季：不顯示。
    - 活動標籤：找該日之前最近一次有這個標籤、且有日結的日子，顯示「上次 11/16 營收 $9,800」。
    - 找不到就是 `null`。
  - `CalendarWarning`：
    - 今年沒有資料檔時：「尚無 {今年} 年政府日曆，放假日不會自動標示」。
    - 否則若今天是 12 月、且明年沒有資料檔：「尚無 {明年} 年政府日曆，請在年底前更新」。
    - 其他情況回 `null`。
- 畫面：
  - 今日概況上方顯示提醒，例如「今天：🎪附近活動或廟會 · 上次 11/16 營收 $9,800」，旁邊有「登記活動」按鈕連到 `/Event`。
  - 沒有提醒時只顯示按鈕。
  - `CalendarWarning` 用 `alert-warning` 顯示。
  - 「？說明」補上提醒的來源與上次參考的算法。

- [ ] **Step 1：寫失敗測試**

```csharp
[Fact] public async Task Reminders_TodayTagWithLastReference()        // 今天登記標籤 1；前次 30 天前有標籤 1 且日結 TotalSales 9800 → "上次 MM/dd 營收 $9,800"
[Fact] public async Task Reminders_UsesLatestClosingWhenReclosed()    // 同日兩次日結，取 Id 大者
[Fact] public async Task Reminders_FestivalLastYearReference()        // 以固定日期呼叫 BuildAsync(new DateTime(2027,2,13))：明天 2/14 西洋情人節；2026-02-14 有日結 → "去年 $…"
[Fact] public async Task Reminders_NoReferenceForLongWeekendAndWeiya()
[Fact] public async Task Reminders_NothingToShow_EmptyList()
[Theory] public void CalendarWarning_Cases(...)                       // 2030-03-01 → 今年缺；2027-12-05 → 明年缺（2028）；2026-12-05 → null（2027 有資料）
```

- [ ] **Step 2～4：** 確認失敗 → 實作 → 全部測試通過。
- [ ] **Step 5：Commit** `feat(v45): 首頁節日活動提醒與上次參考`

---

### Task 7: 營收報表「天氣、節日與活動」比較

**Files:**
- Create: `Services/ImpactAnalysis.cs`
- Modify: `Controllers/ReportController.cs`、`Models/ReportViewModel.cs`、`Views/Report/Index.cshtml`
- Test: `tests/ManTingEats.Tests/ImpactAnalysisTests.cs`、`tests/ManTingEats.Tests/ReportControllerTests.cs`

**Interfaces:**
- Produces：
  - `public sealed record DayFacts(DateTime Date, decimal Revenue, Weather? Weather, Feel? Feel, IReadOnlyList<Holiday> Holidays, IReadOnlyList<string> TagNames);`
  - `public sealed record ImpactRow(string Condition, int Days, decimal Average, int? DiffPercent, bool SmallSample);`
  - `public static class ImpactAnalysis`
    - `IReadOnlyList<ImpactRow> Compute(IReadOnlyList<DayFacts> days, IReadOnlyList<string> tagOrder)`
    - `decimal? OverallAverage(IReadOnlyList<DayFacts> days)`：沒有資料時回 `null`。
  - `ReportViewModel` 新增 `IReadOnlyList<ImpactRow> ImpactRows`、`decimal? ImpactOverallAverage`。
- 規則（spec 第 8 節）：
  - `days` 只包含區間內有日結的營業日，Revenue 取該日最後一次日結的 `TotalSales`。
  - 條件順序：
    1. 天氣（enum 順序，Condition 用 `DayLabels.Text`）
    2. 體感
    3. 「國定假日」（所有 NationalHoliday 合一列）
    4. 「連假」（不帶天數）
    5. 「補班日」
    6. 不放假節日（依 `HolidayCalendar.FestivalOrder`）
    7. 活動標籤（依 `tagOrder`）
  - 只列 Days > 0 的條件。
  - 同一天在同一條件只算一次，例如一天有兩個國定假日名稱，「國定假日」只算 1 天。
  - `DiffPercent = round((Average − overall) / overall × 100)`，四捨五入到整數、遠離零；overall 為 0 時是 `null`。
  - `SmallSample = Days < 3`。
- 畫面：
  - 新增卡片「天氣、節日與活動」，表格欄位：條件、天數、平均營收、和整體平均比（顯示 `+5%`／`−22%`／`0%`）。
  - 樣本少的列加小字「樣本少，僅供參考」。
  - 表頭說明整體平均金額。
  - 沒有日結時顯示「此區間沒有日結資料」。
  - 「？說明」補上：只算有日結的日子、營收含外送、沒填天氣的日子不列入天氣比較。

- [ ] **Step 1：寫失敗測試**

```csharp
[Fact] public void Compute_AveragesAndDiffPercent()                   // 晴 3 天各 100、雨 1 天 50 → overall 87.5；晴 avg 100、+14%；雨 50、−43%、SmallSample
[Fact] public void Compute_DayWithoutWeather_OnlyInOverallAndOtherConditions()
[Fact] public void Compute_NationalHolidaysMergedOneRowCountedOncePerDay()
[Fact] public void Compute_OrderFollowsSpec()
[Fact] public void Compute_Empty_ReturnsEmptyAndOverallNull()
[Fact] public async Task Report_ImpactUsesLatestClosingTotalSalesInRange() // 兩次日結取 Id 大者；含外送；區間外不算
```

- [ ] **Step 2～4：** 確認失敗 → 實作 → 全部測試通過。
- [ ] **Step 5：Commit** `feat(v45): 營收報表天氣節日活動比較`

---

### Task 8: 文件與收尾

**Files:**
- Modify: `.github/MEMORY.md`
  - 「目前進度」與最上方加一筆 v45 紀錄（DEVELOPMENT 7.3 格式）。
  - 順手把 v43.4 那筆的「本機瀏覽器實測待做」改成「本機實測通過」（使用者 2026-12-08 已實測）。
- Modify: `docs/prd/v45.md`：狀態改為「已定案」，並註記實作時的調整，例如尾牙季不顯示上次參考。
- Modify: `docs/operations.md` 或 `.github/DEVELOPMENT.md`：加一條每年 12 月更新隔年政府日曆的維運待辦，指向 `scripts/dev-data/convert-gov-calendar.md`。

- [ ] **Step 1：更新上述文件。**
- [ ] **Step 2：全部測試** `dotnet test tests/ManTingEats.Tests`，全數通過。
- [ ] **Step 3：Commit** `docs(v45): MEMORY、PRD 定案與年度日曆維運`
