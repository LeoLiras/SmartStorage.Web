using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartStorage_API.Migrations
{
    /// <inheritdoc />
    public partial class SeedGeneralAdmin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Escrita à mão, fora do HasData, para o id sair do IDENTITY: o HasData exige um fixo,
            // que colidiria com o de um usuário já cadastrado num banco em uso.
            migrationBuilder.InsertData(
                schema: "dbo",
                table: "User",
                columns: new[] { "UseComId", "UseFullName", "UsePassword", "UseType", "UseUsername" },
                values: new object[] { 1, "Administrador Geral", "3e6dac93b77acbc948535fb7bafeda413cc686b24c76dec525c5ab260e0243ea", (byte)2, "admingeral" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                schema: "dbo",
                table: "User",
                keyColumn: "UseUsername",
                keyValue: "admingeral");
        }
    }
}
