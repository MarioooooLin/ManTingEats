# 正式環境維運手冊

> 適用：Vultr 東京 VPS（Ubuntu LTS）＋ Docker Compose（`docker-compose.prod.yml`：web／db／caddy）。
> 程式位於主機的 `/opt/mantingeats`。**本 repo 為公開，主機 IP、網域、密碼一律不寫在這裡**（IP 見 Vultr 後台，密碼見主機上的 `.env`）。
> 營業時間 17:00–02:00；所有維護動作請挑**打烊時段（02:00 之後～17:00 之前）**。

連線到主機（Windows PowerShell 或 Mac 終端機）：

```sh
ssh root@主機IP
```

以下指令都在主機上執行，結束後輸入 `exit` 離開。

---

## 一、自動運作中的項目（不需手動，但要知道）

| 項目 | 運作方式 |
|---|---|
| 資料庫備份 | 每天 **08:00** 由 crontab 執行 `scripts/backup-db.sh`，檔案為 gzip 壓縮的 `backups/*.sql.gz`（權限 600，只有 root 可讀），保留 7 天，紀錄寫入 `backups/backup.log`。**備份含客人 IP**：資料庫內手機點單的 IP 保留 7 天，備份再保留 7 天，所以 IP 最久約 14 天後才從備份消失；不要延長備份保留期限或把備份複製到別處長期保存（異地備份也要同樣 7 天輪替） |
| 整台主機備份 | Vultr 自動備份（Auto Backups）；快照同樣含資料庫內 7 天內的 IP，保留期限依 Vultr 設定 |
| HTTPS 憑證 | Caddy 於到期前自動續約 |
| 服務自動重啟 | 三個服務皆為 `restart: unless-stopped`，程式當掉或主機重開機後自動恢復；web 會等 db 健康檢查通過才啟動 |
| SSH 防護 | 只允許金鑰登入；fail2ban 於 10 分鐘內失敗 5 次即封鎖該 IP 1 小時（`fail2ban-client status sshd` 查看） |
| 容器日誌上限 | `docker-compose.prod.yml` 為 web、db、caddy 設定每個容器日誌最多 5 個檔、每檔 10MB，自動輪替（v44.4；compose 的設定優先於 daemon.json，部署後 `up -d` 重建容器才生效）。主機另有 `/etc/docker/daemon.json` 預設最多 3 個檔、每檔 10MB（2026-10-10 設定；只對設定後建立的容器生效，還原＝刪除該檔後 `systemctl restart docker`） |
| 網站日誌不含客人 IP | 正式環境不記錄 SQL 指令（`appsettings.json` 的 `Microsoft.EntityFrameworkCore.Database.Command` 為 Warning），程式日誌只記封鎖雜湊前 8 碼；客人 IP 主要只在資料庫 `MobileOrders.IpAddress`（7 天後清除）。殘留例外：資料庫查詢失敗時 EF 的 Error 日誌、Caddy 轉發失敗（例如部署期間 502）的錯誤日誌可能含 IP，量很少，受上方日誌上限限制，容器重建時一併清除。不要為了除錯在正式環境把這個等級調回 Information |

---

## 二、每週檢查（約 5 分鐘）

```sh
cd /opt/mantingeats && docker compose -f docker-compose.prod.yml ps && ls -lht backups/*.sql.gz | head -3 && df -h / && free -h
```

| # | 看什麼 | ✅ 正常 | ⚠️ 異常時 |
|---|---|---|---|
| 1 | 服務狀態（`STATUS` 欄） | web、db、caddy 都是 `Up`，db 為 `(healthy)` | 缺少某個服務、`Restarting`／`Exited`／`(unhealthy)` → 見「五、出問題時」 |
| 2 | 備份檔 | 最新一筆是今天（或最近一天）08:00，大小不是 0 | 最新一筆是好幾天前或大小為 0 → 查看 `tail -20 backups/backup.log` |
| 3 | 硬碟（`Use%`） | 低於 80% | 執行 `docker image prune -f` 清除舊映像檔 |
| 4 | 記憶體（`available`） | 還有數百 MB；`free` 很少是正常的（被拿去當快取） | `available` 低於 100Mi 或 Swap 使用超過 1Gi → 回報檢查 |

