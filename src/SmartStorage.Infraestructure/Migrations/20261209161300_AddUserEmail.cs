using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartStorage_API.Migrations
{
    /// <inheritdoc />
    public partial class AddUserEmail : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "UseEmail",
                schema: "dbo",
                table: "User",
                type: "nvarchar(254)",
                maxLength: 254,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "UseEmailConfirmed",
                schema: "dbo",
                table: "User",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "UseEmailConfirmedAt",
                schema: "dbo",
                table: "User",
                type: "datetime2(6)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "UserToken",
                schema: "dbo",
                columns: table => new
                {
                    UtkId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UtkUseId = table.Column<long>(type: "bigint", nullable: false),
                    UtkType = table.Column<byte>(type: "tinyint", nullable: false),
                    UtkHash = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false),
                    UtkCreatedAt = table.Column<DateTime>(type: "datetime2(6)", nullable: false),
                    UtkExpiresAt = table.Column<DateTime>(type: "datetime2(6)", nullable: false),
                    UtkUsedAt = table.Column<DateTime>(type: "datetime2(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserToken", x => x.UtkId);
                    table.CheckConstraint("CK_UserToken_Tipo", "[UtkType] IN (0, 1)");
                    table.ForeignKey(
                        name: "FK_UserToken_User_UtkUseId",
                        column: x => x.UtkUseId,
                        principalSchema: "dbo",
                        principalTable: "User",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.UpdateData(
                schema: "dbo",
                table: "User",
                keyColumn: "id",
                keyValue: 1L,
                columns: new[] { "UseEmail", "UseEmailConfirmed", "UseEmailConfirmedAt" },
                values: new object[] { "admin@example.com", true, new DateTime(2026, 12, 9, 0, 0, 0, 0, DateTimeKind.Utc) });

            migrationBuilder.UpdateData(
                schema: "dbo",
                table: "User",
                keyColumn: "id",
                keyValue: 2L,
                columns: new[] { "UseEmail", "UseEmailConfirmed", "UseEmailConfirmedAt" },
                values: new object[] { "usuario@example.com", true, new DateTime(2026, 12, 9, 0, 0, 0, 0, DateTimeKind.Utc) });

            // Escrito à mão, pelo username: o administrador geral entrou fora do HasData, pela
            // SeedGeneralAdmin, então não tem id fixo para o EF gerar este UPDATE.
            migrationBuilder.UpdateData(
                schema: "dbo",
                table: "User",
                keyColumn: "UseUsername",
                keyValue: "admingeral",
                columns: new[] { "UseEmail", "UseEmailConfirmed", "UseEmailConfirmedAt" },
                values: new object[] { "admingeral@example.com", true, new DateTime(2026, 12, 9, 0, 0, 0, 0, DateTimeKind.Utc) });

            migrationBuilder.CreateIndex(
                name: "UQ_User_email",
                schema: "dbo",
                table: "User",
                column: "UseEmail",
                unique: true,
                filter: "[UseEmail] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_UserToken_userId",
                schema: "dbo",
                table: "UserToken",
                column: "UtkUseId");

            migrationBuilder.CreateIndex(
                name: "UQ_UserToken_hash",
                schema: "dbo",
                table: "UserToken",
                column: "UtkHash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "UserToken",
                schema: "dbo");

            migrationBuilder.DropIndex(
                name: "UQ_User_email",
                schema: "dbo",
                table: "User");

            migrationBuilder.DropColumn(
                name: "UseEmail",
                schema: "dbo",
                table: "User");

            migrationBuilder.DropColumn(
                name: "UseEmailConfirmed",
                schema: "dbo",
                table: "User");

            migrationBuilder.DropColumn(
                name: "UseEmailConfirmedAt",
                schema: "dbo",
                table: "User");
        }
    }
}
