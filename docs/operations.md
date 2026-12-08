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
| 資料庫備份 | 每天 **08:00** 由 crontab 執行 `scripts/backup-db.sh`，檔案為 gzip 壓縮的 `backups/*.sql.gz`（權限 600，只有 root 可讀），保留 7 天，紀錄寫入 `backups/backup.log` |
| 整台主機備份 | Vultr 自動備份（Auto Backups） |
| HTTPS 憑證 | Caddy 於到期前自動續約 |
| 服務自動重啟 | 三個服務皆為 `restart: unless-stopped`，程式當掉或主機重開機後自動恢復；web 會等 db 健康檢查通過才啟動 |
| SSH 防護 | 只允許金鑰登入；fail2ban 於 10 分鐘內失敗 5 次即封鎖該 IP 1 小時（`fail2ban-client status sshd` 查看） |
| 容器日誌上限 | `/etc/docker/daemon.json` 設定每個容器日誌最多 3 個檔、每檔 10MB，自動輪替，不會塞滿硬碟（2026-10-10 設定；只對設定後建立的容器生效，還原＝刪除該檔後 `systemctl restart docker`） |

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

### 手機點餐上線檢查清單（草稿，v44.3 完成）

- [ ] 部署 v44.1～v44.3
- [ ] Cloudflare 改橘雲，並確認日誌為真實 IP（否則 IP 限制與封鎖會變全店共用）
- [ ] 執行 `/security-review`
- [ ] 本機與店內實測：iPhone Safari、Android Chrome、兩台 iPad 同時確認
- [ ] 店長在「手機點餐」頁產生金鑰
- [ ] 列印 QR（每桌一張＋櫃台一張）

## 八、重要日期與帳號

| 項目 | 說明 |
|---|---|
| Vultr 促銷額度 | **2026-11-06 到期**，之後由綁定的信用卡扣款；信用卡過期或換卡時記得到 Vultr 更新 |
| 網域（Cloudflare） | 每年續約，確認 Cloudflare 已開啟自動續約 |
| HTTPS 憑證 | Caddy 自動續約，不需處理 |