---

## 三、每月維護（打烊時段）

1. **系統安全更新**

   ```sh
   apt update && apt upgrade -y && [ -f /var/run/reboot-required ] && echo "需要重開機" || echo "不用重開機"
   ```

   顯示「需要重開機」時執行 `reboot`，約 1 分鐘後網站自動恢復，再做一次「二、每週檢查」確認。

2. **清除舊 Docker 映像檔與建置快取**（每次更新程式都會留下舊版與建置快取，建置快取約每次部署增加數百 MB）

   ```sh
   docker image prune -f && docker builder prune -f --filter until=72h && docker system df
   ```

3. **查看 Vultr 帳單**：確認信用卡扣款正常（促銷額度 2026-11-06 到期後開始實際扣款，約 $12／月）。

---

## 四、更新程式

1. 挑打烊時段。
2. 先手動備份：

   ```sh
   cd /opt/mantingeats && sh scripts/backup-db.sh
   ```

   **v43.3 部署前**：先在正式資料庫跑 `scripts/check-duplicate-daily-numbers.sql`。若有結果列，Migration 會自動把每組中 Id 較大的訂單改號（改成該營業日最大單號之後的新號碼，Id 最小的一張保留原號）；請把查詢輸出存下來作為改號紀錄，然後照常部署。

3. 拉取新版並重建（約中斷 10～60 秒；資料存在 Docker volume，不受影響；資料庫 Migration 啟動時自動套用）：

   ```sh
   git pull && docker compose -f docker-compose.prod.yml build --pull web && docker compose -f docker-compose.prod.yml up -d
   ```

   `build --pull`：建置網站映像前重新下載基底映像（`aspnet:10.0`、`sdk:10.0`）的最新修補版；只用 `up -d --build` 會沿用主機上已下載的舊基底映像，拿不到安全修補。資料庫與 Caddy 映像不在此更新，避免一起變動。

   有店員看得到的變動（畫面、流程、按鈕）：部署前更新 `Views/Shared/_WhatsNew.cshtml` 的版本鍵 `WhatsNewVersion` 和內容，每台 iPad 才會再跳一次改版通知（只寫店員需要知道的變化）。

4. 確認：`docker compose -f docker-compose.prod.yml ps` 三個服務都是 `Up`，再用瀏覽器登入看看。

   **v43.3 部署後**：抽查營業日回填是否正確：

   ```sql
   SELECT BusinessDate, MIN(CreatedAt), MAX(CreatedAt), COUNT(*) FROM Orders GROUP BY BusinessDate ORDER BY BusinessDate DESC LIMIT 7;
   ```

   每個營業日的 CreatedAt（UTC）範圍應落在「前一天 22:00 到當天 21:59」（即台北時間 06:00～隔天 05:59），超出範圍表示回填有誤。

   **金鑰 volume 必須保留**：DataProtection 金鑰存在 `/app/keys` volume，部署、重建容器時不可刪除。遺失的後果：所有人被登出；v44 手機點餐的 QR 無法顯示（只要在「手機點餐」頁按「換金鑰」並重印即可）。

   **v43.3 Migration 中途失敗**：MySQL 的 DDL 會自動提交，Migration 的 Up 不是原子操作；若中途失敗，容器重啟會一直卡在「Duplicate column」。處理：還原部署前的備份；或手動執行 `ALTER TABLE Orders DROP COLUMN BusinessDate, DROP COLUMN Version;`（若唯一索引已建立，先 `DROP INDEX` 該索引），再重啟網站。

---

## 五、出問題時

### 網站打不開

```sh
cd /opt/mantingeats && docker compose -f docker-compose.prod.yml ps
docker compose -f docker-compose.prod.yml logs web --tail 50
```

常見處理：`docker compose -f docker-compose.prod.yml restart web`。仍無法恢復時，把上面兩個指令的輸出交給開發者判斷（輸出不含密碼）。

### 需要從備份還原正式資料庫

> ⚠️ 會**覆蓋**目前正式資料庫的內容，執行前務必確認要還原到哪一份備份。尚未在正式環境實際執行過，先完成「六、還原演練」。

