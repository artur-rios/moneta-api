using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ArturRios.Moneta.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPaymentAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "payment_account",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    public_id = table.Column<Guid>(type: "uuid", nullable: false),
                    seller_id = table.Column<long>(type: "bigint", nullable: false),
                    company = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    credentials = table.Column<string>(type: "text", nullable: false),
                    key_version = table.Column<int>(type: "integer", nullable: false),
                    credential_hints = table.Column<string>(type: "jsonb", nullable: false),
                    methods = table.Column<string[]>(type: "text[]", nullable: false),
                    currencies = table.Column<List<string>>(type: "text[]", nullable: false),
                    state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    connected_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payment_account", x => x.id);
                    table.ForeignKey(
                        name: "fk_payment_account_seller_seller_id",
                        column: x => x.seller_id,
                        principalTable: "seller",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payment_order_entry",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    seller_id = table.Column<long>(type: "bigint", nullable: false),
                    method = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    payment_account_id = table.Column<long>(type: "bigint", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payment_order_entry", x => x.id);
                    table.CheckConstraint("ck_payment_order_entry_currency", "currency IN ('BRL', 'USD') AND (method <> 'Pix' OR currency = 'BRL')");
                    table.CheckConstraint("ck_payment_order_entry_position", "position >= 1");
                    table.ForeignKey(
                        name: "fk_payment_order_entry_payment_account_payment_account_id",
                        column: x => x.payment_account_id,
                        principalTable: "payment_account",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_payment_order_entry_seller_seller_id",
                        column: x => x.seller_id,
                        principalTable: "seller",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_payment_account_public_id",
                table: "payment_account",
                column: "public_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payment_account_seller_id_company",
                table: "payment_account",
                columns: new[] { "seller_id", "company" },
                unique: true,
                filter: "state = 'Active'");

            migrationBuilder.CreateIndex(
                name: "ix_payment_order_entry_payment_account_id_method_currency",
                table: "payment_order_entry",
                columns: new[] { "payment_account_id", "method", "currency" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payment_order_entry_seller_id_method_currency_position",
                table: "payment_order_entry",
                columns: new[] { "seller_id", "method", "currency", "position" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "payment_order_entry");

            migrationBuilder.DropTable(
                name: "payment_account");
        }
    }
}
