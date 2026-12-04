using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ManTingEats.Migrations
{
    /// <summary>
    /// 員工餐成本改記在員工餐本身（v42）：不再產生「員工餐」支出，移除 ExpenseId 連結。
    /// EF 原本產生的是把 ExpenseId 改名成 CostFilledByEmployeeId（兩者都是 int?），會把支出 Id 誤當成員工 Id；
    /// 改為明確刪除再新增。部署前已確認正式環境 ExpenseId 全為 NULL、員工餐支出 0 筆，刪除欄位不會遺失資料。
    /// Down 只還原結構，不還原 ExpenseId 的值（v42 起沒有資料可還原）。
    /// </summary>
    public partial class StaffMealCostOnRecord : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_StaffMeals_Expenses_ExpenseId",
                table: "StaffMeals");

            migrationBuilder.DropIndex(
                name: "IX_StaffMeals_ExpenseId",
                table: "StaffMeals");

            migrationBuilder.DropColumn(
                name: "ExpenseId",
                table: "StaffMeals");

            migrationBuilder.AddColumn<decimal>(
                name: "Cost",
                table: "StaffMeals",
                type: "decimal(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CostFilledAt",
                table: "StaffMeals",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CostFilledByEmployeeId",
                table: "StaffMeals",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_StaffMeals_CostFilledByEmployeeId",
                table: "StaffMeals",
                column: "CostFilledByEmployeeId");

            migrationBuilder.AddForeignKey(
                name: "FK_StaffMeals_Employees_CostFilledByEmployeeId",
                table: "StaffMeals",
                column: "CostFilledByEmployeeId",
                principalTable: "Employees",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_StaffMeals_Employees_CostFilledByEmployeeId",
                table: "StaffMeals");

            migrationBuilder.DropIndex(
                name: "IX_StaffMeals_CostFilledByEmployeeId",
                table: "StaffMeals");

            migrationBuilder.DropColumn(
                name: "CostFilledByEmployeeId",
                table: "StaffMeals");

            migrationBuilder.DropColumn(
                name: "CostFilledAt",
                table: "StaffMeals");

            migrationBuilder.DropColumn(
                name: "Cost",
                table: "StaffMeals");

            migrationBuilder.AddColumn<int>(
                name: "ExpenseId",
                table: "StaffMeals",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_StaffMeals_ExpenseId",
                table: "StaffMeals",
                column: "ExpenseId");

            migrationBuilder.AddForeignKey(
                name: "FK_StaffMeals_Expenses_ExpenseId",
                table: "StaffMeals",
                column: "ExpenseId",
                principalTable: "Expenses",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }
    }
}
