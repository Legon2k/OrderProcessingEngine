using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OrderProcessingEngine.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOrdersKeysetPaginationIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_orders_created_at_utc_id_desc",
                table: "orders",
                columns: new[] { "created_at_utc", "id" },
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "ix_orders_status_created_at_utc_id_desc",
                table: "orders",
                columns: new[] { "status", "created_at_utc", "id" },
                descending: new[] { false, true, true });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_orders_created_at_utc_id_desc",
                table: "orders");

            migrationBuilder.DropIndex(
                name: "ix_orders_status_created_at_utc_id_desc",
                table: "orders");
        }
    }
}
