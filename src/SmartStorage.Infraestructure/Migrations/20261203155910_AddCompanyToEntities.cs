using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartStorage_API.Migrations
{
    /// <summary>
    /// Liga as entidades raiz à empresa. A coluna entra anulável, recebe a empresa padrão
    /// (ComId 1, do seed) em todas as linhas e só então vira NOT NULL com FK: entrar já NOT
    /// NULL deixaria a cargo do padrão da coluna preencher o que existe, e uma linha
    /// esquecida apareceria só como violação de FK no fim. O padrão 1 da coluna é provisório,
    /// até o SaveChanges preencher o ComId pela empresa do token.
    /// </summary>
    public partial class AddCompanyToEntities : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UQ_Product_codigo",
                schema: "dbo",
                table: "Product");

            migrationBuilder.DropIndex(
                name: "UQ_Invoice_chave",
                schema: "dbo",
                table: "Invoice");

            AddNullableColumn(migrationBuilder, "User", "UseComId");
            AddNullableColumn(migrationBuilder, "Product", "ProComId");
            AddNullableColumn(migrationBuilder, "Shelf", "SheComId");
            AddNullableColumn(migrationBuilder, "Employee", "EmpComId");
            AddNullableColumn(migrationBuilder, "Invoice", "InvComId");

            migrationBuilder.Sql("UPDATE dbo.[User] SET UseComId = 1 WHERE UseComId IS NULL");
            migrationBuilder.Sql("UPDATE dbo.Product SET ProComId = 1 WHERE ProComId IS NULL");
            migrationBuilder.Sql("UPDATE dbo.Shelf SET SheComId = 1 WHERE SheComId IS NULL");
            migrationBuilder.Sql("UPDATE dbo.Employee SET EmpComId = 1 WHERE EmpComId IS NULL");
            migrationBuilder.Sql("UPDATE dbo.Invoice SET InvComId = 1 WHERE InvComId IS NULL");

            MakeRequired(migrationBuilder, "User", "UseComId");
            MakeRequired(migrationBuilder, "Product", "ProComId");
            MakeRequired(migrationBuilder, "Shelf", "SheComId");
            MakeRequired(migrationBuilder, "Employee", "EmpComId");
            MakeRequired(migrationBuilder, "Invoice", "InvComId");

            migrationBuilder.CreateIndex(
                name: "IX_User_companyId",
                schema: "dbo",
                table: "User",
                column: "UseComId");

            migrationBuilder.CreateIndex(
                name: "IX_Shelf_companyId",
                schema: "dbo",
                table: "Shelf",
                column: "SheComId");

            migrationBuilder.CreateIndex(
                name: "IX_Employee_companyId",
                schema: "dbo",
                table: "Employee",
                column: "EmpComId");

            migrationBuilder.CreateIndex(
                name: "UQ_Product_codigo",
                schema: "dbo",
                table: "Product",
                columns: new[] { "ProComId", "ProCodigo" },
                unique: true,
                filter: "[ProCodigo] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_Invoice_chave",
                schema: "dbo",
                table: "Invoice",
                columns: new[] { "InvComId", "InvChave" },
                unique: true);

            AddCompanyForeignKey(migrationBuilder, "User", "UseComId");
            AddCompanyForeignKey(migrationBuilder, "Product", "ProComId");
            AddCompanyForeignKey(migrationBuilder, "Shelf", "SheComId");
            AddCompanyForeignKey(migrationBuilder, "Employee", "EmpComId");
            AddCompanyForeignKey(migrationBuilder, "Invoice", "InvComId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var (table, column) in Columns)
                migrationBuilder.DropForeignKey(
                    name: $"FK_{table}_Company_{column}",
                    schema: "dbo",
                    table: table);

            migrationBuilder.DropIndex(
                name: "IX_User_companyId",
                schema: "dbo",
                table: "User");

            migrationBuilder.DropIndex(
                name: "IX_Shelf_companyId",
                schema: "dbo",
                table: "Shelf");

            migrationBuilder.DropIndex(
                name: "IX_Employee_companyId",
                schema: "dbo",
                table: "Employee");

            migrationBuilder.DropIndex(
                name: "UQ_Product_codigo",
                schema: "dbo",
                table: "Product");

            migrationBuilder.DropIndex(
                name: "UQ_Invoice_chave",
                schema: "dbo",
                table: "Invoice");

            foreach (var (table, column) in Columns)
                migrationBuilder.DropColumn(
                    name: column,
                    schema: "dbo",
                    table: table);

            migrationBuilder.CreateIndex(
                name: "UQ_Product_codigo",
                schema: "dbo",
                table: "Product",
                column: "ProCodigo",
                unique: true,
                filter: "[ProCodigo] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_Invoice_chave",
                schema: "dbo",
                table: "Invoice",
                column: "InvChave",
                unique: true);
        }

        private static readonly (string Table, string Column)[] Columns =
        [
            ("User", "UseComId"),
            ("Product", "ProComId"),
            ("Shelf", "SheComId"),
            ("Employee", "EmpComId"),
            ("Invoice", "InvComId")
        ];

        private static void AddNullableColumn(MigrationBuilder migrationBuilder, string table, string column)
            => migrationBuilder.AddColumn<int>(
                name: column,
                schema: "dbo",
                table: table,
                type: "int",
                nullable: true);

        private static void MakeRequired(MigrationBuilder migrationBuilder, string table, string column)
            => migrationBuilder.AlterColumn<int>(
                name: column,
                schema: "dbo",
                table: table,
                type: "int",
                nullable: false,
                defaultValue: 1,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

        private static void AddCompanyForeignKey(MigrationBuilder migrationBuilder, string table, string column)
            => migrationBuilder.AddForeignKey(
                name: $"FK_{table}_Company_{column}",
                schema: "dbo",
                table: table,
                column: column,
                principalSchema: "dbo",
                principalTable: "Company",
                principalColumn: "ComId",
                onDelete: ReferentialAction.Restrict);
    }
}
