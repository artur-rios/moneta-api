using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArturRios.Moneta.Data.Migrations
{
    /// <inheritdoc />
    public partial class BindCheckoutEmail : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "email_code_expires_at",
                table: "checkout",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "email_code_hash",
                table: "checkout",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "email_code_tries_left",
                table: "checkout",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "email_confirmed_at",
                table: "checkout",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "email_fixed",
                table: "checkout",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "email_code_expires_at",
                table: "checkout");

            migrationBuilder.DropColumn(
                name: "email_code_hash",
                table: "checkout");

            migrationBuilder.DropColumn(
                name: "email_code_tries_left",
                table: "checkout");

            migrationBuilder.DropColumn(
                name: "email_confirmed_at",
                table: "checkout");

            migrationBuilder.DropColumn(
                name: "email_fixed",
                table: "checkout");
        }
    }
}
