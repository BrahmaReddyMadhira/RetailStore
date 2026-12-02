using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace StoreOrderIntake.Infrastructure.Persistence.Migrations;

[DbContext(typeof(StoreOrderDbContext))]
[Migration("20261203100000_AddRejectionCodes")]
public sealed class AddRejectionCodes : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "RejectionCodes",
            table: "Orders",
            type: "TEXT",
            nullable: false,
            defaultValue: "[]");

        migrationBuilder.AddColumn<string>(
            name: "RejectionCodes",
            table: "ProcessedMessages",
            type: "TEXT",
            nullable: false,
            defaultValue: "[]");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "RejectionCodes", table: "Orders");
        migrationBuilder.DropColumn(name: "RejectionCodes", table: "ProcessedMessages");
    }
}
