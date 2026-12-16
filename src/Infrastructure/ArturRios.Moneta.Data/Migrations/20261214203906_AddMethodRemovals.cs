using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArturRios.Moneta.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddMethodRemovals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "removal_due",
                table: "payment_method",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "removal_tried_at",
                table: "payment_method",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "removed_at",
                table: "payment_method",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_payment_method_removal_due",
                table: "payment_method",
                column: "removal_due",
                filter: "removal_due");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_payment_method_removal_due",
                table: "payment_method");

            migrationBuilder.DropColumn(
                name: "removal_due",
                table: "payment_method");

            migrationBuilder.DropColumn(
                name: "removal_tried_at",
                table: "payment_method");

            migrationBuilder.DropColumn(
                name: "removed_at",
                table: "payment_method");
        }
    }
}
