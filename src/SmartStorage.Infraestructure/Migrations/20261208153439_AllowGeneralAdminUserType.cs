using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartStorage_API.Migrations
{
    /// <inheritdoc />
    public partial class AllowGeneralAdminUserType : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_User_Tipo",
                schema: "dbo",
                table: "User");

            migrationBuilder.AddCheckConstraint(
                name: "CK_User_Tipo",
                schema: "dbo",
                table: "User",
                sql: "[UseType] IN (0, 1, 2)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_User_Tipo",
                schema: "dbo",
                table: "User");

            migrationBuilder.AddCheckConstraint(
                name: "CK_User_Tipo",
                schema: "dbo",
                table: "User",
                sql: "[UseType] IN (0, 1)");
        }
    }
}
