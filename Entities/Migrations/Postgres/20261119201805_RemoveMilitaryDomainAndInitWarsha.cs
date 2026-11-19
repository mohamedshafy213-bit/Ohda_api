using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Entities.Migrations.Postgres
{
    /// <inheritdoc />
    public partial class RemoveMilitaryDomainAndInitWarsha : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_approval_configs_branches_branch_id",
                table: "approval_configs");

            migrationBuilder.DropForeignKey(
                name: "fk_categories_branches_branch_id",
                table: "categories");

            migrationBuilder.DropForeignKey(
                name: "fk_departments_branches_branch_id",
                table: "departments");

            migrationBuilder.DropForeignKey(
                name: "fk_group_page_permissions_branches_branch_id",
                table: "group_page_permissions");

            migrationBuilder.DropForeignKey(
                name: "fk_inventories_branches_branch_id",
                table: "inventories");

            migrationBuilder.DropForeignKey(
                name: "fk_notifications_branches_branch_id",
                table: "notifications");

            migrationBuilder.DropForeignKey(
                name: "fk_order_details_branches_branch_id",
                table: "order_details");

            migrationBuilder.DropForeignKey(
                name: "fk_orders_branches_branch_id",
                table: "orders");

            migrationBuilder.DropForeignKey(
                name: "fk_product_entry_request_items_branches_branch_id",
                table: "product_entry_request_items");

            migrationBuilder.DropForeignKey(
                name: "fk_product_entry_requests_branches_branch_id",
                table: "product_entry_requests");

            migrationBuilder.DropForeignKey(
                name: "fk_product_exit_request_items_branches_branch_id",
                table: "product_exit_request_items");

            migrationBuilder.DropForeignKey(
                name: "fk_product_exit_requests_branches_branch_id",
                table: "product_exit_requests");

            migrationBuilder.DropForeignKey(
                name: "fk_product_states_branches_branch_id",
                table: "product_states");

            migrationBuilder.DropForeignKey(
                name: "fk_suppliers_branches_branch_id",
                table: "suppliers");

            migrationBuilder.DropForeignKey(
                name: "fk_user_groups_branches_branch_id",
                table: "user_groups");

            migrationBuilder.DropForeignKey(
                name: "fk_user_page_permissions_branches_branch_id",
                table: "user_page_permissions");

            migrationBuilder.DropForeignKey(
                name: "fk_user_page_permissions_users_user_id",
                table: "user_page_permissions");

            migrationBuilder.DropForeignKey(
                name: "fk_warehouse_bins_branches_branch_id",
                table: "warehouse_bins");

            migrationBuilder.DropForeignKey(
                name: "fk_warehouse_bins_departments_department_id",
                table: "warehouse_bins");

            migrationBuilder.DropTable(
                name: "compasses");

            migrationBuilder.DropIndex(
                name: "ix_users_email",
                table: "users");

            migrationBuilder.AlterColumn<int>(
                name: "department_id",
                table: "warehouse_bins",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<string>(
                name: "email",
                table: "users",
                type: "character varying(150)",
                maxLength: 150,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(150)",
                oldMaxLength: 150);

            migrationBuilder.AlterColumn<long>(
                name: "id",
                table: "users",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer")
                .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn);

            migrationBuilder.AddColumn<string>(
                name: "job_title",
                table: "users",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "phone_number",
                table: "users",
                type: "text",
                nullable: true);

            migrationBuilder.AlterColumn<long>(
                name: "user_id",
                table: "user_page_permissions",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<long>(
                name: "granted_by_user_id",
                table: "user_page_permissions",
                type: "bigint",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AlterColumn<long>(
                name: "supervisor_id",
                table: "product_exit_requests",
                type: "bigint",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AlterColumn<long>(
                name: "requested_by_user_id",
                table: "product_exit_requests",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<long>(
                name: "manager_id",
                table: "product_exit_requests",
                type: "bigint",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "approval_trail",
                table: "product_exit_requests",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "current_step",
                table: "product_exit_requests",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "is_requester_confirmed",
                table: "product_exit_requests",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "requester_confirmed_date",
                table: "product_exit_requests",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "product_id",
                table: "product_exit_request_items",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<bool>(
                name: "is_untracked",
                table: "product_exit_request_items",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "package_id",
                table: "product_exit_request_items",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "package_name",
                table: "product_exit_request_items",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "untracked_item_name",
                table: "product_exit_request_items",
                type: "text",
                nullable: true);

            migrationBuilder.AlterColumn<long>(
                name: "supervisor_id",
                table: "product_entry_requests",
                type: "bigint",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AlterColumn<long>(
                name: "received_by_user_id",
                table: "product_entry_requests",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<long>(
                name: "manager_id",
                table: "product_entry_requests",
                type: "bigint",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "approval_trail",
                table: "product_entry_requests",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "current_step",
                table: "product_entry_requests",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "is_requester_confirmed",
                table: "product_entry_requests",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "requester_confirmed_date",
                table: "product_entry_requests",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AlterColumn<long>(
                name: "user_id",
                table: "platform_audit_logs",
                type: "bigint",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AlterColumn<long>(
                name: "user_id",
                table: "orders",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<long>(
                name: "user_id",
                table: "notifications",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<long>(
                name: "granted_by_user_id",
                table: "group_page_permissions",
                type: "bigint",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "color_hex",
                table: "approval_configs",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "step_name",
                table: "approval_configs",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "step_order",
                table: "approval_configs",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "packages",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "text", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    insert_user_code = table.Column<string>(type: "text", nullable: true),
                    insert_date = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    update_user_code = table.Column<string>(type: "text", nullable: true),
                    last_update = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false),
                    delete_user_code = table.Column<string>(type: "text", nullable: true),
                    delete_date = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    branch_id = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_packages", x => x.id);
                    table.ForeignKey(
                        name: "fk_packages_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "untracked_items",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    insert_user_code = table.Column<string>(type: "text", nullable: true),
                    insert_date = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    update_user_code = table.Column<string>(type: "text", nullable: true),
                    last_update = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false),
                    delete_user_code = table.Column<string>(type: "text", nullable: true),
                    delete_date = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    branch_id = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_untracked_items", x => x.id);
                    table.ForeignKey(
                        name: "fk_untracked_items_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "package_items",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    package_id = table.Column<int>(type: "integer", nullable: false),
                    category_id = table.Column<int>(type: "integer", nullable: true),
                    tracked_product_id = table.Column<int>(type: "integer", nullable: true),
                    untracked_item_id = table.Column<int>(type: "integer", nullable: true),
                    quantity = table.Column<int>(type: "integer", nullable: false),
                    insert_user_code = table.Column<string>(type: "text", nullable: true),
                    insert_date = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    update_user_code = table.Column<string>(type: "text", nullable: true),
                    last_update = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false),
                    delete_user_code = table.Column<string>(type: "text", nullable: true),
                    delete_date = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    branch_id = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_package_items", x => x.id);
                    table.ForeignKey(
                        name: "fk_package_items_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_package_items_categories_category_id",
                        column: x => x.category_id,
                        principalTable: "categories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_package_items_packages_package_id",
                        column: x => x.package_id,
                        principalTable: "packages",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_package_items_products_tracked_product_id",
                        column: x => x.tracked_product_id,
                        principalTable: "products",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_package_items_untracked_items_untracked_item_id",
                        column: x => x.untracked_item_id,
                        principalTable: "untracked_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.UpdateData(
                table: "pages",
                keyColumn: "id",
                keyValue: 1,
                column: "insert_date",
                value: new DateTime(2026, 11, 19, 20, 18, 5, 14, DateTimeKind.Utc).AddTicks(6712));

            migrationBuilder.UpdateData(
                table: "pages",
                keyColumn: "id",
                keyValue: 2,
                column: "insert_date",
                value: new DateTime(2026, 11, 19, 20, 18, 5, 14, DateTimeKind.Utc).AddTicks(8166));

            migrationBuilder.UpdateData(
                table: "pages",
                keyColumn: "id",
                keyValue: 3,
                column: "insert_date",
                value: new DateTime(2026, 11, 19, 20, 18, 5, 14, DateTimeKind.Utc).AddTicks(8169));

            migrationBuilder.UpdateData(
                table: "pages",
                keyColumn: "id",
                keyValue: 4,
                column: "insert_date",
                value: new DateTime(2026, 11, 19, 20, 18, 5, 14, DateTimeKind.Utc).AddTicks(8170));

            migrationBuilder.UpdateData(
                table: "pages",
                keyColumn: "id",
                keyValue: 5,
                column: "insert_date",
                value: new DateTime(2026, 11, 19, 20, 18, 5, 14, DateTimeKind.Utc).AddTicks(8171));

            migrationBuilder.UpdateData(
                table: "pages",
                keyColumn: "id",
                keyValue: 6,
                column: "insert_date",
                value: new DateTime(2026, 11, 19, 20, 18, 5, 14, DateTimeKind.Utc).AddTicks(8172));

            migrationBuilder.UpdateData(
                table: "pages",
                keyColumn: "id",
                keyValue: 7,
                column: "insert_date",
                value: new DateTime(2026, 11, 19, 20, 18, 5, 14, DateTimeKind.Utc).AddTicks(8173));

            migrationBuilder.UpdateData(
                table: "pages",
                keyColumn: "id",
                keyValue: 8,
                column: "insert_date",
                value: new DateTime(2026, 11, 19, 20, 18, 5, 14, DateTimeKind.Utc).AddTicks(8174));

            migrationBuilder.UpdateData(
                table: "pages",
                keyColumn: "id",
                keyValue: 9,
                column: "insert_date",
                value: new DateTime(2026, 11, 19, 20, 18, 5, 14, DateTimeKind.Utc).AddTicks(8176));

            migrationBuilder.UpdateData(
                table: "pages",
                keyColumn: "id",
                keyValue: 11,
                column: "insert_date",
                value: new DateTime(2026, 11, 19, 20, 18, 5, 14, DateTimeKind.Utc).AddTicks(8177));

            migrationBuilder.CreateIndex(
                name: "ix_warehouse_bins_is_deleted",
                table: "warehouse_bins",
                column: "is_deleted");

            migrationBuilder.CreateIndex(
                name: "ix_users_email",
                table: "users",
                column: "email",
                unique: true,
                filter: "email IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_user_page_permissions_is_deleted",
                table: "user_page_permissions",
                column: "is_deleted");

            migrationBuilder.CreateIndex(
                name: "ix_user_page_permissions_user_id_page_id_is_deleted",
                table: "user_page_permissions",
                columns: new[] { "user_id", "page_id", "is_deleted" });

            migrationBuilder.CreateIndex(
                name: "ix_user_groups_is_deleted",
                table: "user_groups",
                column: "is_deleted");

            migrationBuilder.CreateIndex(
                name: "ix_suppliers_is_deleted",
                table: "suppliers",
                column: "is_deleted");

            migrationBuilder.CreateIndex(
                name: "ix_product_states_is_deleted",
                table: "product_states",
                column: "is_deleted");

            migrationBuilder.CreateIndex(
                name: "ix_notifications_is_deleted",
                table: "notifications",
                column: "is_deleted");

            migrationBuilder.CreateIndex(
                name: "ix_notifications_is_read",
                table: "notifications",
                column: "is_read");

            migrationBuilder.CreateIndex(
                name: "ix_notifications_user_id_is_read_is_deleted",
                table: "notifications",
                columns: new[] { "user_id", "is_read", "is_deleted" });

            migrationBuilder.CreateIndex(
                name: "ix_inventories_branch_id_product_id",
                table: "inventories",
                columns: new[] { "branch_id", "product_id" });

            migrationBuilder.CreateIndex(
                name: "ix_inventories_is_deleted",
                table: "inventories",
                column: "is_deleted");

            migrationBuilder.CreateIndex(
                name: "ix_group_page_permissions_is_deleted",
                table: "group_page_permissions",
                column: "is_deleted");

            migrationBuilder.CreateIndex(
                name: "ix_departments_is_deleted",
                table: "departments",
                column: "is_deleted");

            migrationBuilder.CreateIndex(
                name: "ix_categories_is_deleted",
                table: "categories",
                column: "is_deleted");

            migrationBuilder.CreateIndex(
                name: "ix_package_items_branch_id",
                table: "package_items",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_package_items_category_id",
                table: "package_items",
                column: "category_id");

            migrationBuilder.CreateIndex(
                name: "ix_package_items_is_deleted",
                table: "package_items",
                column: "is_deleted");

            migrationBuilder.CreateIndex(
                name: "ix_package_items_package_id",
                table: "package_items",
                column: "package_id");

            migrationBuilder.CreateIndex(
                name: "ix_package_items_tracked_product_id",
                table: "package_items",
                column: "tracked_product_id");

            migrationBuilder.CreateIndex(
                name: "ix_package_items_untracked_item_id",
                table: "package_items",
                column: "untracked_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_packages_branch_id",
                table: "packages",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_packages_is_deleted",
                table: "packages",
                column: "is_deleted");

            migrationBuilder.CreateIndex(
                name: "ix_untracked_items_branch_id",
                table: "untracked_items",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_untracked_items_is_deleted",
                table: "untracked_items",
                column: "is_deleted");

            migrationBuilder.AddForeignKey(
                name: "fk_approval_configs_branches_branch_id",
                table: "approval_configs",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_categories_branches_branch_id",
                table: "categories",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_departments_branches_branch_id",
                table: "departments",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_group_page_permissions_branches_branch_id",
                table: "group_page_permissions",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_inventories_branches_branch_id",
                table: "inventories",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_notifications_branches_branch_id",
                table: "notifications",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_order_details_branches_branch_id",
                table: "order_details",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_orders_branches_branch_id",
                table: "orders",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_product_entry_request_items_branches_branch_id",
                table: "product_entry_request_items",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_product_entry_requests_branches_branch_id",
                table: "product_entry_requests",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_product_exit_request_items_branches_branch_id",
                table: "product_exit_request_items",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_product_exit_requests_branches_branch_id",
                table: "product_exit_requests",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_product_states_branches_branch_id",
                table: "product_states",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_suppliers_branches_branch_id",
                table: "suppliers",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_user_groups_branches_branch_id",
                table: "user_groups",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_user_page_permissions_branches_branch_id",
                table: "user_page_permissions",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_user_page_permissions_users_user_id",
                table: "user_page_permissions",
                column: "user_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_warehouse_bins_branches_branch_id",
                table: "warehouse_bins",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_warehouse_bins_departments_department_id",
                table: "warehouse_bins",
                column: "department_id",
                principalTable: "departments",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_approval_configs_branches_branch_id",
                table: "approval_configs");

            migrationBuilder.DropForeignKey(
                name: "fk_categories_branches_branch_id",
                table: "categories");

            migrationBuilder.DropForeignKey(
                name: "fk_departments_branches_branch_id",
                table: "departments");

            migrationBuilder.DropForeignKey(
                name: "fk_group_page_permissions_branches_branch_id",
                table: "group_page_permissions");

            migrationBuilder.DropForeignKey(
                name: "fk_inventories_branches_branch_id",
                table: "inventories");

            migrationBuilder.DropForeignKey(
                name: "fk_notifications_branches_branch_id",
                table: "notifications");

            migrationBuilder.DropForeignKey(
                name: "fk_order_details_branches_branch_id",
                table: "order_details");

            migrationBuilder.DropForeignKey(
                name: "fk_orders_branches_branch_id",
                table: "orders");

            migrationBuilder.DropForeignKey(
                name: "fk_product_entry_request_items_branches_branch_id",
                table: "product_entry_request_items");

            migrationBuilder.DropForeignKey(
                name: "fk_product_entry_requests_branches_branch_id",
                table: "product_entry_requests");

            migrationBuilder.DropForeignKey(
                name: "fk_product_exit_request_items_branches_branch_id",
                table: "product_exit_request_items");

            migrationBuilder.DropForeignKey(
                name: "fk_product_exit_requests_branches_branch_id",
                table: "product_exit_requests");

            migrationBuilder.DropForeignKey(
                name: "fk_product_states_branches_branch_id",
                table: "product_states");

            migrationBuilder.DropForeignKey(
                name: "fk_suppliers_branches_branch_id",
                table: "suppliers");

            migrationBuilder.DropForeignKey(
                name: "fk_user_groups_branches_branch_id",
                table: "user_groups");

            migrationBuilder.DropForeignKey(
                name: "fk_user_page_permissions_branches_branch_id",
                table: "user_page_permissions");

            migrationBuilder.DropForeignKey(
                name: "fk_user_page_permissions_users_user_id",
                table: "user_page_permissions");

            migrationBuilder.DropForeignKey(
                name: "fk_warehouse_bins_branches_branch_id",
                table: "warehouse_bins");

            migrationBuilder.DropForeignKey(
                name: "fk_warehouse_bins_departments_department_id",
                table: "warehouse_bins");

            migrationBuilder.DropTable(
                name: "package_items");

            migrationBuilder.DropTable(
                name: "packages");

            migrationBuilder.DropTable(
                name: "untracked_items");

            migrationBuilder.DropIndex(
                name: "ix_warehouse_bins_is_deleted",
                table: "warehouse_bins");

            migrationBuilder.DropIndex(
                name: "ix_users_email",
                table: "users");

            migrationBuilder.DropIndex(
                name: "ix_user_page_permissions_is_deleted",
                table: "user_page_permissions");

            migrationBuilder.DropIndex(
                name: "ix_user_page_permissions_user_id_page_id_is_deleted",
                table: "user_page_permissions");

            migrationBuilder.DropIndex(
                name: "ix_user_groups_is_deleted",
                table: "user_groups");

            migrationBuilder.DropIndex(
                name: "ix_suppliers_is_deleted",
                table: "suppliers");

            migrationBuilder.DropIndex(
                name: "ix_product_states_is_deleted",
                table: "product_states");

            migrationBuilder.DropIndex(
                name: "ix_notifications_is_deleted",
                table: "notifications");

            migrationBuilder.DropIndex(
                name: "ix_notifications_is_read",
                table: "notifications");

            migrationBuilder.DropIndex(
                name: "ix_notifications_user_id_is_read_is_deleted",
                table: "notifications");

            migrationBuilder.DropIndex(
                name: "ix_inventories_branch_id_product_id",
                table: "inventories");

            migrationBuilder.DropIndex(
                name: "ix_inventories_is_deleted",
                table: "inventories");

            migrationBuilder.DropIndex(
                name: "ix_group_page_permissions_is_deleted",
                table: "group_page_permissions");

            migrationBuilder.DropIndex(
                name: "ix_departments_is_deleted",
                table: "departments");

            migrationBuilder.DropIndex(
                name: "ix_categories_is_deleted",
                table: "categories");

            migrationBuilder.DropColumn(
                name: "job_title",
                table: "users");

            migrationBuilder.DropColumn(
                name: "phone_number",
                table: "users");

            migrationBuilder.DropColumn(
                name: "approval_trail",
                table: "product_exit_requests");

            migrationBuilder.DropColumn(
                name: "current_step",
                table: "product_exit_requests");

            migrationBuilder.DropColumn(
                name: "is_requester_confirmed",
                table: "product_exit_requests");

            migrationBuilder.DropColumn(
                name: "requester_confirmed_date",
                table: "product_exit_requests");

            migrationBuilder.DropColumn(
                name: "is_untracked",
                table: "product_exit_request_items");

            migrationBuilder.DropColumn(
                name: "package_id",
                table: "product_exit_request_items");

            migrationBuilder.DropColumn(
                name: "package_name",
                table: "product_exit_request_items");

            migrationBuilder.DropColumn(
                name: "untracked_item_name",
                table: "product_exit_request_items");

            migrationBuilder.DropColumn(
                name: "approval_trail",
                table: "product_entry_requests");

            migrationBuilder.DropColumn(
                name: "current_step",
                table: "product_entry_requests");

            migrationBuilder.DropColumn(
                name: "is_requester_confirmed",
                table: "product_entry_requests");

            migrationBuilder.DropColumn(
                name: "requester_confirmed_date",
                table: "product_entry_requests");

            migrationBuilder.DropColumn(
                name: "color_hex",
                table: "approval_configs");

            migrationBuilder.DropColumn(
                name: "step_name",
                table: "approval_configs");

            migrationBuilder.DropColumn(
                name: "step_order",
                table: "approval_configs");

            migrationBuilder.AlterColumn<int>(
                name: "department_id",
                table: "warehouse_bins",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "email",
                table: "users",
                type: "character varying(150)",
                maxLength: 150,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(150)",
                oldMaxLength: 150,
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "id",
                table: "users",
                type: "integer",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint")
                .OldAnnotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn);

            migrationBuilder.AlterColumn<int>(
                name: "user_id",
                table: "user_page_permissions",
                type: "integer",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint");

            migrationBuilder.AlterColumn<int>(
                name: "granted_by_user_id",
                table: "user_page_permissions",
                type: "integer",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "supervisor_id",
                table: "product_exit_requests",
                type: "integer",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "requested_by_user_id",
                table: "product_exit_requests",
                type: "integer",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint");

            migrationBuilder.AlterColumn<int>(
                name: "manager_id",
                table: "product_exit_requests",
                type: "integer",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "product_id",
                table: "product_exit_request_items",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "supervisor_id",
                table: "product_entry_requests",
                type: "integer",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "received_by_user_id",
                table: "product_entry_requests",
                type: "integer",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint");

            migrationBuilder.AlterColumn<int>(
                name: "manager_id",
                table: "product_entry_requests",
                type: "integer",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "user_id",
                table: "platform_audit_logs",
                type: "integer",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "user_id",
                table: "orders",
                type: "integer",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint");

            migrationBuilder.AlterColumn<int>(
                name: "user_id",
                table: "notifications",
                type: "integer",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint");

            migrationBuilder.AlterColumn<int>(
                name: "granted_by_user_id",
                table: "group_page_permissions",
                type: "integer",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);

            migrationBuilder.CreateTable(
                name: "compasses",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    branch_id = table.Column<int>(type: "integer", nullable: false),
                    department_id = table.Column<int>(type: "integer", nullable: true),
                    product_entry_request_id = table.Column<int>(type: "integer", nullable: true),
                    product_exit_request_id = table.Column<int>(type: "integer", nullable: true),
                    product_state_id = table.Column<int>(type: "integer", nullable: true),
                    delete_date = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    delete_user_code = table.Column<string>(type: "text", nullable: true),
                    exit_date = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    insert_date = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    insert_user_code = table.Column<string>(type: "text", nullable: true),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false),
                    last_update = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    notes = table.Column<string>(type: "text", nullable: true),
                    place = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    product_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    recipient_name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    serial_number = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    type = table.Column<int>(type: "integer", nullable: false),
                    update_user_code = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_compasses", x => x.id);
                    table.ForeignKey(
                        name: "fk_compasses_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_compasses_departments_department_id",
                        column: x => x.department_id,
                        principalTable: "departments",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_compasses_product_entry_requests_product_entry_request_id",
                        column: x => x.product_entry_request_id,
                        principalTable: "product_entry_requests",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_compasses_product_exit_requests_product_exit_request_id",
                        column: x => x.product_exit_request_id,
                        principalTable: "product_exit_requests",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_compasses_product_states_product_state_id",
                        column: x => x.product_state_id,
                        principalTable: "product_states",
                        principalColumn: "id");
                });

            migrationBuilder.UpdateData(
                table: "pages",
                keyColumn: "id",
                keyValue: 1,
                column: "insert_date",
                value: new DateTime(2026, 9, 19, 14, 40, 33, 529, DateTimeKind.Utc).AddTicks(3469));

            migrationBuilder.UpdateData(
                table: "pages",
                keyColumn: "id",
                keyValue: 2,
                column: "insert_date",
                value: new DateTime(2026, 9, 19, 14, 40, 33, 529, DateTimeKind.Utc).AddTicks(5671));

            migrationBuilder.UpdateData(
                table: "pages",
                keyColumn: "id",
                keyValue: 3,
                column: "insert_date",
                value: new DateTime(2026, 9, 19, 14, 40, 33, 529, DateTimeKind.Utc).AddTicks(5675));

            migrationBuilder.UpdateData(
                table: "pages",
                keyColumn: "id",
                keyValue: 4,
                column: "insert_date",
                value: new DateTime(2026, 9, 19, 14, 40, 33, 529, DateTimeKind.Utc).AddTicks(5677));

            migrationBuilder.UpdateData(
                table: "pages",
                keyColumn: "id",
                keyValue: 5,
                column: "insert_date",
                value: new DateTime(2026, 9, 19, 14, 40, 33, 529, DateTimeKind.Utc).AddTicks(5678));

            migrationBuilder.UpdateData(
                table: "pages",
                keyColumn: "id",
                keyValue: 6,
                column: "insert_date",
                value: new DateTime(2026, 9, 19, 14, 40, 33, 529, DateTimeKind.Utc).AddTicks(5680));

            migrationBuilder.UpdateData(
                table: "pages",
                keyColumn: "id",
                keyValue: 7,
                column: "insert_date",
                value: new DateTime(2026, 9, 19, 14, 40, 33, 529, DateTimeKind.Utc).AddTicks(5681));

            migrationBuilder.UpdateData(
                table: "pages",
                keyColumn: "id",
                keyValue: 8,
                column: "insert_date",
                value: new DateTime(2026, 9, 19, 14, 40, 33, 529, DateTimeKind.Utc).AddTicks(5683));

            migrationBuilder.UpdateData(
                table: "pages",
                keyColumn: "id",
                keyValue: 9,
                column: "insert_date",
                value: new DateTime(2026, 9, 19, 14, 40, 33, 529, DateTimeKind.Utc).AddTicks(5684));

            migrationBuilder.UpdateData(
                table: "pages",
                keyColumn: "id",
                keyValue: 11,
                column: "insert_date",
                value: new DateTime(2026, 9, 19, 14, 40, 33, 529, DateTimeKind.Utc).AddTicks(5686));

            migrationBuilder.CreateIndex(
                name: "ix_users_email",
                table: "users",
                column: "email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_compasses_branch_id",
                table: "compasses",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_compasses_department_id",
                table: "compasses",
                column: "department_id");

            migrationBuilder.CreateIndex(
                name: "ix_compasses_insert_date",
                table: "compasses",
                column: "insert_date");

            migrationBuilder.CreateIndex(
                name: "ix_compasses_product_entry_request_id",
                table: "compasses",
                column: "product_entry_request_id");

            migrationBuilder.CreateIndex(
                name: "ix_compasses_product_exit_request_id",
                table: "compasses",
                column: "product_exit_request_id");

            migrationBuilder.CreateIndex(
                name: "ix_compasses_product_state_id",
                table: "compasses",
                column: "product_state_id");

            migrationBuilder.AddForeignKey(
                name: "fk_approval_configs_branches_branch_id",
                table: "approval_configs",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_categories_branches_branch_id",
                table: "categories",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_departments_branches_branch_id",
                table: "departments",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_group_page_permissions_branches_branch_id",
                table: "group_page_permissions",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_inventories_branches_branch_id",
                table: "inventories",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_notifications_branches_branch_id",
                table: "notifications",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_order_details_branches_branch_id",
                table: "order_details",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_orders_branches_branch_id",
                table: "orders",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_product_entry_request_items_branches_branch_id",
                table: "product_entry_request_items",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_product_entry_requests_branches_branch_id",
                table: "product_entry_requests",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_product_exit_request_items_branches_branch_id",
                table: "product_exit_request_items",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_product_exit_requests_branches_branch_id",
                table: "product_exit_requests",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_product_states_branches_branch_id",
                table: "product_states",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_suppliers_branches_branch_id",
                table: "suppliers",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_user_groups_branches_branch_id",
                table: "user_groups",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_user_page_permissions_branches_branch_id",
                table: "user_page_permissions",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_user_page_permissions_users_user_id",
                table: "user_page_permissions",
                column: "user_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_warehouse_bins_branches_branch_id",
                table: "warehouse_bins",
                column: "branch_id",
                principalTable: "branches",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_warehouse_bins_departments_department_id",
                table: "warehouse_bins",
                column: "department_id",
                principalTable: "departments",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