```sh
cd /opt/mantingeats
sh scripts/backup-db.sh                       # 先備份目前狀態，還原錯了還能回來
ls -lht backups/*.sql.gz | head               # 選定要還原的備份檔
docker compose -f docker-compose.prod.yml stop web
gunzip -c backups/要還原的檔名.sql.gz | docker compose -f docker-compose.prod.yml exec -T db sh -c 'MYSQL_PWD="$MYSQL_ROOT_PASSWORD" exec mysql -uroot ManTingEatsDb'
docker compose -f docker-compose.prod.yml start web
```

備份檔由 `mysqldump` 產生，內含 `DROP TABLE IF EXISTS`，匯入時會整批取代各資料表。密碼取自 db 容器內的環境變數（單引號內在容器裡才展開），不需載入 `.env`，也不會出現在主機的指令列。2026-12 以前的舊備份是未壓縮的 `.sql`，還原時把 `gunzip -c 檔名.sql.gz` 換成 `cat 檔名.sql`。

### 整台主機壞掉

到 Vultr 後台 → 主機 → **Backups**，選一份自動備份還原整台主機。還原後資料會回到那份快照的時間點，之後的訂單需人工補登。

---

## 六、還原演練（建議每季一次）

在主機上另開臨時 MySQL 還原最新備份，與正式資料庫比對各資料表筆數。**不碰正式資料庫、資料不離開主機、只比對筆數不顯示內容。** 臨時 MySQL 會多用記憶體，請在打烊時段做。

```sh
# ① 先做一份最新備份
cd /opt/mantingeats && sh scripts/backup-db.sh && LATEST=$(ls -t backups/*.sql.gz | head -1) && ls -lh "$LATEST"

# ② 開臨時 MySQL，等待就緒（約 10～30 秒）
docker run -d --name restore-test -e MYSQL_ROOT_PASSWORD=restoretest -e MYSQL_DATABASE=ManTingEatsDb mysql:8.0 && until docker logs restore-test 2>&1 | grep -q "ready for connections.*port: 3306"; do sleep 2; done && echo "臨時 MySQL 已就緒"

# ③ 還原備份
gunzip -c "$LATEST" | docker exec -i restore-test mysql -uroot -prestoretest ManTingEatsDb && echo "還原完成"

# ④ 比對筆數（左：正式，右：還原）
Q="SELECT 'Orders',COUNT(*) FROM Orders UNION ALL SELECT 'OrderItems',COUNT(*) FROM OrderItems UNION ALL SELECT 'OrderItemAddOns',COUNT(*) FROM OrderItemAddOns UNION ALL SELECT 'MenuItems',COUNT(*) FROM MenuItems UNION ALL SELECT 'AddOns',COUNT(*) FROM AddOns UNION ALL SELECT 'Employees',COUNT(*) FROM Employees UNION ALL SELECT 'Reservations',COUNT(*) FROM Reservations UNION ALL SELECT 'Expenses',COUNT(*) FROM Expenses UNION ALL SELECT 'Migrations',COUNT(*) FROM __EFMigrationsHistory"
docker compose -f docker-compose.prod.yml exec -T -e Q="$Q" db sh -c 'MYSQL_PWD="$MYSQL_ROOT_PASSWORD" exec mysql -uroot ManTingEatsDb -N -e "$Q"' 2>/dev/null > /tmp/a.txt
docker exec restore-test mysql -uroot -prestoretest ManTingEatsDb -N -e "$Q" 2>/dev/null > /tmp/b.txt
paste /tmp/a.txt /tmp/b.txt && diff -q /tmp/a.txt /tmp/b.txt && echo "✅ 一致"

# ⑤ 收拾
docker rm -fv restore-test && rm -f /tmp/a.txt /tmp/b.txt
```

每列左右筆數相同並顯示「✅ 一致」即通過。演練期間若有人使用系統，筆數差幾筆屬正常。

---

## 七、一次性待辦

