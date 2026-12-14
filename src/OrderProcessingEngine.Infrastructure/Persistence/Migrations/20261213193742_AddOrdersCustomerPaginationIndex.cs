using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OrderProcessingEngine.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOrdersCustomerPaginationIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_orders_customer_id_created_at_utc_id_desc",
                table: "orders",
                columns: new[] { "customer_id", "created_at_utc", "id" },
                descending: new[] { false, true, true });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_orders_customer_id_created_at_utc_id_desc",
                table: "orders");
        }
    }
}
