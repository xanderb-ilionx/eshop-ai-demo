using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ordering.Infrastructure.Migrations;

/// <inheritdoc />
public partial class AddOrderDeliveryInstruction : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "DeliveryInstruction",
            schema: "ordering",
            table: "orders",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Dropping the column would delete the customers' instructions, which is not authorized: refuse while any is stored.
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                -- Held until the drop commits, so no instruction can be written between the check and the drop.
                LOCK TABLE ordering.orders IN ACCESS EXCLUSIVE MODE;
                IF EXISTS (SELECT 1 FROM ordering.orders WHERE "DeliveryInstruction" IS NOT NULL) THEN
                    RAISE EXCEPTION 'Rollback refused: orders still hold a delivery instruction.';
                END IF;
            END $$;
            """);
        migrationBuilder.DropColumn(
            name: "DeliveryInstruction",
            schema: "ordering",
            table: "orders");
    }
}