- [ ] 第一次還原演練（見「六」）
- [ ] 網站斷線通知：設定免費監測服務（例如 UptimeRobot），每 5 分鐘檢查網站，連不上時寄信通知
- [x] SSH 改為只允許金鑰登入＋fail2ban（2026-10-10）：設定在 `/etc/ssh/sshd_config.d/00-hardening.conf`，原設定備份於 `/etc/ssh.bak-20261010`；還原＝刪除該檔後 `systemctl reload ssh`。新電腦要連線需先把公鑰加入 `/root/.ssh/authorized_keys`（可從 Vultr 網頁主控台操作）
- [ ] Vultr 帳號開啟雙因素認證（Cloudflare 帳號同樣要開）
- [ ] 異地備份：每日備份檔另存一份到 Vultr 以外的地方
- [ ] 每年 12 月底前更新隔年政府日曆（`Data/Holidays/{year}.json`），步驟見 `scripts/dev-data/convert-gov-calendar.md`；12/1 起若未更新首頁會提醒
- [ ] 隱私權政策聯絡電話、信箱（`Views/Home/Privacy.cshtml` 頂端常數）

### 手機點餐上線檢查清單（v44.3 完成，待上線）

照順序做；每項完成後打勾。

- [ ] **0. 先確認版本都已部署**：v44.1、v44.2、v44.3 與 v46 皆已依「四、更新程式」部署到正式主機（`docker compose -f docker-compose.prod.yml ps` 三個服務 `Up`）。確認方法：
  - 查資料庫 Migration，最新兩筆應是 `20261209024210_AddOrderItemPrintedSnapshot` 與 `20261208083303_AddMobileOrdering`：

    ```sh
    cd /opt/mantingeats && docker compose -f docker-compose.prod.yml exec -T db sh -c 'MYSQL_PWD="$MYSQL_ROOT_PASSWORD" exec mysql -uroot ManTingEatsDb -e "SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId DESC LIMIT 2"'
    ```

  - 或用店長帳號登入，看右上角帳號選單有「手機點餐」頁、訂單明細有「修改」按鈕。
