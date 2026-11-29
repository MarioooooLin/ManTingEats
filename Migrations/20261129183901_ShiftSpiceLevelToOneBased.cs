using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ManTingEats.Migrations
{
    /// <inheritdoc />
    public partial class ShiftSpiceLevelToOneBased : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 辣度由 0～6 整體平移為 1～7（v22，使用者 2026-11-30 決議）：同一級的意思不變，舊訂單一併 +1，
            // 訂單明細與補印才會和新編號一致。未記錄辣度的品項（NULL）不受影響。
            migrationBuilder.Sql("UPDATE OrderItems SET SpiceLevel = SpiceLevel + 1 WHERE SpiceLevel IS NOT NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE OrderItems SET SpiceLevel = SpiceLevel - 1 WHERE SpiceLevel IS NOT NULL;");
        }
    }
}
