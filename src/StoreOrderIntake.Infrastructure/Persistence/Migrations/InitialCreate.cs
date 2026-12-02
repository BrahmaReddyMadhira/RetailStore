using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace StoreOrderIntake.Infrastructure.Persistence.Migrations;

[DbContext(typeof(StoreOrderDbContext))]
[Migration("20261202100000_InitialCreate")]
public sealed class InitialCreate : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Orders",
            columns: table => new
            {
                OrderId = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                StoreId = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                Carrier = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                ShipDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                Version = table.Column<int>(type: "INTEGER", nullable: false),
                ItemCount = table.Column<int>(type: "INTEGER", nullable: false),
                TotalQuantity = table.Column<int>(type: "INTEGER", nullable: false),
                Status = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                RejectionReason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                LastMessageId = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_Orders", x => x.OrderId));

        migrationBuilder.CreateTable(
            name: "ProcessedMessages",
            columns: table => new
            {
                MessageId = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                OrderId = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                Version = table.Column<int>(type: "INTEGER", nullable: false),
                Status = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                Reason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                DecidedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_ProcessedMessages", x => x.MessageId));

        migrationBuilder.CreateIndex(
            name: "IX_Orders_StoreId_ShipDate_Status",
            table: "Orders",
            columns: new[] { "StoreId", "ShipDate", "Status" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "ProcessedMessages");
        migrationBuilder.DropTable(name: "Orders");
    }
}
