using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using SmartStorage.Infraestructure.Context;
using SmartStorage.Shared.Enum;
using SmartStorage_API.Migrations;
using SmartStorage_Shared.Model;

namespace SmartStorage.API.Tests;

/// <summary>
/// O e-mail do usuário e os links enviados por e-mail (#29): o que a T-29.01 põe no banco.
/// </summary>
public class EmailDoUsuarioTests
{
    private static IModel Modelo()
    {
        using var context = new SmartStorageContextFactory().CreateDbContext(Array.Empty<string>());

        return context.GetService<IDesignTimeModel>().Model;
    }

    [Fact]
    public void Email_e_opcional_e_unico_no_sistema_todo_sem_contar_os_vazios()
    {
        var usuario = Modelo().FindEntityType(typeof(User));
        var email = usuario.FindProperty(nameof(User.UseEmail));

        Assert.True(email.IsNullable);
        Assert.Equal(254, email.GetMaxLength());

        // Só o e-mail, sem a empresa: o mesmo endereço não serve a duas empresas.
        var indice = usuario.GetIndexes().Single(i => i.GetDatabaseName() == "UQ_User_email");
        Assert.True(indice.IsUnique);
        Assert.Equal(new[] { nameof(User.UseEmail) }, indice.Properties.Select(p => p.Name));
        Assert.Equal("[UseEmail] IS NOT NULL", indice.GetFilter());
    }

    [Fact]
    public void Usuario_novo_nasce_com_o_email_nao_confirmado()
    {
        var usuario = new User();

        Assert.Null(usuario.UseEmail);
        Assert.False(usuario.UseEmailConfirmed);
        Assert.Null(usuario.UseEmailConfirmedAt);
    }

    [Fact]
    public void Link_guarda_so_o_hash_unico_e_sai_junto_com_o_usuario()
    {
        var token = Modelo().FindEntityType(typeof(UserToken));
        var hash = token.FindProperty(nameof(UserToken.UtkHash));

        Assert.Equal("char(64)", hash.GetColumnType());
        Assert.True(token.GetIndexes().Single(i => i.GetDatabaseName() == "UQ_UserToken_hash").IsUnique);
        Assert.True(token.FindProperty(nameof(UserToken.UtkUsedAt)).IsNullable);

        var usuario = Assert.Single(token.GetForeignKeys());
        Assert.Equal(typeof(User), usuario.PrincipalEntityType.ClrType);
        Assert.Equal(DeleteBehavior.Cascade, usuario.DeleteBehavior);

        Assert.Equal("[UtkType] IN (0, 1)", token.GetCheckConstraints().Single().Sql);
        Assert.Equal(new byte[] { 0, 1 }, Enum.GetValues<TipoTokenUsuario>().Select(t => (byte)t));
    }

    [Fact]
    public void Migration_deixa_os_usuarios_antigos_sem_email_e_nao_confirmados()
    {
        var colunas = new AddUserEmail().UpOperations.OfType<AddColumnOperation>().ToDictionary(c => c.Name);

        Assert.True(colunas[nameof(User.UseEmail)].IsNullable);
        Assert.Null(colunas[nameof(User.UseEmail)].DefaultValue);
        Assert.Equal(false, colunas[nameof(User.UseEmailConfirmed)].DefaultValue);
        Assert.True(colunas[nameof(User.UseEmailConfirmedAt)].IsNullable);
        Assert.Null(colunas[nameof(User.UseEmailConfirmedAt)].DefaultValue);
    }

    [Fact]
    public void Migration_so_poe_email_confirmado_nos_tres_usuarios_do_seed()
    {
        var atualizados = new AddUserEmail().UpOperations.OfType<UpdateDataOperation>().ToList();

        Assert.Equal(new object[] { 1L, 2L, "admingeral" }, atualizados.Select(u => u.KeyValues[0, 0]));
        Assert.All(atualizados, u =>
        {
            Assert.Equal("User", u.Table);
            Assert.Equal(new[] { nameof(User.UseEmail), nameof(User.UseEmailConfirmed), nameof(User.UseEmailConfirmedAt) }, u.Columns);
            Assert.EndsWith("@example.com", (string)u.Values[0, 0]);
            Assert.Equal(true, u.Values[0, 1]);
            Assert.NotNull(u.Values[0, 2]);
        });
    }

    [Fact]
    public void Seed_traz_os_usuarios_com_email_confirmado()
    {
        var usuarios = Modelo().FindEntityType(typeof(User)).GetSeedData().ToList();

        Assert.Equal(new[] { "admin@example.com", "usuario@example.com" }, usuarios.Select(u => u[nameof(User.UseEmail)]));
        Assert.All(usuarios, u =>
        {
            Assert.Equal(true, u[nameof(User.UseEmailConfirmed)]);
            Assert.NotNull(u[nameof(User.UseEmailConfirmedAt)]);
        });
    }
}
