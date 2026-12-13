using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ArturRios.Moneta.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPrices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "price",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    public_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<long>(type: "bigint", nullable: false),
                    amount_brl = table.Column<long>(type: "bigint", nullable: true),
                    amount_usd = table.Column<long>(type: "bigint", nullable: true),
                    interval = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    trial_days = table.Column<int>(type: "integer", nullable: true),
                    per_seat = table.Column<bool>(type: "boolean", nullable: false),
                    used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    archived_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_price", x => x.id);
                    table.CheckConstraint("ck_price_amount", "(amount_brl IS NOT NULL OR amount_usd IS NOT NULL) AND (amount_brl IS NULL OR amount_brl > 0) AND (amount_usd IS NULL OR amount_usd > 0)");
                    table.CheckConstraint("ck_price_trial_days", "trial_days IS NULL OR trial_days BETWEEN 1 AND 365");
                    table.ForeignKey(
                        name: "fk_price_product_product_id",
                        column: x => x.product_id,
                        principalTable: "product",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_price_product_id",
                table: "price",
                column: "product_id");

            migrationBuilder.CreateIndex(
                name: "ix_price_public_id",
                table: "price",
                column: "public_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "price");
        }
    }
}
