using Microsoft.EntityFrameworkCore;
using SmartStorage.Shared.Enum;
using SmartStorage_Shared.Model;

namespace SmartStorage_API.Model.Context.Seed;

/// <summary>
/// Carga inicial aplicada via HasData, ou seja, junto com as migrations. Como o
/// servico migrator roda antes das APIs subirem, um banco novo ja nasce com um
/// administrador e um estoque de exemplo.
///
/// Duas regras valem para tudo aqui: as chaves primarias sao explicitas e as
/// datas sao constantes. Qualquer valor calculado em tempo de execucao (um
/// DateTime.Now, por exemplo) faria o EF enxergar diferenca no modelo a cada
/// "migrations add" e gerar um UPDATE novo sem que nada tivesse mudado.
/// </summary>
internal static class SeedData
{
    private static readonly DateTime CadastroEmpresa = new(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime CadastroFuncionarios = new(2026, 1, 15, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime CadastroPrateleiras = new(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime CadastroProdutos = new(2026, 2, 20, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime DataEntrada = new(2026, 3, 10, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime ConfirmacaoEmails = new(2026, 12, 9, 0, 0, 0, DateTimeKind.Utc);

    // Fixos pelo mesmo motivo das datas. Conhecer o carimbo não permite forjar sessão:
    // o token continua precisando da assinatura.
    private static readonly Guid CarimboAdmin = new("5b0c6f0e-3a1d-4c8e-9f27-1d6e8a4b7c01");
    private static readonly Guid CarimboUsuario = new("9e4a2d7b-6c3f-4b15-8a90-2f7c1e5d3b02");

    internal static void Seed(this ModelBuilder modelBuilder)
    {
        modelBuilder.SeedCompanies();
        modelBuilder.SeedUsers();
        modelBuilder.SeedEmployees();
        modelBuilder.SeedShelves();
        modelBuilder.SeedProducts();
        modelBuilder.SeedEnters();
    }

    /// <summary>
    /// A empresa padrao recebe os dados que ja existem quando as empresas entram. O
    /// CNPJ e o 11.222.333/0001-81, de exemplo e com os digitos verificadores certos,
    /// para nao coincidir com uma empresa de verdade.
    /// </summary>
    private static void SeedCompanies(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Company>().HasData(
            new Company { ComId = Company.DefaultCompanyId, ComName = "SmartStorage", ComCnpj = "11222333000181", ComDateRegister = CadastroEmpresa, ComActive = true });
    }

    /// <summary>
    /// Usuarios iniciais: admin / admin123 (Administrador) e usuario / usuario123
    /// (Usuario), este ultimo para exercitar o que e barrado fora do papel de
    /// admin. As senhas vao gravadas ja com o hash produzido pelo
    /// Sha256PasswordHasher da AuthenticationAPI, que e um SHA-256 puro em
    /// hexadecimal - sem salt, portanto deterministico, o que e justamente o que
    /// permite fixar os valores aqui. O administrador geral nao esta aqui: ele entra
    /// pela migration SeedGeneralAdmin, para o id sair do banco, e o e-mail dele pela
    /// AddUserEmail. Os e-mails ja vem confirmados, para o roteiro entrar com eles.
    /// </summary>
    private static void SeedUsers(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>().HasData(
            new User
            {
                Id = 1,
                Username = "admin",
                FullName = "Administrador do Sistema",
                Password = "240be518fabd2724ddb6f04eeb1da5967448d7e831c08c8fa822809f74c720a9",
                UseComId = Company.DefaultCompanyId,
                UseType = TipoUsuario.Administrador,
                UseSessionStamp = CarimboAdmin,
                UseEmail = "admin@example.com",
                UseEmailConfirmed = true,
                UseEmailConfirmedAt = ConfirmacaoEmails
            },
            new User
            {
                Id = 2,
                Username = "usuario",
                FullName = "Usuario de Teste",
                Password = "dfa7a2273567dcd1efffb9a46308e91c20fa13c44c3441bc69cd6a7869b3f7fd",
                UseComId = Company.DefaultCompanyId,
                UseType = TipoUsuario.Usuario,
                UseSessionStamp = CarimboUsuario,
                UseEmail = "usuario@example.com",
                UseEmailConfirmed = true,
                UseEmailConfirmedAt = ConfirmacaoEmails
            });
    }

    private static void SeedEmployees(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Employee>().HasData(
            new Employee { EmpId = 1, EmpComId = Company.DefaultCompanyId, EmpName = "Ana Paula Ribeiro", EmpCpf = "52998224725", EmpRg = "MG1234567", EmpDateRegister = CadastroFuncionarios },
            new Employee { EmpId = 2, EmpComId = Company.DefaultCompanyId, EmpName = "Bruno Carvalho Lima", EmpCpf = "11144477735", EmpRg = "SP2345678", EmpDateRegister = CadastroFuncionarios },
            new Employee { EmpId = 3, EmpComId = Company.DefaultCompanyId, EmpName = "Carla Menezes Souza", EmpCpf = "39053344705", EmpRg = "RJ3456789", EmpDateRegister = CadastroFuncionarios },
            new Employee { EmpId = 4, EmpComId = Company.DefaultCompanyId, EmpName = "Diego Ferreira Alves", EmpCpf = "16899535009", EmpRg = "MG4567890", EmpDateRegister = CadastroFuncionarios },
            new Employee { EmpId = 5, EmpComId = Company.DefaultCompanyId, EmpName = "Eduarda Nogueira Pinto", EmpCpf = "40442820850", EmpRg = "SP5678901", EmpDateRegister = CadastroFuncionarios },
            new Employee { EmpId = 6, EmpComId = Company.DefaultCompanyId, EmpName = Employee.DefaultEmployeeName, EmpCpf = Employee.DefaultEmployeeCpf, EmpRg = Employee.DefaultEmployeeRg, EmpDateRegister = CadastroFuncionarios });
    }

    /// <summary>
    /// As dez prateleiras sao as categorias do estoque. Nem todas recebem
    /// produto no seed - as vazias existem para dar destino a cadastros novos.
    /// </summary>
    private static void SeedShelves(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Shelf>().HasData(
            new Shelf { SheId = 1, SheComId = Company.DefaultCompanyId, SheName = "Prateleira A1 - Ferramentas Elétricas", SheDataRegister = CadastroPrateleiras, SheVolume = 400m },
            new Shelf { SheId = 2, SheComId = Company.DefaultCompanyId, SheName = "Prateleira A2 - Ferramentas Manuais", SheDataRegister = CadastroPrateleiras, SheVolume = 400m },
            new Shelf { SheId = 3, SheComId = Company.DefaultCompanyId, SheName = "Prateleira B1 - Equipamentos de Proteção", SheDataRegister = CadastroPrateleiras, SheVolume = 300m },
            new Shelf { SheId = 4, SheComId = Company.DefaultCompanyId, SheName = "Prateleira B2 - Materiais Elétricos", SheDataRegister = CadastroPrateleiras, SheVolume = 300m },
            new Shelf { SheId = 5, SheComId = Company.DefaultCompanyId, SheName = "Prateleira C1 - Fixadores e Parafusos", SheDataRegister = CadastroPrateleiras, SheVolume = 300m },
            new Shelf { SheId = 6, SheComId = Company.DefaultCompanyId, SheName = "Prateleira C2 - Medição e Precisão", SheDataRegister = CadastroPrateleiras, SheVolume = 300m },
            new Shelf { SheId = 7, SheComId = Company.DefaultCompanyId, SheName = "Prateleira D1 - Pintura e Acabamento", SheDataRegister = CadastroPrateleiras, SheVolume = 300m },
            new Shelf { SheId = 8, SheComId = Company.DefaultCompanyId, SheName = "Prateleira D2 - Hidráulica", SheDataRegister = CadastroPrateleiras, SheVolume = 300m },
            new Shelf { SheId = 9, SheComId = Company.DefaultCompanyId, SheName = "Prateleira E1 - Jardinagem", SheDataRegister = CadastroPrateleiras, SheVolume = 300m },
            new Shelf { SheId = 10, SheComId = Company.DefaultCompanyId, SheName = "Prateleira E2 - Estoque Geral", SheDataRegister = CadastroPrateleiras, SheVolume = 800m });
    }

    private static void SeedProducts(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Product>().HasData(
            Produto(1, "Furadeira de Impacto 750W", "Furadeira de impacto com mandril de 13mm, velocidade variável e reversão.", 14, 1, 6.0m, 289.90m),
            Produto(2, "Parafusadeira sem Fio 12V", "Parafusadeira a bateria com duas velocidades, maleta e duas baterias de lítio.", 0, 1, 4.5m, 349.00m),
            Produto(3, "Serra Circular 1400W", "Serra circular com disco de 184mm e guia paralela para cortes retos.", 5, 2, 12.0m, 529.90m),
            Produto(4, "Martelo Unha 27mm", "Martelo com cabeça de aço forjado e cabo de fibra de vidro antiderrapante.", 0, 2, 1.5m, 45.50m),
            Produto(5, "Jogo de Chaves de Fenda", "Conjunto com seis chaves de fenda e philips com cabo emborrachado.", 15, 3, 1.2m, 79.90m),
            Produto(6, "Trena a Laser 40 Metros", "Medidor de distância a laser com precisão de 2mm e cálculo de área.", 0, 3, 0.8m, 219.00m),
            Produto(7, "Capacete de Segurança Branco", "Capacete de proteção classe B com carneira ajustável e certificado pelo CA.", 35, 4, 6.0m, 32.90m),
            Produto(8, "Luva de Proteção Nitrílica", "Par de luvas revestidas em nitrilo para manuseio de peças e ferramentas.", 50, 4, 0.3m, 12.40m),
            Produto(9, "Óculos de Proteção Incolor", "Óculos de segurança com lente antirrisco e proteção contra impactos.", 0, 5, 0.4m, 18.75m),
            Produto(10, "Fita Isolante 20 Metros", "Fita isolante antichama de 19mm por 20 metros para emendas elétricas.", 80, 5, 0.1m, 8.90m));
    }

    private static Product Produto(int id, string nome, string descricao, int quantidade, int funcionarioId, decimal volume, decimal precoInicial) => new()
    {
        ProId = id,
        ProComId = Company.DefaultCompanyId,
        ProName = nome,
        ProDescription = descricao,
        ProQntd = quantidade,
        ProVolume = volume,
        ProPrecoInicial = precoInicial,
        ProEmpId = funcionarioId,
        ProDateRegister = CadastroProdutos,
        ProImage = SeedImages.ForProduct(id)
    };

    /// <summary>
    /// Nao existe FK de produto para prateleira: quem liga os dois e o Enter, a
    /// entrada do produto no estoque. Sem estas linhas as prateleiras ficariam
    /// criadas mas vazias, e nenhum produto apareceria categorizado.
    /// </summary>
    private static void SeedEnters(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Enter>().HasData(
            Entrada(1, produto: 1, prateleira: 1, quantidade: 10, preco: 289.90m),
            Entrada(2, produto: 2, prateleira: 1, quantidade: 18, preco: 349.00m),
            Entrada(3, produto: 3, prateleira: 1, quantidade: 4, preco: 529.90m),
            Entrada(4, produto: 4, prateleira: 2, quantidade: 40, preco: 45.50m),
            Entrada(5, produto: 5, prateleira: 2, quantidade: 20, preco: 79.90m),
            Entrada(6, produto: 6, prateleira: 6, quantidade: 12, preco: 219.00m),
            Entrada(7, produto: 7, prateleira: 3, quantidade: 25, preco: 32.90m),
            Entrada(8, produto: 8, prateleira: 3, quantidade: 100, preco: 12.40m),
            Entrada(9, produto: 9, prateleira: 3, quantidade: 90, preco: 18.75m),
            Entrada(10, produto: 10, prateleira: 4, quantidade: 120, preco: 8.90m));
    }

    private static Enter Entrada(int id, int produto, int prateleira, int quantidade, decimal preco) => new()
    {
        EntId = id,
        EntProId = produto,
        EntSheId = prateleira,
        EntQntd = quantidade,
        EntPrice = preco,
        EntDateEnter = DataEntrada
    };
}
