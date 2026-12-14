using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArturRios.Moneta.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRenewalRetries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "attempts",
                table: "bill",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "next_retry_at",
                table: "bill",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_payment_bill_id_attempt_payment_method_id",
                table: "payment",
                columns: new[] { "bill_id", "attempt", "payment_method_id" },
                unique: true,
                filter: "payment_method_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_bill_next_retry_at",
                table: "bill",
                column: "next_retry_at",
                filter: "next_retry_at IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_payment_bill_id_attempt_payment_method_id",
                table: "payment");

            migrationBuilder.DropIndex(
                name: "ix_bill_next_retry_at",
                table: "bill");

            migrationBuilder.DropColumn(
                name: "attempts",
                table: "bill");

            migrationBuilder.DropColumn(
                name: "next_retry_at",
                table: "bill");
        }
    }
}
