using Microsoft.EntityFrameworkCore;
using SmartStorage.Shared.Auth;
using SmartStorage_API.Model.Context.Seed;
using SmartStorage_Shared.Model;

namespace SmartStorage_API.Model.Context;

public partial class SmartStorageContext : DbContext
{
    public SmartStorageContext()
    {
    }

    public SmartStorageContext(DbContextOptions<SmartStorageContext> options)
        : base(options)
    {
    }

    public SmartStorageContext(DbContextOptions<SmartStorageContext> options, ICompanyContext companyContext)
        : base(options)
    {
        _companyContext = companyContext;
    }

    private readonly ICompanyContext _companyContext;

    // Lida a cada consulta, porque o EF põe no filtro o valor do contexto que executa. Sem
    // empresa (sem ICompanyContext ou fora de uma requisição autenticada), o filtro não casa
    // com linha nenhuma: na dúvida, nada aparece, em vez de tudo.
    private int? CompanyId => _companyContext?.CompanyId;

    public virtual DbSet<Company> Companies { get; set; }

    public virtual DbSet<Employee> Employees { get; set; }

    public virtual DbSet<Enter> Enters { get; set; }

    public virtual DbSet<Invoice> Invoices { get; set; }

    public virtual DbSet<InvoiceItem> InvoiceItems { get; set; }

    public virtual DbSet<Product> Products { get; set; }

    public virtual DbSet<ProductStockMovement> ProductStockMovements { get; set; }

    public virtual DbSet<Sale> Sales { get; set; }

    public virtual DbSet<Shelf> Shelves { get; set; }

    public virtual DbSet<User> Users { get; set; }

