using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArturRios.Moneta.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddManualPix : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "manual_pix",
                columns: table => new
                {
                    seller_id = table.Column<long>(type: "bigint", nullable: false),
                    pix_key = table.Column<string>(type: "text", nullable: false),
                    receiver_name = table.Column<string>(type: "text", nullable: false),
                    receiver_city = table.Column<string>(type: "text", nullable: false),
                    on = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_manual_pix", x => x.seller_id);
                    table.ForeignKey(
                        name: "fk_manual_pix_seller_seller_id",
                        column: x => x.seller_id,
                        principalTable: "seller",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "manual_pix");
        }
    }
}
