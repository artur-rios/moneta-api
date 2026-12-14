using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ArturRios.Moneta.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddMethodSetups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "method_setup",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    public_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<long>(type: "bigint", nullable: false),
                    subscription_id = table.Column<long>(type: "bigint", nullable: false),
                    currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    payment_account_id = table.Column<long>(type: "bigint", nullable: true),
                    attempt_key = table.Column<Guid>(type: "uuid", nullable: true),
                    confirmation_id = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    failed_account_ids = table.Column<List<long>>(type: "bigint[]", nullable: false, defaultValueSql: "'{}'"),
                    payment_method_id = table.Column<long>(type: "bigint", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_method_setup", x => x.id);
                    table.ForeignKey(
                        name: "fk_method_setup_customer_customer_id",
                        column: x => x.customer_id,
                        principalTable: "customer",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_method_setup_payment_account_payment_account_id",
                        column: x => x.payment_account_id,
                        principalTable: "payment_account",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_method_setup_payment_method_payment_method_id",
                        column: x => x.payment_method_id,
                        principalTable: "payment_method",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_method_setup_subscription_subscription_id",
                        column: x => x.subscription_id,
                        principalTable: "subscription",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_method_setup_confirmation_id",
                table: "method_setup",
                column: "confirmation_id");

            migrationBuilder.CreateIndex(
                name: "ix_method_setup_customer_id",
                table: "method_setup",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "ix_method_setup_payment_account_id",
                table: "method_setup",
                column: "payment_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_method_setup_payment_method_id",
                table: "method_setup",
                column: "payment_method_id");

            migrationBuilder.CreateIndex(
                name: "ix_method_setup_public_id",
                table: "method_setup",
                column: "public_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_method_setup_subscription_id",
                table: "method_setup",
                column: "subscription_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "method_setup");
        }
    }
}