    public virtual DbSet<UserToken> UserTokens { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Company>(entity =>
        {
            entity.HasIndex(e => e.ComCnpj, "UQ_Company_cnpj").IsUnique();
        });

        modelBuilder.Entity<Employee>(entity =>
        {
            entity.HasIndex(e => e.EmpComId, "IX_Employee_companyId");


            entity.HasOne<Company>().WithMany().HasForeignKey(e => e.EmpComId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Enter>(entity =>
        {
            entity.HasIndex(e => e.EntProId, "IX_Enter_productId");

            entity.HasIndex(e => e.EntSheId, "IX_Enter_shelfId");

            entity.Property(p => p.EntPrice).HasPrecision(18, 2);

            entity.HasOne(d => d.Product).WithMany(p => p.Enters).HasForeignKey(d => d.EntProId);

            entity.HasOne(d => d.Shelf).WithMany(p => p.Enters).HasForeignKey(d => d.EntSheId);
        });

        modelBuilder.Entity<Product>(entity =>
        {
            entity.HasIndex(e => e.ProEmpId, "IX_Product_employeeId");

            entity.Property(p => p.ProVolume).HasPrecision(18, 3);

            entity.Property(p => p.ProPrecoInicial).HasPrecision(18, 2);

            entity.Property(p => p.ProCusto).HasPrecision(18, 4);

            entity.HasIndex(e => new { e.ProComId, e.ProCodigo }, "UQ_Product_codigo").IsUnique().HasFilter("[ProCodigo] IS NOT NULL");


            entity.HasOne<Company>().WithMany().HasForeignKey(e => e.ProComId).OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.Employee).WithMany(p => p.Products).HasForeignKey(d => d.ProEmpId);
        });

        modelBuilder.Entity<Invoice>(entity =>
        {
            entity.HasIndex(e => new { e.InvComId, e.InvChave }, "UQ_Invoice_chave").IsUnique();


            entity.HasOne<Company>().WithMany().HasForeignKey(e => e.InvComId).OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(e => e.InvUseId, "IX_Invoice_userId");

            entity.HasOne(d => d.User).WithMany().HasForeignKey(d => d.InvUseId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<InvoiceItem>(entity =>
        {
            entity.HasIndex(e => e.IniInvId, "IX_InvoiceItem_invoiceId");

            entity.HasIndex(e => e.IniProId, "IX_InvoiceItem_productId");

            entity.Property(p => p.IniQntdNota).HasPrecision(18, 4);

            entity.Property(p => p.IniValorTotal).HasPrecision(18, 2);

            entity.Property(p => p.IniCustoUnitario).HasPrecision(18, 4);

            entity.HasOne(d => d.Invoice).WithMany(p => p.Items).HasForeignKey(d => d.IniInvId).OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(d => d.Product).WithMany().HasForeignKey(d => d.IniProId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Shelf>(entity =>
        {
            entity.HasIndex(e => e.SheComId, "IX_Shelf_companyId");

            entity.Property(p => p.SheVolume).HasPrecision(18, 3);


            entity.HasOne<Company>().WithMany().HasForeignKey(e => e.SheComId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Sale>(entity =>
        {
            entity.HasIndex(e => e.SalEntId, "IX_Sale_enterId");

            entity.Property(p => p.SalPrice).HasPrecision(18, 2);

            entity.Property(p => p.SalCusto).HasPrecision(18, 4);

            entity.HasOne(d => d.Enter).WithMany(p => p.Sales).HasForeignKey(d => d.SalEntId);
        });

        modelBuilder.Entity<ProductStockMovement>(entity =>
        {
            entity.HasIndex(e => e.PsmProId, "IX_ProductStockMovement_productId");

            entity.HasIndex(e => e.PsmSheId, "IX_ProductStockMovement_shelfId");

            entity.HasIndex(e => e.PsmUseId, "IX_ProductStockMovement_userId");

            entity.Property(x => x.PsmType).HasConversion<byte>().IsRequired();

            entity.ToTable(t => t.HasCheckConstraint("CK_ProductStockMovement_Tipo", "[PsmType] IN (0, 1, 2, 3, 4, 5, 6)"));

            entity.HasOne(d => d.Product).WithMany().HasForeignKey(d => d.PsmProId).OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.Shelf).WithMany().HasForeignKey(d => d.PsmSheId).OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.User).WithMany().HasForeignKey(d => d.PsmUseId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<User>(entity =>
        {
            // O username continua único no sistema todo, e não por empresa: é por ele que o
            // login acha o usuário, antes de saber a empresa.
            entity.HasIndex(e => e.Username).IsUnique().HasDatabaseName("UQ_users_user_name");

            entity.HasIndex(e => e.UseComId, "IX_User_companyId");


            entity.HasOne<Company>().WithMany().HasForeignKey(e => e.UseComId).OnDelete(DeleteBehavior.Restrict);

            entity.Property(e => e.RefreshTokenExpiryTime).HasColumnName("UseRefreshTokenExpiryTime").HasColumnType("datetime2(6)").IsRequired(false);

            entity.Property(x => x.UseType).HasConversion<byte>().IsRequired();
            // O banco aceita o AdministradorGeral (2); quem impede um administrador de criar um
            // é a recusa no cadastro e na edição de usuário.
            entity.ToTable(t => t.HasCheckConstraint("CK_User_Tipo", "[UseType] IN (0, 1, 2)"));

            // O padrão no banco é o que deixa ativos os usuários que já existem quando a
            // coluna entra. O sentinela é true porque o EF omite do INSERT o valor igual ao
            // sentinela: com o false padrão, um usuário criado inativo viraria ativo.
            entity.Property(e => e.UseActive).HasDefaultValue(true).HasSentinel(true);

            // NEWID() é avaliado por linha, então cada usuário existente ganha o seu carimbo,
            // e um cadastro novo sem carimbo recebe um do banco.
            entity.Property(e => e.UseSessionStamp).HasDefaultValueSql("NEWID()");

            // Único no sistema todo, como o username, e não por empresa. Filtrado porque os
            // usuários de antes da #29 ficam sem e-mail, e o índice único aceitaria um só nulo.
            entity.HasIndex(e => e.UseEmail, "UQ_User_email").IsUnique().HasFilter("[UseEmail] IS NOT NULL");

            // Dois usuários não esperam a confirmação do mesmo endereço; o que bate com o e-mail
            // já confirmado de outro é barrado pelo UQ_User_email, na confirmação.
            entity.HasIndex(e => e.UsePendingEmail, "UQ_User_pending_email").IsUnique().HasFilter("[UsePendingEmail] IS NOT NULL");

            entity.Property(e => e.UseEmailConfirmedAt).HasColumnType("datetime2(6)");
        });

        modelBuilder.Entity<UserToken>(entity =>
        {
            // A busca do link é pelo hash, e o único garante que um hash leva a um usuário só.
            entity.HasIndex(e => e.UtkHash, "UQ_UserToken_hash").IsUnique();

            entity.HasIndex(e => e.UtkUseId, "IX_UserToken_userId");

            entity.Property(e => e.UtkHash).IsFixedLength().IsUnicode(false);

            entity.Property(e => e.UtkType).HasConversion<byte>();
            entity.ToTable(t => t.HasCheckConstraint("CK_UserToken_Tipo", "[UtkType] IN (0, 1)"));

            entity.Property(e => e.UtkCreatedAt).HasColumnType("datetime2(6)");
            entity.Property(e => e.UtkExpiresAt).HasColumnType("datetime2(6)");
            entity.Property(e => e.UtkUsedAt).HasColumnType("datetime2(6)");

            // O link não é histórico: sai junto com o usuário, para não impedir a exclusão.
            entity.HasOne<User>().WithMany().HasForeignKey(e => e.UtkUseId).OnDelete(DeleteBehavior.Cascade);
        });

        ApplyCompanyFilters(modelBuilder);

        modelBuilder.Seed();

        OnModelCreatingPartial(modelBuilder);
    }

    // Cada empresa só enxerga os próprios dados (RF-36). As entidades sem ComId pertencem à
    // empresa do produto. Só a busca de usuário pelo username, que é único no sistema todo e
    // roda antes de haver empresa na requisição (login, refresh e checagem da sessão), a do
    // usuário pelo e-mail no forgot-password, a do dono de um token de e-mail válido e a dos
    // administradores, para o administrador geral, usam IgnoreQueryFilters(); o
    // ConsultasSemFiltroDeEmpresaTests falha se surgir outra. O UserToken fica sem filtro: o
    // link é usado sem login, portanto sem empresa, e quem o acha precisa do token de 32 bytes
    // aleatórios.
    private void ApplyCompanyFilters(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>().HasQueryFilter(u => u.UseComId == CompanyId);
        modelBuilder.Entity<Product>().HasQueryFilter(p => p.ProComId == CompanyId);
        modelBuilder.Entity<Shelf>().HasQueryFilter(s => s.SheComId == CompanyId);
        modelBuilder.Entity<Employee>().HasQueryFilter(e => e.EmpComId == CompanyId);
        modelBuilder.Entity<Invoice>().HasQueryFilter(i => i.InvComId == CompanyId);

        modelBuilder.Entity<Enter>().HasQueryFilter(e => e.Product.ProComId == CompanyId);
        modelBuilder.Entity<Sale>().HasQueryFilter(s => s.Enter.Product.ProComId == CompanyId);
        modelBuilder.Entity<ProductStockMovement>().HasQueryFilter(m => m.Product.ProComId == CompanyId);
        modelBuilder.Entity<InvoiceItem>().HasQueryFilter(i => i.Product.ProComId == CompanyId);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        AssignCompanyToNewEntities();

        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        AssignCompanyToNewEntities();

        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private static readonly Dictionary<Type, string> CompanyColumns = new()
    {
        [typeof(User)] = nameof(User.UseComId),
        [typeof(Product)] = nameof(Product.ProComId),
        [typeof(Shelf)] = nameof(Shelf.SheComId),
        [typeof(Employee)] = nameof(Employee.EmpComId),
        [typeof(Invoice)] = nameof(Invoice.InvComId)
    };

    // A empresa de um registro novo é a do token (RN-32): nenhum VO de entrada tem o campo, então
    // o corpo da requisição não a escolhe. Só o ComId que veio sem valor é preenchido, para o
    // servidor poder criar de propósito numa outra empresa, como no cadastro de empresa. Sem
    // empresa na requisição a gravação falha, em vez de cair numa empresa qualquer.
    internal void AssignCompanyToNewEntities()
    {
        foreach (var entry in ChangeTracker.Entries().Where(e => e.State == EntityState.Added))
        {
            if (!CompanyColumns.TryGetValue(entry.Metadata.ClrType, out var column))
                continue;

            var companyId = entry.Property(column);

            if ((int)companyId.CurrentValue != 0)
                continue;

            companyId.CurrentValue = CompanyId
                ?? throw new InvalidOperationException(
                    $"{entry.Metadata.ClrType.Name} novo sem empresa: a requisição não tem empresa no token.");
        }
    }

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder);
}
