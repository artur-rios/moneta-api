using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArturRios.Moneta.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSubscriptionRenewals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "renewal_reminded_for",
                table: "subscription",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "trial_ending_announced_at",
                table: "subscription",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_bill_subscription_id_period_start",
                table: "bill",
                columns: new[] { "subscription_id", "period_start" },
                unique: true,
                filter: "reason = 'Renewal'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_bill_subscription_id_period_start",
                table: "bill");

            migrationBuilder.DropColumn(
                name: "renewal_reminded_for",
                table: "subscription");

            migrationBuilder.DropColumn(
                name: "trial_ending_announced_at",
                table: "subscription");
        }
    }
}
