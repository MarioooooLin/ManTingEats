using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ManTingEats.Migrations
{
    /// <inheritdoc />
    public partial class AddDayInfoAndEventTags : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DayInfos",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    BusinessDate = table.Column<DateTime>(type: "date", nullable: false),
                    Weather = table.Column<int>(type: "int", nullable: true),
                    Feel = table.Column<int>(type: "int", nullable: true),
                    UpdatedByEmployeeId = table.Column<int>(type: "int", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DayInfos", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DayInfos_Employees_UpdatedByEmployeeId",
                        column: x => x.UpdatedByEmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "EventTags",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    Name = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    IsActive = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EventTags", x => x.Id);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "DayInfoEventTags",
                columns: table => new
                {
                    DayInfoId = table.Column<int>(type: "int", nullable: false),
                    EventTagId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DayInfoEventTags", x => new { x.DayInfoId, x.EventTagId });
                    table.ForeignKey(
                        name: "FK_DayInfoEventTags_DayInfos_DayInfoId",
                        column: x => x.DayInfoId,
                        principalTable: "DayInfos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_DayInfoEventTags_EventTags_EventTagId",
                        column: x => x.EventTagId,
                        principalTable: "EventTags",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.InsertData(
                table: "EventTags",
                columns: new[] { "Id", "IsActive", "Name", "SortOrder" },
                values: new object[,]
                {
                    { 1, true, "🎪附近活動或廟會", 1 },
                    { 2, true, "🎤演唱會或球賽", 2 },
                    { 3, true, "📚考試週", 3 },
                    { 4, true, "💰發薪日", 4 },
                    { 5, true, "🎉自家促銷", 5 },
                    { 6, true, "👥團體或包場", 6 }
                });

            migrationBuilder.CreateIndex(
                name: "IX_DayInfoEventTags_EventTagId",
                table: "DayInfoEventTags",
                column: "EventTagId");

            migrationBuilder.CreateIndex(
                name: "IX_DayInfos_BusinessDate",
                table: "DayInfos",
                column: "BusinessDate",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DayInfos_UpdatedByEmployeeId",
                table: "DayInfos",
                column: "UpdatedByEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_EventTags_Name",
                table: "EventTags",
                column: "Name",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DayInfoEventTags");

            migrationBuilder.DropTable(
                name: "DayInfos");

            migrationBuilder.DropTable(
                name: "EventTags");
        }
    }
}
