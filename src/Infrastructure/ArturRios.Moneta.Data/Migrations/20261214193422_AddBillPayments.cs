using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArturRios.Moneta.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddBillPayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_payment_bill_id_attempt_payment_method_id",
                table: "payment");

            migrationBuilder.AddColumn<long>(
                name: "pay_account_id",
                table: "bill",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "pay_attempt_key",
                table: "bill",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "pay_confirmation_id",
                table: "bill",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<List<long>>(
                name: "pay_failed_account_ids",
                table: "bill",
                type: "bigint[]",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.CreateIndex(
                name: "ix_payment_bill_id_attempt_payment_method_id",
                table: "payment",
                columns: new[] { "bill_id", "attempt", "payment_method_id" },
                unique: true,
                filter: "payment_method_id IS NOT NULL AND attempt > 0");

            migrationBuilder.CreateIndex(
                name: "ix_payment_bill_id_pending_by_customer",
                table: "payment",
                column: "bill_id",
                unique: true,
                filter: "attempt = 0 AND state = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "ix_bill_pay_account_id",
                table: "bill",
                column: "pay_account_id");

            migrationBuilder.AddForeignKey(
                name: "fk_bill_payment_account_pay_account_id",
                table: "bill",
                column: "pay_account_id",
                principalTable: "payment_account",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_bill_payment_account_pay_account_id",
                table: "bill");

            migrationBuilder.DropIndex(
                name: "ix_payment_bill_id_attempt_payment_method_id",
                table: "payment");

            migrationBuilder.DropIndex(
                name: "ix_payment_bill_id_pending_by_customer",
                table: "payment");

            migrationBuilder.DropIndex(
                name: "ix_bill_pay_account_id",
                table: "bill");

            migrationBuilder.DropColumn(
                name: "pay_account_id",
                table: "bill");

            migrationBuilder.DropColumn(
                name: "pay_attempt_key",
                table: "bill");

            migrationBuilder.DropColumn(
                name: "pay_confirmation_id",
                table: "bill");

            migrationBuilder.DropColumn(
                name: "pay_failed_account_ids",
                table: "bill");

            migrationBuilder.CreateIndex(
                name: "ix_payment_bill_id_attempt_payment_method_id",
                table: "payment",
                columns: new[] { "bill_id", "attempt", "payment_method_id" },
                unique: true,
                filter: "payment_method_id IS NOT NULL");
        }
    }
}
