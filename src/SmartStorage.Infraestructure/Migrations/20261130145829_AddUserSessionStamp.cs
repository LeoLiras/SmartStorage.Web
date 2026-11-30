using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartStorage_API.Migrations
{
    /// <inheritdoc />
    public partial class AddUserSessionStamp : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "UseActive",
                schema: "dbo",
                table: "User",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UseSessionStamp",
                schema: "dbo",
                table: "User",
                type: "uniqueidentifier",
                nullable: false,
                defaultValueSql: "NEWID()");

            migrationBuilder.UpdateData(
                schema: "dbo",
                table: "User",
                keyColumn: "id",
                keyValue: 1L,
                columns: new[] { "UseActive", "UseSessionStamp" },
                values: new object[] { true, new Guid("5b0c6f0e-3a1d-4c8e-9f27-1d6e8a4b7c01") });

            migrationBuilder.UpdateData(
                schema: "dbo",
                table: "User",
                keyColumn: "id",
                keyValue: 2L,
                columns: new[] { "UseActive", "UseSessionStamp" },
                values: new object[] { true, new Guid("9e4a2d7b-6c3f-4b15-8a90-2f7c1e5d3b02") });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "UseActive",
                schema: "dbo",
                table: "User");

            migrationBuilder.DropColumn(
                name: "UseSessionStamp",
                schema: "dbo",
                table: "User");
        }
    }
}
