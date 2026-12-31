using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArturRios.Moneta.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddManualPixPayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_payment_bill_id_pending_manual_pix",
                table: "payment",
                column: "bill_id",
                unique: true,
                filter: "method = 'ManualPix' AND state = 'Pending'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_payment_manual_pix_account",
                table: "payment",
                sql: "method <> 'ManualPix' OR payment_account_id IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_payment_manual_pix_member",
                table: "payment",
                sql: "method <> 'ManualPix' OR state = 'Pending' OR confirmed_by IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_payment_bill_id_pending_manual_pix",
                table: "payment");

            migrationBuilder.DropCheckConstraint(
                name: "ck_payment_manual_pix_account",
                table: "payment");

            migrationBuilder.DropCheckConstraint(
                name: "ck_payment_manual_pix_member",
                table: "payment");
        }
    }
}