- [ ] **1. Cloudflare 改橘雲**（獨立一次維運：白天準備、**打烊後切換**，出錯時 iPad 會連不上網站，不可在營業中做）。Caddy 的 Cloudflare 真實 IP 設定已先部署，只信任來自 Cloudflare 的連線標頭，改橘雲前後都能運作。
  1. **主機憑證沿用 Let's Encrypt**：Let's Encrypt 是公開信任的憑證，Cloudflare 的 Full (strict) 可直接接受，`Caddyfile` 與 `docker-compose.prod.yml` 都不用改。
  2. **打烊後切換**（照順序）：
     1. Cloudflare → SSL/TLS → Overview，加密模式設 **Full (strict)**。**不可設 Flexible**：Flexible 會讓 Cloudflare 用 HTTP 連主機，Caddy 又把 HTTP 轉回 HTTPS，瀏覽器會無限重新導向（「重新導向次數過多」），iPad 收銀系統等於斷線。灰雲時此設定不生效，所以先設。
     2. Cloudflare → SSL/TLS → Edge Certificates：**Always Use HTTPS 關閉**（Caddy 已自行把 HTTP 導向 HTTPS；由 Cloudflare 導向可能妨礙 Let's Encrypt 續約驗證）；**Minimum TLS Version 設 1.2**。
     3. Cloudflare → DNS，把網站網域那一筆從灰雲（DNS only）改成橘雲（Proxied）。
  3. **切換後驗證**（任一項失敗就照下方還原；全部通過才做第 4 步）：
     - 電腦瀏覽器開網站：網址列有鎖頭、可登入；檢視憑證，簽發者變成 Cloudflare 使用的上游 CA（不再是主機的 Let's Encrypt 憑證），表示已經過 Cloudflare。
     - iPad：登入 → 點一張內用單 → 出單（PassPRNT 印完會回到網站）→ 結帳，全部正常。測完把這張單作廢（照步驟 8 的作廢方式），避免混進營收。
     - 主機上 `docker compose -f docker-compose.prod.yml logs --tail=50 caddy` 沒有錯誤。
     - 真實 IP 要等有金鑰後在步驟 4 確認。
  4. **收 Vultr 防火牆**（驗證通過後才做）：Vultr 後台 → Network → Firewall，80、443 只允許 Cloudflare IP 範圍（官方範圍頁面 <https://www.cloudflare.com/ips/>，IPv4、IPv6 全部加入），**SSH 22 不動**；套用到這台主機。完成後在自己電腦執行 `curl -k --max-time 5 https://主機IP`，應該逾時（直接連主機被擋，只有經過 Cloudflare 的連線進得來）。Cloudflare 範圍變動時，防火牆與 `Caddyfile` 的 `trusted_proxies` 要一起更新。
  5. **`/m` 頻率限制先建好**：Cloudflare → Security → WAF → Rate limiting rules，建 **1 條**（免費方案只能 1 條；計算期間與封鎖時間依後台可選的值，免費方案目前為 10 秒）：
     - 條件（Expression）：`(http.request.uri.path eq "/m" or starts_with(http.request.uri.path, "/m/"))`。不要寫成「開頭是 `/m`」，會連帶算到其他以 m 開頭的路徑。
     - 依 IP 計算，動作 Block。
     - 門檻**不可低於正常使用量**：狀態頁每 5 秒輪詢一次 State，一支手機每分鐘約 12 次（每 10 秒約 2 次），加上點餐頁載入、送出、轉到狀態頁、加點各幾次；而店內 Wi-Fi 與電信業者常讓多支手機共用同一個對外 IP，20 位客人同時開狀態頁就是每 10 秒約 40 次。**建議起始門檻：每 10 秒 100 次**（約 50 支手機同時開狀態頁的量）。程式本身另有每 IP 10 分鐘 5 張的送單限制，這條規則只是擋大量灌請求。
     - 觀察：上線第一週每天到 Cloudflare → Security → Events 篩選這條規則，看有沒有被擋的請求。若被擋的是店內 Wi-Fi 的 IP 或正常客人（同時段 iPad 佇列有正常點單），把門檻調高；若一直沒被觸發也不用調低。
  6. **切換後觀察 Let's Encrypt 自動續約**：憑證 90 天，約到期前 30 天 Caddy 會自動續約，此後續約驗證要經過 Cloudflare。到時用 `docker compose -f docker-compose.prod.yml logs caddy` 確認續約成功；續約失敗、憑證過期時 Cloudflare 會回 526 錯誤，整個網站打不開。
  7. **還原方式**：先把 Vultr 防火牆的 80／443 恢復為對所有來源開放；再到 Cloudflare → DNS 改回灰雲（DNS only）。SSL 模式、Edge Certificates 設定與頻率限制規則在灰雲時不生效，可以保留。
  8. **之後另一次維運（選做，不是上線前必做）：改用 Cloudflare Origin Certificate**：
     - Cloudflare 後台 → SSL/TLS → Origin Server → Create Certificate（主機名含網站網域），下載憑證與私鑰，**只放在主機上**（例如 `/opt/mantingeats/certs/`，權限 600），不可放進 repo、不可貼到聊天或文件。
     - 需改程式：`Caddyfile` 的 `tls {$ACME_EMAIL}` 改為讀憑證與私鑰檔、`docker-compose.prod.yml` 的 caddy 加掛憑證資料夾（唯讀），由開發者改好後照「四、更新程式」部署並重建 caddy。Origin Certificate 只有 Cloudflare 信任、瀏覽器不信任，所以只能在橘雲時使用。
     - 之後若改回灰雲，`Caddyfile` 的 `tls` 要改回 `tls {$ACME_EMAIL}`（Let's Encrypt）並重建 caddy，否則瀏覽器會顯示憑證錯誤。
