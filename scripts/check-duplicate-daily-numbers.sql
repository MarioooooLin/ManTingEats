-- v43.3 部署前查詢：同一營業日（CreatedAt 為 UTC，+2 小時等同 06:00 切日）是否有重複單號。
-- v43.3 的 Migration 會建立「營業日＋單號」唯一索引，並自動為既有重複單號改號：
-- 每組中 Id 最小的一張保留原號，其餘改成該營業日最大單號之後的新號碼。
-- 有結果列時，請存下本查詢輸出作為改號紀錄後直接部署；無結果列表示沒有訂單會被改號。
-- 只回營業日、單號、筆數與訂單 Id，不含個資。
SELECT DATE(DATE_ADD(CreatedAt, INTERVAL 2 HOUR)) AS BusinessDate, DailyNumber,
       COUNT(*) AS Cnt, GROUP_CONCAT(Id ORDER BY Id) AS OrderIds
FROM Orders
GROUP BY BusinessDate, DailyNumber
HAVING COUNT(*) > 1;
