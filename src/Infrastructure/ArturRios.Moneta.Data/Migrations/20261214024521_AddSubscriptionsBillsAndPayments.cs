using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ArturRios.Moneta.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSubscriptionsBillsAndPayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "tax_number",
                table: "customer",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "attempt_key",
                table: "checkout",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "billing_country",
                table: "checkout",
                type: "character(2)",
                fixedLength: true,
                maxLength: 2,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "concurrency_stamp",
                table: "checkout",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<string>(
                name: "confirmation_id",
                table: "checkout",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "customer_name",
                table: "checkout",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "failure_code",
                table: "checkout",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "payment_account_id",
                table: "checkout",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "tax_number",
                table: "checkout",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "total",
                table: "checkout",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "payment_method",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    public_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<long>(type: "bigint", nullable: false),
                    payment_account_id = table.Column<long>(type: "bigint", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    token = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    company_customer_token = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    card_issuer_country = table.Column<string>(type: "character(2)", fixedLength: true, maxLength: 2, nullable: true),
                    card_brand = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    card_last4 = table.Column<string>(type: "character(4)", fixedLength: true, maxLength: 4, nullable: true),
                    card_expiry = table.Column<string>(type: "character(7)", fixedLength: true, maxLength: 7, nullable: true),
                    authorized_amount = table.Column<long>(type: "bigint", nullable: true),
                    state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payment_method", x => x.id);
                    table.ForeignKey(
                        name: "fk_payment_method_customer_customer_id",
                        column: x => x.customer_id,
                        principalTable: "customer",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payment_method_payment_account_payment_account_id",
                        column: x => x.payment_account_id,
                        principalTable: "payment_account",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "subscription",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    public_id = table.Column<Guid>(type: "uuid", nullable: false),
                    seller_id = table.Column<long>(type: "bigint", nullable: false),
                    customer_id = table.Column<long>(type: "bigint", nullable: false),
                    price_id = table.Column<long>(type: "bigint", nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false),
                    coupon_id = table.Column<long>(type: "bigint", nullable: true),
                    coupon_periods_left = table.Column<int>(type: "integer", nullable: true),
                    currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    anchor_day = table.Column<int>(type: "integer", nullable: false),
                    current_period_start = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    current_period_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    trial_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancel_at_period_end = table.Column<bool>(type: "boolean", nullable: false),
                    canceled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    suspended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    suspension_ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    default_method_id = table.Column<long>(type: "bigint", nullable: true),
                    backup_method_id = table.Column<long>(type: "bigint", nullable: true),
                    pays_by_pix_each_period = table.Column<bool>(type: "boolean", nullable: false),
                    scheduled_price_id = table.Column<long>(type: "bigint", nullable: true),
                    scheduled_quantity = table.Column<int>(type: "integer", nullable: true),
                    integration_id = table.Column<long>(type: "bigint", nullable: false),
                    metadata = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_subscription", x => x.id);
                    table.ForeignKey(
                        name: "fk_subscription_coupon_coupon_id",
                        column: x => x.coupon_id,
                        principalTable: "coupon",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_subscription_customer_customer_id",
                        column: x => x.customer_id,
                        principalTable: "customer",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_subscription_integration_integration_id",
                        column: x => x.integration_id,
                        principalTable: "integration",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_subscription_payment_method_backup_method_id",
                        column: x => x.backup_method_id,
                        principalTable: "payment_method",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_subscription_payment_method_default_method_id",
                        column: x => x.default_method_id,
                        principalTable: "payment_method",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_subscription_price_price_id",
                        column: x => x.price_id,
                        principalTable: "price",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_subscription_price_scheduled_price_id",
                        column: x => x.scheduled_price_id,
                        principalTable: "price",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_subscription_seller_seller_id",
                        column: x => x.seller_id,
                        principalTable: "seller",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "bill",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    public_id = table.Column<Guid>(type: "uuid", nullable: false),
                    seller_id = table.Column<long>(type: "bigint", nullable: false),
                    customer_id = table.Column<long>(type: "bigint", nullable: false),
                    subscription_id = table.Column<long>(type: "bigint", nullable: true),
                    reason = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    total = table.Column<long>(type: "bigint", nullable: false),
                    due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    paid_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    period_start = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    period_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bill", x => x.id);
                    table.CheckConstraint("ck_bill_total_not_negative", "total >= 0");
                    table.ForeignKey(
                        name: "fk_bill_customer_customer_id",
                        column: x => x.customer_id,
                        principalTable: "customer",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bill_seller_seller_id",
                        column: x => x.seller_id,
                        principalTable: "seller",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bill_subscription_subscription_id",
                        column: x => x.subscription_id,
                        principalTable: "subscription",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "bill_line",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    bill_id = table.Column<long>(type: "bigint", nullable: false),
                    description = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false),
                    amount = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bill_line", x => x.id);
                    table.ForeignKey(
                        name: "fk_bill_line_bills_bill_id",
                        column: x => x.bill_id,
                        principalTable: "bill",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "payment",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    public_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bill_id = table.Column<long>(type: "bigint", nullable: false),
                    payment_account_id = table.Column<long>(type: "bigint", nullable: true),
                    method = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    payment_method_id = table.Column<long>(type: "bigint", nullable: true),
                    company_reference = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    idempotency_key = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<long>(type: "bigint", nullable: false),
                    state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    failure_kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    failure_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    attempt = table.Column<int>(type: "integer", nullable: false),
                    confirmed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    settled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payment", x => x.id);
                    table.ForeignKey(
                        name: "fk_payment_bill_bill_id",
                        column: x => x.bill_id,
                        principalTable: "bill",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payment_payment_account_payment_account_id",
                        column: x => x.payment_account_id,
                        principalTable: "payment_account",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payment_payment_method_payment_method_id",
                        column: x => x.payment_method_id,
                        principalTable: "payment_method",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_checkout_bill_id",
                table: "checkout",
                column: "bill_id");

            migrationBuilder.CreateIndex(
                name: "ix_checkout_payment_account_id",
                table: "checkout",
                column: "payment_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_checkout_subscription_id",
                table: "checkout",
                column: "subscription_id");

            migrationBuilder.CreateIndex(
                name: "ix_bill_customer_id",
                table: "bill",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "ix_bill_public_id",
                table: "bill",
                column: "public_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_bill_seller_id",
                table: "bill",
                column: "seller_id");

            migrationBuilder.CreateIndex(
                name: "ix_bill_subscription_id",
                table: "bill",
                column: "subscription_id");

            migrationBuilder.CreateIndex(
                name: "ix_bill_line_bill_id",
                table: "bill_line",
                column: "bill_id");

            migrationBuilder.CreateIndex(
                name: "ix_payment_bill_id",
                table: "payment",
                column: "bill_id");

            migrationBuilder.CreateIndex(
                name: "ix_payment_idempotency_key",
                table: "payment",
                column: "idempotency_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payment_payment_account_id_company_reference",
                table: "payment",
                columns: new[] { "payment_account_id", "company_reference" },
                unique: true,
                filter: "company_reference IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_payment_payment_method_id",
                table: "payment",
                column: "payment_method_id");

            migrationBuilder.CreateIndex(
                name: "ix_payment_public_id",
                table: "payment",
                column: "public_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payment_method_customer_id",
                table: "payment_method",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "ix_payment_method_payment_account_id",
                table: "payment_method",
                column: "payment_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_payment_method_public_id",
                table: "payment_method",
                column: "public_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_subscription_backup_method_id",
                table: "subscription",
                column: "backup_method_id");

            migrationBuilder.CreateIndex(
                name: "ix_subscription_coupon_id",
                table: "subscription",
                column: "coupon_id");

            migrationBuilder.CreateIndex(
                name: "ix_subscription_customer_id",
                table: "subscription",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "ix_subscription_default_method_id",
                table: "subscription",
                column: "default_method_id");

            migrationBuilder.CreateIndex(
                name: "ix_subscription_integration_id",
                table: "subscription",
                column: "integration_id");

            migrationBuilder.CreateIndex(
                name: "ix_subscription_price_id",
                table: "subscription",
                column: "price_id");

            migrationBuilder.CreateIndex(
                name: "ix_subscription_public_id",
                table: "subscription",
                column: "public_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_subscription_scheduled_price_id",
                table: "subscription",
                column: "scheduled_price_id");

            migrationBuilder.CreateIndex(
                name: "ix_subscription_seller_id",
                table: "subscription",
                column: "seller_id");

            migrationBuilder.CreateIndex(
                name: "ix_subscription_state_current_period_end",
                table: "subscription",
                columns: new[] { "state", "current_period_end" });

            migrationBuilder.AddForeignKey(
                name: "fk_checkout_bills_bill_id",
                table: "checkout",
                column: "bill_id",
                principalTable: "bill",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_checkout_payment_account_payment_account_id",
                table: "checkout",
                column: "payment_account_id",
                principalTable: "payment_account",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_checkout_subscriptions_subscription_id",
                table: "checkout",
                column: "subscription_id",
                principalTable: "subscription",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_checkout_bills_bill_id",
                table: "checkout");

            migrationBuilder.DropForeignKey(
                name: "fk_checkout_payment_account_payment_account_id",
                table: "checkout");

            migrationBuilder.DropForeignKey(
                name: "fk_checkout_subscriptions_subscription_id",
                table: "checkout");

            migrationBuilder.DropTable(
                name: "bill_line");

            migrationBuilder.DropTable(
                name: "payment");

            migrationBuilder.DropTable(
                name: "bill");

            migrationBuilder.DropTable(
                name: "subscription");

            migrationBuilder.DropTable(
                name: "payment_method");

            migrationBuilder.DropIndex(
                name: "ix_checkout_bill_id",
                table: "checkout");

            migrationBuilder.DropIndex(
                name: "ix_checkout_payment_account_id",
                table: "checkout");

            migrationBuilder.DropIndex(
                name: "ix_checkout_subscription_id",
                table: "checkout");

            migrationBuilder.DropColumn(
                name: "attempt_key",
                table: "checkout");

            migrationBuilder.DropColumn(
                name: "billing_country",
                table: "checkout");

            migrationBuilder.DropColumn(
                name: "concurrency_stamp",
                table: "checkout");

            migrationBuilder.DropColumn(
                name: "confirmation_id",
                table: "checkout");

            migrationBuilder.DropColumn(
                name: "customer_name",
                table: "checkout");

            migrationBuilder.DropColumn(
                name: "failure_code",
                table: "checkout");

            migrationBuilder.DropColumn(
                name: "payment_account_id",
                table: "checkout");

            migrationBuilder.DropColumn(
                name: "tax_number",
                table: "checkout");

            migrationBuilder.DropColumn(
                name: "total",
                table: "checkout");

            migrationBuilder.AlterColumn<string>(
                name: "tax_number",
                table: "customer",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(32)",
                oldMaxLength: 32,
                oldNullable: true);
        }
    }
}