- [ ] **2. 店長產生金鑰**：店長帳號登入 → 右上角帳號選單 →「手機點餐」→ 按「產生金鑰」（產生後仍在同一頁，可直接列印 QR 與開始受理）。沒有金鑰前手機點餐不會受理，所以要在下一步送測試單之前先做。
- [ ] **3. 按「開始受理」**：在「手機點餐」頁按「開始受理」（到隔天 06:00 自動停止），測試單才送得出去。測試期間 QR 還沒貼出去，不會有客人掃到；若想在正式開放客人前先擋住，測完按「停止受理」，開店前再按「開始受理」。
- [ ] **4. 確認記錄的是真實 IP**（否則 IP 頻率限制與封鎖會變成全店共用一個 IP）：
  1. 用手機**關掉 Wi-Fi、改用行動網路**（才看得出真實 IP；店內 Wi-Fi 另在步驟 7 測），掃「手機點餐」頁的 QR 送一張測試點單。
  2. 在主機查剛送出的那張：

     ```sh
     cd /opt/mantingeats && docker compose -f docker-compose.prod.yml exec -T db sh -c 'MYSQL_PWD="$MYSQL_ROOT_PASSWORD" exec mysql -uroot ManTingEatsDb -e "SELECT Id, SubmittedAt, IpAddress FROM MobileOrders ORDER BY Id DESC LIMIT 3"'
     ```

  3. 正確：`IpAddress` 是該手機行動網路的對外 IP（可到 whatismyip 之類網站對照）。IPv4 存完整位址；IPv6 只存前 64 位元並加 `/64`，例如 `2001:db8:1234:5678::/64`（所以和網站顯示的完整 IPv6 不會一樣，前四段相同即可）。錯誤：看到 `172.` 或 `10.` 開頭（Docker 內部位址）或 Cloudflare 節點位址，表示沒取到真實 IP，先不要上線，交給開發者處理。
  4. 網站日誌不記 IP，以資料庫 `MobileOrders.IpAddress` 為準。
- [ ] **5. 執行 `/security-review`**：請開發者對這次 v44 全部程式做完整安全審查，有問題修完再上線。
- [ ] **6. 列印 QR**：在「手機點餐」頁按「列印 QR」，每桌一張、櫃台一張（同一張 QR，不分桌）。QR 旁已印「手機點餐，送出後店員確認才成立」。
- [ ] **7. 店內實測**：在店內 Wi-Fi 與行動網路各測一次，iPhone Safari、Android Chrome 各一支：掃 QR → 點餐送出 → iPad 佇列出現（開啟提示音）→ 確認並出單 → 手機顯示單號；另測加點、取消。同一網路 10 分鐘內第 6 張起會出現「送出太頻繁」，這是頻率限制正常運作，不是錯誤（換網路或等 10 分鐘再測）。
- [ ] **8. 測完清掉測試點單**：
  - 還在 iPad 佇列的：直接按「刪除」，**不要勾選「刪除時一併封鎖這支手機」**（預設不勾；勾了會把自己的測試手機封鎖到隔天 06:00）。不小心封鎖了，到「手機點餐」頁的封鎖名單按「解除」。
  - 已確認但尚未出單的：在訂單頁按「取消訂單」（v44.3 起可用）。
  - 已確認並出單的：點單號進入該訂單頁，到頁面下方「作廢訂單」，填作廢原因後作廢，避免混進營收。
- [ ] **9. 正式開放**：每天開店時在「手機點餐」頁按「開始受理」（到隔天 06:00 自動停止）；若前面測完已按過「停止受理」，這時再按一次。

**上線後狀況處理**

| 狀況 | 做法 |
|---|---|
| 太忙、要打烊，或出了問題想先停 | 「手機點餐」頁按「停止受理」，顧客會看到「目前不受理手機點餐，請到櫃台點餐」；之後可再按「開始受理」 |
| 有人惡作劇 | iPad 佇列先勾「刪除時一併封鎖這支手機」（預設不勾，到隔天 06:00）再按「刪除」；必要時另勾「刪除時一併封鎖 IP」（1 小時，同一基地台的其他客人可能一起被擋） |
| 封鎖錯了、客人說無法點餐 | 「手機點餐」頁的**封鎖名單**按「解除」；封鎖到期也會自動消失 |
| QR 外流、一直被惡作劇 | 「手機點餐」頁按「更換金鑰並顯示 QR」，舊 QR 立即失效，**店內所有 QR 重印**更換 |

## 八、重要日期與帳號

| 項目 | 說明 |
|---|---|
| Vultr 促銷額度 | **2026-11-06 到期**，之後由綁定的信用卡扣款；信用卡過期或換卡時記得到 Vultr 更新 |
| 網域（Cloudflare） | 每年續約，確認 Cloudflare 已開啟自動續約 |
| HTTPS 憑證 | Caddy 自動續約，不需處理；切橘雲後要確認續約成功（見「手機點餐上線檢查清單」第 1 步） |
