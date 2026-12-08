# 政府辦公日曆轉檔步驟

每年 12 月底前（政府約 6 月公布隔年日曆）更新隔年的 `Data/Holidays/<年>.json` 並部署。
資料檔以內嵌資源方式編進組件（`ManTingEats.csproj` 的 `EmbeddedResource`），新增檔案不需改程式。

## 1. 下載 CSV

來源：政府資料開放平臺「中華民國政府行政機關辦公日曆表」<https://data.gov.tw/dataset/14718>（人事行政總處發布）。
在頁面找到該年度（民國年）的「標準 CSV」（不是 Google 行事曆專用版）下載。2026、2027 年使用的檔案：

- 2026：`https://www.dgpa.gov.tw/FileConversion?filename=dgpa/files/202506/a52331bd-a189-466b-b0f0-cae3062bbf74.csv&nfix=&name=115年中華民國政府行政機關辦公日曆表.csv`
- 2027：`https://www.dgpa.gov.tw/FileConversion?filename=dgpa/files/202607/f538b1ff-ba60-4c63-9477-10db8e6612d1.csv&nfix=&name=116年中華民國政府行政機關辦公日曆表_utf8bom.csv`

CSV 為 UTF-8（含 BOM），欄位：`西元日期,星期,是否放假,備註`；`是否放假` 2 = 放假、0 = 上班。
若下載到的是 Big5，先轉成 UTF-8。

## 2. 轉成 JSON

JSON 只存「例外日」，其餘日子由程式依週末判斷：

- 平日放假（含彈性放假、補假）：`isHoliday: true`
- 週末補班：`isHoliday: false`
- 落在週末但有節日名稱的放假日：`isHoliday: true`，保留名稱

在 Git Bash 執行（需 Node.js；Windows PowerShell 5.1 的重新導向會破壞 UTF-8）：

```sh
node -e '
const fs = require("fs");
const [src, dst] = process.argv.slice(1);
const lines = fs.readFileSync(src, "utf8").replace(/^\uFEFF/, "").split(/\r?\n/).slice(1).filter(l => l);
const out = [];
for (const l of lines) {
  const [ymd, , flag, name = ""] = l.split(",");
  const date = `${ymd.slice(0,4)}-${ymd.slice(4,6)}-${ymd.slice(6,8)}`;
  const dow = new Date(date + "T00:00:00Z").getUTCDay();
  const weekend = dow === 0 || dow === 6;
  const hol = flag === "2";
  if ((hol && !weekend) || (!hol && weekend) || (hol && name.trim()))
    out.push({ date, name: name.trim() || null, isHoliday: hol });
}
fs.writeFileSync(dst, "[\n" + out.map(o => JSON.stringify(o)).join(",\n") + "\n]\n");
' 下載的.csv Data/Holidays/2028.json
```

## 3. 驗證

- 開 JSON 抽查：元旦、春節、國慶日等有名稱；補班日為週六／日且 `isHoliday: false`。
- `dotnet test tests/ManTingEats.Tests --filter HolidayCalendarTests`
