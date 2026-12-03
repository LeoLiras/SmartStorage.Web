using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartStorage_API.Migrations
{
    /// <inheritdoc />
    public partial class AddCompany : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Company",
                schema: "dbo",
                columns: table => new
                {
                    ComId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ComName = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    ComCnpj = table.Column<string>(type: "nvarchar(14)", maxLength: 14, nullable: false),
                    ComDateRegister = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ComActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Company", x => x.ComId);
                });

            migrationBuilder.InsertData(
                schema: "dbo",
                table: "Company",
                columns: new[] { "ComId", "ComActive", "ComCnpj", "ComDateRegister", "ComName" },
                values: new object[] { 1, true, "11222333000181", new DateTime(2026, 1, 5, 0, 0, 0, 0, DateTimeKind.Utc), "SmartStorage" });

            migrationBuilder.CreateIndex(
                name: "UQ_Company_cnpj",
                schema: "dbo",
                table: "Company",
                column: "ComCnpj",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Company",
                schema: "dbo");
        }
    }
}
