using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OrderProcessingEngine.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTraceIdToOutbox : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_outbox_messages_processed_on_utc",
                table: "outbox_messages");

            migrationBuilder.AddColumn<string>(
                name: "TraceId",
                table: "outbox_messages",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "orders",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.CreateIndex(
                name: "ix_outbox_messages_processed_on_utc",
                table: "outbox_messages",
                column: "processed_on_utc",
                filter: "processed_on_utc IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_outbox_messages_processed_on_utc",
                table: "outbox_messages");

            migrationBuilder.DropColumn(
                name: "TraceId",
                table: "outbox_messages");

            migrationBuilder.DropColumn(
                name: "xmin",
                table: "orders");

            migrationBuilder.CreateIndex(
                name: "ix_outbox_messages_processed_on_utc",
                table: "outbox_messages",
                column: "processed_on_utc");
        }
    }
}
