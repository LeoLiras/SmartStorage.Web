using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartStorage_API.Migrations
{
    /// <inheritdoc />
    public partial class AddUserPendingEmail : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "UsePendingEmail",
                schema: "dbo",
                table: "User",
                type: "nvarchar(254)",
                maxLength: 254,
                nullable: true);

            migrationBuilder.UpdateData(
                schema: "dbo",
                table: "User",
                keyColumn: "id",
                keyValue: 1L,
                column: "UsePendingEmail",
                value: null);

            migrationBuilder.UpdateData(
                schema: "dbo",
                table: "User",
                keyColumn: "id",
                keyValue: 2L,
                column: "UsePendingEmail",
                value: null);

            migrationBuilder.CreateIndex(
                name: "UQ_User_pending_email",
                schema: "dbo",
                table: "User",
                column: "UsePendingEmail",
                unique: true,
                filter: "[UsePendingEmail] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UQ_User_pending_email",
                schema: "dbo",
                table: "User");

            migrationBuilder.DropColumn(
                name: "UsePendingEmail",
                schema: "dbo",
                table: "User");
        }
    }
}
