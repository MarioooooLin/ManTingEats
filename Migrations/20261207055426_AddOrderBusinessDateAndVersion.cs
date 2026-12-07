using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ManTingEats.Migrations
{
    /// <inheritdoc />
    public partial class AddOrderBusinessDateAndVersion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "BusinessDate",
                table: "Orders",
                type: "date",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<int>(
                name: "Version",
                table: "Orders",
                type: "int",
                nullable: false,
                defaultValue: 0);

            // 回填營業日（v43.3）：CreatedAt 為 UTC，台北 UTC+8、06:00 切換，8 − 6 = 2 小時
            migrationBuilder.Sql("""
                UPDATE Orders SET BusinessDate = DATE(DATE_ADD(CreatedAt, INTERVAL 2 HOUR));
                """);

            // 舊資料若已有同營業日重複單號，較晚建立的往該營業日最大單號之後補號，否則唯一索引建不起來
            migrationBuilder.Sql("""
                UPDATE Orders o
                JOIN (
                  SELECT d.Id, m.MaxNo + ROW_NUMBER() OVER (PARTITION BY d.BusinessDate ORDER BY d.Id) AS NewNo
                  FROM (SELECT Id, BusinessDate, ROW_NUMBER() OVER (PARTITION BY BusinessDate, DailyNumber ORDER BY Id) AS rn FROM Orders) d
                  JOIN (SELECT BusinessDate, MAX(DailyNumber) AS MaxNo FROM Orders GROUP BY BusinessDate) m ON m.BusinessDate = d.BusinessDate
                  WHERE d.rn > 1
                ) x ON x.Id = o.Id
                SET o.DailyNumber = x.NewNo;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Orders_BusinessDate_DailyNumber",
                table: "Orders",
                columns: new[] { "BusinessDate", "DailyNumber" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Orders_BusinessDate_DailyNumber",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "BusinessDate",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "Version",
                table: "Orders");
        }
    }
}
