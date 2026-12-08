using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ManTingEats.Migrations
{
    /// <inheritdoc />
    public partial class AddMobileOrdering : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "SubmittedAt",
                table: "Orders",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AppSettings",
                columns: table => new
                {
                    Key = table.Column<string>(type: "varchar(50)", maxLength: 50, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Value = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppSettings", x => x.Key);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MobileOrderBlocks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    ValueHash = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    ExpiresAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    CreatedByEmployeeId = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MobileOrderBlocks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MobileOrderBlocks_Employees_CreatedByEmployeeId",
                        column: x => x.CreatedByEmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MobileOrders",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    Channel = table.Column<int>(type: "int", nullable: false),
                    PickupCode = table.Column<string>(type: "varchar(2)", maxLength: 2, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Status = table.Column<int>(type: "int", nullable: false),
                    SubmittedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    BusinessDate = table.Column<DateTime>(type: "date", nullable: false),
                    DeviceHash = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    IpAddress = table.Column<string>(type: "varchar(45)", maxLength: 45, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    KeyVersion = table.Column<int>(type: "int", nullable: false),
                    TargetOrderId = table.Column<int>(type: "int", nullable: true),
                    IsPackaging = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    ResultOrderId = table.Column<int>(type: "int", nullable: true),
                    ConfirmedByEmployeeId = table.Column<int>(type: "int", nullable: true),
                    ConfirmedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    DeletedByEmployeeId = table.Column<int>(type: "int", nullable: true),
                    TotalAmount = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MobileOrders", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MobileOrders_Employees_ConfirmedByEmployeeId",
                        column: x => x.ConfirmedByEmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MobileOrders_Employees_DeletedByEmployeeId",
                        column: x => x.DeletedByEmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MobileOrders_Orders_ResultOrderId",
                        column: x => x.ResultOrderId,
                        principalTable: "Orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MobileOrders_Orders_TargetOrderId",
                        column: x => x.TargetOrderId,
                        principalTable: "Orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MobileOrderItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    MobileOrderId = table.Column<int>(type: "int", nullable: false),
                    MenuItemId = table.Column<int>(type: "int", nullable: false),
                    MenuItemName = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    UnitPrice = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false),
                    SpiceLevel = table.Column<int>(type: "int", nullable: true),
                    QuickNotes = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    CustomerNote = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MobileOrderItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MobileOrderItems_MenuItems_MenuItemId",
                        column: x => x.MenuItemId,
                        principalTable: "MenuItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MobileOrderItems_MobileOrders_MobileOrderId",
                        column: x => x.MobileOrderId,
                        principalTable: "MobileOrders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MobileOrderItemAddOns",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    MobileOrderItemId = table.Column<int>(type: "int", nullable: false),
                    AddOnId = table.Column<int>(type: "int", nullable: false),
                    AddOnName = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    UnitPrice = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MobileOrderItemAddOns", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MobileOrderItemAddOns_AddOns_AddOnId",
                        column: x => x.AddOnId,
                        principalTable: "AddOns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MobileOrderItemAddOns_MobileOrderItems_MobileOrderItemId",
                        column: x => x.MobileOrderItemId,
                        principalTable: "MobileOrderItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_MobileOrderBlocks_CreatedByEmployeeId",
                table: "MobileOrderBlocks",
                column: "CreatedByEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_MobileOrderBlocks_Kind_ValueHash",
                table: "MobileOrderBlocks",
                columns: new[] { "Kind", "ValueHash" });

            migrationBuilder.CreateIndex(
                name: "IX_MobileOrderItemAddOns_AddOnId",
                table: "MobileOrderItemAddOns",
                column: "AddOnId");

            migrationBuilder.CreateIndex(
                name: "IX_MobileOrderItemAddOns_MobileOrderItemId",
                table: "MobileOrderItemAddOns",
                column: "MobileOrderItemId");

            migrationBuilder.CreateIndex(
                name: "IX_MobileOrderItems_MenuItemId",
                table: "MobileOrderItems",
                column: "MenuItemId");

            migrationBuilder.CreateIndex(
                name: "IX_MobileOrderItems_MobileOrderId",
                table: "MobileOrderItems",
                column: "MobileOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_MobileOrders_BusinessDate_PickupCode",
                table: "MobileOrders",
                columns: new[] { "BusinessDate", "PickupCode" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MobileOrders_ConfirmedByEmployeeId",
                table: "MobileOrders",
                column: "ConfirmedByEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_MobileOrders_DeletedByEmployeeId",
                table: "MobileOrders",
                column: "DeletedByEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_MobileOrders_DeviceHash_BusinessDate",
                table: "MobileOrders",
                columns: new[] { "DeviceHash", "BusinessDate" });

            migrationBuilder.CreateIndex(
                name: "IX_MobileOrders_ResultOrderId",
                table: "MobileOrders",
                column: "ResultOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_MobileOrders_Status_SubmittedAt",
                table: "MobileOrders",
                columns: new[] { "Status", "SubmittedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MobileOrders_TargetOrderId",
                table: "MobileOrders",
                column: "TargetOrderId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AppSettings");

            migrationBuilder.DropTable(
                name: "MobileOrderBlocks");

            migrationBuilder.DropTable(
                name: "MobileOrderItemAddOns");

            migrationBuilder.DropTable(
                name: "MobileOrderItems");

            migrationBuilder.DropTable(
                name: "MobileOrders");

            migrationBuilder.DropColumn(
                name: "SubmittedAt",
                table: "Orders");
        }
    }
}
