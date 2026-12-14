using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArturRios.Moneta.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSubscriptionChanges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "change_price_id",
                table: "bill",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "change_quantity",
                table: "bill",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "change_starts_period",
                table: "bill",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "ix_bill_change_price_id",
                table: "bill",
                column: "change_price_id");

            migrationBuilder.CreateIndex(
                name: "ix_bill_subscription_id_open_change",
                table: "bill",
                column: "subscription_id",
                unique: true,
                filter: "reason = 'Change' AND state = 'Open'");

            migrationBuilder.AddForeignKey(
                name: "fk_bill_price_change_price_id",
                table: "bill",
                column: "change_price_id",
                principalTable: "price",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_bill_price_change_price_id",
                table: "bill");

            migrationBuilder.DropIndex(
                name: "ix_bill_change_price_id",
                table: "bill");

            migrationBuilder.DropIndex(
                name: "ix_bill_subscription_id_open_change",
                table: "bill");

            migrationBuilder.DropColumn(
                name: "change_price_id",
                table: "bill");

            migrationBuilder.DropColumn(
                name: "change_quantity",
                table: "bill");

            migrationBuilder.DropColumn(
                name: "change_starts_period",
                table: "bill");
        }
    }
}
