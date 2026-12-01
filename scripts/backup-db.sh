#!/bin/sh
# 備份 ManTingEats 正式環境資料庫，建議透過 VPS 上的 crontab 排程執行（例如每日凌晨）
set -e

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
PROJECT_DIR="$(cd "$SCRIPT_DIR/.." && pwd)"
BACKUP_DIR="$PROJECT_DIR/backups"
TIMESTAMP=$(date +%Y%m%d_%H%M%S)
SQL_FILE="$BACKUP_DIR/mantingeats_${TIMESTAMP}.sql"

# 備份含顧客訂位等個人資料，新建的目錄與檔案只允許擁有者讀寫（目錄 700、檔案 600）
umask 077
mkdir -p "$BACKUP_DIR"

# 匯出失敗時刪除不完整的備份，避免日後誤用
trap 'rm -f "$SQL_FILE"' EXIT

# 不在主機讀取 .env、也不把密碼放進指令列：單引號內的變數在 db 容器內才展開，主機 ps 只看得到變數名稱。
# 改用應用程式帳號 mantingeats_app 而非 root：它只擁有 ManTingEatsDb 的權限，已足夠 mysqldump；
# 缺少的全域 PROCESS 權限只用於匯出 tablespace，以 --no-tablespaces 略過（本專案未使用）。
# --single-transaction 以 InnoDB 一致性快照匯出，不鎖表，營業時間執行也不會卡住點餐。
docker compose -f "$PROJECT_DIR/docker-compose.prod.yml" exec -T db \
  sh -c 'MYSQL_PWD="$MYSQL_PASSWORD" exec mysqldump -u "$MYSQL_USER" --single-transaction --no-tablespaces "$MYSQL_DATABASE"' \
  > "$SQL_FILE"
# 匯出已完整，之後即使壓縮失敗也保留未壓縮的 .sql，不能刪掉唯一的備份
trap - EXIT

# 壓縮後檔名為 .sql.gz，gzip 會保留 600 權限
gzip "$SQL_FILE"

# 僅保留最近 7 天的備份（含改為壓縮前留下的 .sql）
find "$BACKUP_DIR" -type f \( -name "*.sql" -o -name "*.sql.gz" \) -mtime +7 -delete
