# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Visão geral

SmartStorage é um sistema de gestão de estoque em .NET 10 dividido em microsserviços, com front Blazor WebAssembly, gateway Ocelot, SQL Server, RabbitMQ e Docker Compose. O README na raiz descreve o produto e como subir tudo; este arquivo cobre o que só se descobre lendo o código.

**A raiz do repositório não é a raiz da solution.** O `docker-compose.yml`, o `.env` e o `README.md` ficam na raiz; todos os projetos e a `SmartStorageWeb.sln` ficam em `src/`, e os testes fim a fim em `tests/`. A API core é `src/SmartStorage.API/` (`SmartStorage.API.csproj`). Todo `context` de build no compose é `./src`.

## Comandos

```bash
# Stack completo (baixa as imagens de hub.docker.com/u/lelep0)
docker compose up -d
docker compose up -d --build          # buildar localmente em vez de baixar
docker compose logs -f <serviço>

# Build da solution
dotnet build src/SmartStorageWeb.sln -c Release

# Rodar um serviço isolado (a partir de src/)
dotnet run --project SmartStorage.API/SmartStorage.API.csproj
```

A verificação tem duas camadas, e elas cobrem coisas diferentes de propósito.

### Testes de componente (`dotnet test`)

`SmartStorage.Blazor.Tests` usa bUnit e NSubstitute para renderizar as telas e afirmar sobre o **JSON que o Blazor serializa**, com os serviços reais sobre um `HttpMessageHandler` falso (`ApiFalsa`, que também entrega um `HttpClient` pronto em `Cliente()`). É a camada que pega bug de front, que o roteiro de API não vê.

Três atritos do bUnit 2 com MudBlazor, já resolvidos em `RegistroDeVendaTests` e que vale copiar ao escrever teste novo: o contexto é `BunitContext` (não `TestContext`) e a autorização é `AddAuthorization()` (não `AddTestAuthorization()`); toda tela com `MudDatePicker` exige um `MudPopoverProvider` na árvore, que **não** pode ser wrapper por não ter `ChildContent` — renderize os dois como irmãos num mesmo fragmento; e a classe de teste precisa de `IAsyncLifetime`, senão o descarte síncrono estoura em `MudBlazor.PointerEventsNoneService`, que só implementa `IAsyncDisposable`.

### Testes de unidade da API (`dotnet test`)

`SmartStorage.API.Tests` (xUnit, sem banco) cobre o que é função pura na API core: a leitura do XML da NF-e em `NfeXmlReader` (cabeçalho, itens, `SEM GTIN`, dígito verificador do GTIN, modelo 65 e arquivo que não é NF-e), o custo médio de `InvoiceBusinessImplementation.AverageCost`, a conferência de imagem em `ProductImagePolicy`, o limite da data da venda em `SaleDatePolicy` e a recusa de preço da alocação individual no `ShelfController`. Roda no CI junto com o bUnit, porque o passo de testes chama a solution inteira.

### Roteiro fim-a-fim (`tests/ledger_e2e.py`)

Script Python de biblioteca padrão que entra pelo gateway como cliente e confere o banco a cada passo:

```bash
python tests/ledger_e2e.py              # os 72 casos, ~9 min
python tests/ledger_e2e.py --caso CT-08 # um caso só
python tests/ledger_e2e.py --manter     # preserva os produtos criados, para inspeção
```

Exige o stack de pé. Cria os próprios produtos (prefixo `ZZ Ensaio Automatizado` mais um identificador por execução, para ser reexecutável) e remove o que criou direto no banco — a aplicação não exclui produto —, varrendo também sobras de execuções anteriores. Os produtos do roteiro nascem com 0,01 L, para não esgotar a capacidade das prateleiras A1 e A2 durante a execução; as prateleiras com o mesmo prefixo saem depois dos produtos. `--caso` pode ser repetido (`--caso CT-31 --caso CT-32`), e cada execução apaga as sobras da anterior, então `--manter` só preserva os dados da última. Depois de cada operação confere quatro coisas: as linhas que o ledger gravou (local, tipo e quantidade com sinal), a invariante `saldo_depois == saldo_antes + SUM(PsmQntd)` por produto e por local, que o `PsmDate` esteja no relógio do servidor — por causa de uma regressão em que a venda gravava o horário local do navegador, três horas atrás das demais movimentações — e que o `PsmUseId` seja o usuário que fez login no roteiro. No fim procura saldo negativo, movimentação órfã e venda sem entrada. Devolve exit code não-zero em falha, mas **não está no CI**: o workflow roda só o build, os testes de `dotnet test` e a publicação das imagens, porque o roteiro exige o compose inteiro de pé.

Entra pelo `SMARTSTORAGE_USER` e `SMARTSTORAGE_PASSWORD` (padrão `admin` / `admin123`), que **precisa ser administrador**: o roteiro cadastra prateleiras e colaboradores, e essas escritas exigem o papel. Os casos que conferem o 403 entram também como usuário comum, pelo `SMARTSTORAGE_COMMON_USER` e `SMARTSTORAGE_COMMON_PASSWORD` (padrão `usuario` / `usuario123`), e os que cadastram ou desativam empresas, como administrador geral, pelo `SMARTSTORAGE_GENERAL_USER` e `SMARTSTORAGE_GENERAL_PASSWORD` (padrão `admingeral` / `admingeral123`).

O CT-34 e o CT-70 conferem no Mailpit quem recebeu os avisos, e o CT-68 e o CT-69 abrem nele o link do e-mail, pelo `SMARTSTORAGE_MAILPIT` (padrão `http://localhost:8025`); os quatro falham se o `.env` apontar para um SMTP real. O CT-68 e o CT-69 somam cinco chamadas aos endpoints anônimos, que é o limite por minuto; ao receber 429, esperam e repetem.

O roteiro bate na API, não no Blazor — bugs que vivem só no front, no que a tela monta e envia, passam por ele sem serem notados. Dois já aconteceram assim: `ProductId` zero vindo do estado global (os holders de `VariablesExtensions` eram inicializados com `new()`, o que anulava todo `is null`) e a data perdendo o `Kind` no `MudDatePicker`. Essa classe é coberta pelos testes de componente, não por aqui.

Nenhum caso do roteiro sai pulado ou como lacuna: qualquer resultado diferente de `PASSOU` é regressão.

### Migrations

O projeto de migrations é `SmartStorage.Infraestructure`, com startup em `SmartStorage.API.csproj`:

```bash
cd src
dotnet ef migrations add <Nome> -p SmartStorage.Infraestructure -s SmartStorage.API/SmartStorage.API.csproj
dotnet ef migrations has-pending-model-changes -p SmartStorage.Infraestructure -s SmartStorage.API/SmartStorage.API.csproj
```

`SmartStorageContextFactory` (`IDesignTimeDbContextFactory`) existe justamente para as ferramentas do EF não subirem o host da aplicação — que exigiria `TokenConfigurations:Secret`. Em tempo de design a connection string não precisa ser real.

Em runtime **nenhuma aplicação aplica migrations**: quem faz isso é o container `migrator`, que roda um EF migrations bundle autocontido e sai. Os cinco serviços que usam banco esperam por ele com `service_completed_successfully`.

### Segredos fora do Docker

Cada projeto executável tem seu próprio `UserSecretsId`. Os `appsettings.json` têm as chaves vazias de propósito. Necessários: `ConnectionStrings:SqlServerConnection` e `TokenConfigurations:Secret` (o mesmo valor em todos — ele assina e valida), mais `Email:Username` e `Email:Password` na EmailAPI, que fora do Docker envia pelo Gmail do `appsettings.json`, não pelo Mailpit. No Docker tudo vem do `.env` por variável de ambiente.

## Arquitetura

### O gateway é a única porta de entrada

O Blazor não conhece o endereço de nenhum serviço — as quatro chaves `ServiceUrls:*` em `wwwroot/appsettings*.json` apontam todas para o gateway (4480). São 59 rotas em `SmartStorage.APIGateway/appsettings.json` (dev) e `appsettings.Docker.json` (compose, ativado por `ASPNETCORE_ENVIRONMENT: Docker`).

**Os dois arquivos precisam declarar as rotas na mesma ordem.** A configuração JSON do .NET faz merge de arrays por índice, então `appsettings.Docker.json` só sobrescreve corretamente se cada rota estiver na mesma posição e com todos os campos redeclarados. Ao adicionar um endpoint, edite os dois e acrescente a requisição na coleção do Postman (`docs/postman/SmartStorage.postman_collection.json`); rota alterada ou removida muda nos três no mesmo commit, inclusive quando só muda o corpo, a query ou o papel exigido.

`SmartStorage.APIGateway.Tests` confere isso no `dotnet test`, lendo os arquivos do repositório: os dois `appsettings` declaram as mesmas rotas na mesma ordem, cada rota tem exatamente uma requisição na coleção e nenhuma requisição fica sem rota. A comparação é por método e caminho, sem a query string e com `{id}` e `{{productId}}` valendo como o mesmo trecho; corpo, papel e campos do downstream não são conferidos.

Cuidado com as portas: as rotas de **dev** apontam para as portas **HTTPS** dos serviços (5100, 5102, 5104, 5202), que são diferentes das portas publicadas pelo compose (5100, 5103, 5105, 5202).

### Camadas da API core (`src/SmartStorage.API/`)

`Controller → Business → SmartStorageContext`, com `Converter` traduzindo Model ↔ VO. Não há repositório aqui — as `*BusinessImplementation` recebem o `DbContext` direto e instanciam o converter no construtor. A AuthenticationAPI é a exceção: ela tem `Repositories/` com um `GenericRepository`.

Converter que precisa de dados de outra tabela resolve a lista inteira em lote: o `Parse(List<>)` busca os nomes ou quantidades de todos os itens numa consulta (dicionário por id) e monta cada VO num `Parse` privado, como fazem `ProductConverter`, `SaleConverter` e `EnterConverter`. Consultar dentro do `Parse` de um item faz a listagem crescer em consultas por linha — as vendas faziam 61 consultas para 20 itens.

Listagem paginada é opcional por query string: `GET /sales/v1?page=1&pageSize=10&search=texto` devolve só a página, na ordem mais recente primeiro, e o total no cabeçalho `X-Total-Count` (constantes em `SmartStorage.Shared/VO/Pagination.cs`, `pageSize` até 100). Sem `page` o endpoint devolve a lista inteira como antes — a Home, o roteiro e2e e as telas que montam selects dependem disso. O corpo continua sendo uma lista, então o HATEOAS e o gateway não mudam; o que muda é o CORS, que precisa expor o cabeçalho (`WithExposedHeaders` em `PolicyExtensions`), senão o navegador não o entrega ao Blazor. No front, `ReadApiPageAsync` (em `HttpResponseExtensions`) nos serviços, com `MudTable` e `ServerData` nas tabelas e `MudPagination` na tela de produtos em cards. Usam as telas de vendas, de produtos (`GET /products/v1`, por nome) e de produtos nas prateleiras (#10); `GET /shelf/v1/allocation` paginado só traz entrada com saldo, ordenada por prateleira e produto, enquanto a lista inteira continua incluindo as zeradas. `GET /products/v1/by-code/{code}` (#13) não é listagem: busca pelo `ProCodigo` exato, devolve um produto só e responde 400 quando a empresa não tem o código.

**Pastas e namespaces divergem.** Os arquivos de negócio vivem em `Business/`, mas o namespace é `SmartStorage_API.Service`. Vários projetos usam `_` no lugar do `.` no namespace (`SmartStorage_API`, `SmartStorage_Shared`). Siga o namespace do arquivo vizinho, não o nome da pasta.

### HATEOAS

`HyperMediaFilter` é aplicado por `[TypeFilter(typeof(HyperMediaFilter))]` em cada action que retorna recurso. Ele percorre `HyperMediaFilterOptions.ContentResponseEnricherList` — montada à mão no `Program.cs` da API core — e o primeiro enricher que responde `CanEnrich` injeta os `Links`. **Um VO novo que precise de links exige um enricher novo registrado no `Program.cs`.**

### Chamadas do Blazor à API

Cada domínio da API principal tem um serviço tipado, como os de IA, relatórios e autenticação; o antigo `ApiExtensions` genérico, que escolhia o endpoint pelo tipo do VO, saiu com a #22. `ISaleService`/`SaleService` cobre vendas, carrinho, cancelamento e devolução; `IShelfService`/`ShelfService` cobre prateleiras e alocações (listas, página, alocação individual e em lote, desfazer com `PUT` sem corpo, transferência e inventário); `IProductService`/`ProductService` cobre produtos (o ajuste de estoque segue dentro do `PUT` do produto); `IEmployeeService`/`EmployeeService` só lista funcionários; `IInvoiceService`/`InvoiceService` pede a prévia da NF-e e a importa; `ICompanyService`/`CompanyService` cobre o cadastro de empresas e dos administradores delas, que é da AuthenticationAPI. Cada serviço expõe apenas as rotas que as telas usam.

Cada serviço tem interface em `Services/IServices`, é registrado no `Program.cs` com `AddHttpClient`, `AuthHandler` (token do `localStorage` por requisição) e `SessionExpiredHandler` (401 leva ao login), e trata a resposta com `HttpResponseExtensions`: `ReadApiAsync` lança `ApiException` com o status e a mensagem da API, `ReadApiPageAsync` lê o `X-Total-Count` e `WithPage` monta a query de paginação. Nos testes, registre o serviço sobre `api.Cliente()`.

**Campo decimal e `MudDatePicker` precisam de `Culture="InputCulture.PtBr"`.** O padrão do MudBlazor é a cultura invariante, em que a vírgula é separador de milhar: "15,90" virava 1590 sem aviso. `InputCulture` (`Utils/Globalization`) é o pt-BR com um separador de milhar que não se digita, para "15.90" ser recusado no campo em vez de virar 1590. O `PtBr` que cada tela declara para `ToString` continua sendo o pt-BR comum. A data de venda passa por `SaleDate.At`: o dia vem do calendário e a hora vem do envio, porque o picker guarda o instante em que a tela abriu.

### VOs (`SmartStorage.Shared/VO/`)

Cada VO implementa `ISupportHyperMedia`, herda `BaseMessage` (do `SmartStorage.MessageBus`, o que dá o `Id` e permite publicar o VO na fila) e expõe `static Parse(VO)` / `static ParseList(List<VO>)` retornando o Model.

### Configuração compartilhada

`builder.Configuration.AddSharedConfiguration()` (em `SmartStorage.Configurations`) carrega `appsettings.Shared.json` **e readiciona as variáveis de ambiente logo depois**. A ordem importa: o arquivo é a fonte mais recente e sobrescreveria `TokenConfigurations__Secret` vindo do compose se as env vars não voltassem ao topo. Pelo mesmo motivo, uma chave que deva vir de user secrets precisa ser **removida** de `appsettings.Shared.json`, não deixada em branco — string vazia no arquivo vence o user secret.

`AddAuthConfiguration` lança se `TokenConfigurations:Secret` estiver vazio, então configuração errada falha alto no startup.

### Tratamento de erro

Recusa de regra de negócio lança `BusinessException` (`SmartStorage.Shared/Validation`), nunca `Exception`. Quem responde é o `ApiExceptionHandler` (`SmartStorage.Configurations/Config`), registrado com `AddExceptionHandler` no `Program.cs` dos cinco serviços: `BusinessException` vira 400 com a mensagem dela, e qualquer outra exceção vira 500 com "Erro inesperado. Tente novamente.", com o detalhe só no log. Os controllers não têm `try/catch` que devolva `ex.Message`: um ponto só faz a falha segura ser o 500 genérico, e o `throw` que alguém esquecer de converter deixa de vazar texto interno ao cliente.

O corpo é **texto puro**, não `ProblemDetails`, porque é o que o `ReadApiAsync` do Blazor põe na `ApiException` e o que o roteiro compara. O `UseExceptionHandler(_ => { })` no topo do `UseApiDefaults` vem antes da autenticação para pegar também o que falhar nela; o pipeline vazio existe só porque o `UseExceptionHandler()` sem argumento derruba o startup sem `ProblemDetails` registrado. Username repetido é conferido antes de gravar, e a corrida no `UQ_users_user_name` (`DbUpdateException`) também vira `BusinessException`.

### Mensageria

Criar produto publica um `NewProductAlertVO` na fila `newproductemailqueue` (`RabbitMQMessageSender`, no `SmartStorage.MessageBus` e registrado pelo `AddRabbitMQSender`, que a API core e a AuthenticationAPI usam) e retorna imediatamente. `RabbitMQEmailConsumer` na EmailAPI é um `BackgroundService` que consome e só dá `BasicAck` depois do envio SMTP. Cada tipo de mensagem tem a sua fila, porque o consumidor desserializa o corpo pelo tipo da fila.

Os avisos de produto novo e de estoque baixo levam em `Recipients` os e-mails dos administradores ativos da empresa com e-mail confirmado, resolvidos por `AlertRecipientBusinessImplementation`; o administrador geral fica fora. Com a lista vazia, o aviso não é publicado e só vai para o log, porque sem destinatário a mensagem ficaria parada na fila. O de produto novo tem mensagem própria, e não o `ProductVO`, porque ele é o corpo que a API devolve. A EmailAPI manda um e-mail só, com todos da lista em `To`.

O alerta de estoque mínimo (#8) usa a fila `lowstockemailqueue` com `LowStockAlertVO`. `Product.ProMinimumStock` (0 desativa) é comparado com o **saldo total** (depósito + prateleiras) por `StockAlertBusinessImplementation`, chamado depois da venda (individual e pelo carrinho), da edição que aumenta a venda, do inventário e do ajuste do depósito (o `adjust-stock` e o ajuste no `PUT` do produto). A alocação não avalia: ela só move unidades do depósito para a prateleira e nunca muda o total. A mensagem leva o `CompanyId` e o `CompanyName` da empresa do produto, porque a EmailAPI não tem token para descobri-la, e o e-mail mostra o nome. O aviso só sai ao **cruzar** o limite (antes no mínimo ou acima, depois abaixo), para não repetir a cada venda com o estoque já baixo. Falha ao publicar é só logada: a operação já foi gravada e não deve voltar erro por causa do e-mail. O CT-34 (venda) e o CT-50 (ajuste) conferem o alerta pelos logs de `smartstorage-api` e `emailapi` e, com `EMAIL_PROVEDOR` no `.env`, **enviam e-mails reais** a cada execução do roteiro.

Os e-mails de conta (#29) saem da AuthenticationAPI para o endereço do usuário, em três filas: `emailconfirmationqueue` (cadastro, troca e reenvio; link de 24 horas), `passwordresetqueue` ("Esqueci minha senha"; link de 30 minutos) e `passwordchangedqueue` (aviso depois da redefinição). O banco guarda só o hash do token, em `UserToken`, o link vale uma vez e o pedido novo invalida o anterior. Quem tem e-mail não confirmado não entra, e a troca de e-mail espera em `UsePendingEmail` até a confirmação. `forgot-password` e `resend-confirmation` respondem 204 exista o usuário ou não. Há dois limites: cinco tentativas por minuto por IP, somando os quatro endpoints anônimos (429, `AnonymousRateLimit`), e três e-mails por hora por usuário, contados no banco; o e-mail a mais não sai, mas a resposta continua 204.

Os links saem do `Frontend:BaseUrl`, nunca do `Host` da requisição: quem forjasse o cabeçalho receberia no próprio site o token de outra pessoa. O valor de dev está no `appsettings.Shared.json` (`https://localhost:5000`), o compose usa o `FRONTEND_BASE_URL` do `.env` (padrão `http://localhost:5000`), e sem ele a AuthenticationAPI não sobe.

No compose, a EmailAPI envia para o **Mailpit**, que mostra os e-mails em `http://localhost:8025` sem entregar nada e os perde quando o container reinicia. `EMAIL_PROVEDOR` e `EMAIL_PORTA` no `.env` trocam para o SMTP real. Com o Mailpit, `EMAIL_USERNAME` e `EMAIL_PASSWORD` podem ficar vazios. Um envio que falha deixa a mensagem na fila sem `BasicAck`, até a EmailAPI reiniciar e tentar de novo.

### AIAPI e ReportsAPI

Os dois serviços só leem o banco: referenciam `SmartStorage.Infraestructure` e consultam o `SmartStorageContext` direto de um `*Repository`, sem business, converter nem ledger. Ambos exigem token (`[Authorize]`) e são chamados só pela tela de Insights do Blazor (`Services/AiService.cs` e `Services/ReportsService.cs`), sempre pelo gateway; a exceção é a ReportsAPI, que chama a AIAPI direto.

- **AIAPI** — `POST /api/storage/ai/v1/analyse-sales` com `AiRequest { aiQuestion }`. `AiRepository` manda a pergunta e as **100 vendas mais recentes** em CSV (data, produto, prateleira, quantidade e total), com os totais por produto e por mês já calculados, tudo montado pelas funções puras do `SalesContext`. Os totais somam o mês corrente e os 11 anteriores, inteiros, e não só as 100 vendas, e trazem os 30 produtos de maior faturamento com o resto em "Outros", para caber no contexto do Ollama. Quantidade e total são líquidos de devolução, a venda totalmente devolvida não ocupa vaga, e nenhum ID nem dado de colaborador entra, porque só vai o que o `SaleLine` tem. A resposta é só o texto devolvido pelo provedor. A chave do Gemini vem de `Environment.GetEnvironmentVariable("GOOGLE_API_KEY")`, **não** do `IConfiguration`: user secrets e `appsettings` não funcionam, fora do Docker precisa ser variável de ambiente. No compose ela vem do `.env`. O `AiFailureChatClient` envolve o cliente do provedor e troca a falha conhecida (fora do ar, modelo do Ollama não baixado, chave do Gemini ausente ou recusada, limite de uso) por uma `BusinessException` com a causa, com o detalhe só no log; as demais seguem para o 500 genérico.
- **Provedor de IA** (#27) — o `AiRepository` recebe um `Lazy<IChatClient>` (`Microsoft.Extensions.AI`), montado pelo `AddAiProvider` conforme `AI:Provider`: `Gemini` (padrão, também quando vazio; `gemini-2.5-flash`, pacote `Google.GenAI`) ou `Ollama` (`OllamaSharp`, com `AI:Ollama:Url` e `AI:Ollama:Model`). Valor desconhecido, ou Ollama sem URL ou modelo, derruba o startup; a chave do Gemini é opcional, e o `Lazy` faz a falta dela aparecer só na pergunta. Os dois pacotes dividem o `Microsoft.Extensions.AI.Abstractions`, e uma versão incompatível compila e só falha ao ler a resposta: ao subir um, confira o `RespostaDaIaTests`. No compose, `AI_PROVIDER` e `OLLAMA_MODEL` (padrão `qwen3:4b-instruct`) vêm do `.env`, e o Ollama só sobe com `docker compose --profile ollama up -d`, sem porta publicada: o serviço `ollama` roda com `OLLAMA_CONTEXT_LENGTH: 8192`, porque o excesso é cortado em silêncio, e o `ollama-model` baixa o modelo na primeira vez, aquece e sai. Na prática ele precisa da placa NVIDIA, ligada pelo `docker-compose.gpu.yml`: só em CPU, a leitura do contexto (cerca de 3.400 tokens) já passa dos 90 s do gateway, e mesmo com a placa as primeiras perguntas podem estourar o prazo enquanto o modelo carrega. O padrão é o `-instruct` porque o `qwen3:4b` sem ele sempre raciocina, o que também conta no prazo.
- **ReportsAPI** — `GET /api/storage/reports/v1/export-excel` (ClosedXML) e `export-pdf` (QuestPDF, licença Community declarada no `Program.cs`), com gráficos do ScottPlot renderizados em PNG. Quantidades e valores são **líquidos de devolução** (`SalQntd - SalReturnedQntd`, vezes `SalPrice`), inclusive nos gráficos, e a venda totalmente devolvida fica fora, como na listagem de vendas. O recorte é pelo `SalDateSale`, do mês e ano pedidos juntos na query (`?month=11&year=2026`) ou, sem os dois, do mês corrente; a resolução do período e o recorte são funções puras do `ReportPeriod`. Só um dos dois, ou mês fora de 1 a 12, responde 400, e mês sem vendas responde 400 com "Não há vendas em MM/AAAA." em vez de arquivo vazio. O PDF traz na primeira página um resumo do mês escrito pela IA (#5): o `ReportSummary` põe na pergunta os totais do mês, porque o contexto da AIAPI só cobre os últimos 12 meses e não separa os produtos por mês, e, se a IA falhar, o PDF sai sem o resumo e sem aviso, com a falha só no log. A chamada é do `AiService` da ReportsAPI, pelo endereço interno de `ServiceUrls:AIAPI` (sem ele o serviço não sobe) e com o `Authorization` do usuário repassado; desiste em 60 s, porque o gateway corta o PDF em 90.
- **Dashboard** (#46) — `GET /api/storage/reports/v1/dashboard?year=&month=` devolve o `DashboardVO`, com as séries em VOs `Dashboard*VO`, um por arquivo em `SmartStorage.Shared/VO`, sem `Parse` nem HATEOAS, porque é um agregado. O mês e o ano passam pelo `ReportPeriod`, como nos exports, mas mês sem vendas responde **200** com as vendas zeradas, não 400, porque o estoque continua valendo. As contas são estáticas e puras no `DashboardRepository` (`Build` e uma função por indicador), testadas no `SmartStorage.ReportsAPI.Tests`; o `GetDashboard` só lê, por projeção — o `Include` traria a imagem de cada produto —, as vendas do ano, do mês anterior e dos últimos 30 dias (`SalesNeeded`). Os números de venda são do mês escolhido e líquidos de devolução, e a devolução conta no mês da venda, inclusive a da venda totalmente devolvida, que fica fora das vendidas (RN-21). Os de estoque são o **retrato de hoje**, qualquer que seja o mês: valor a custo médio e capital parado sem os produtos sem `ProCusto`, contados à parte; abaixo do mínimo pelo saldo total; ocupação sem as prateleiras sem volume; e cobertura = saldo ÷ média diária dos últimos 30 dias até hoje, sem o produto que não vendeu na janela. **A margem bruta** (#50) sai do custo gravado em cada venda (`SalCusto`), nunca do custo médio atual, que reescreveria a margem das vendas antigas: preço menos custo, vezes a quantidade líquida, só das vendas com custo. As sem custo (anteriores à #50 ou de produto sem custo) ficam fora e são contadas em `SalesWithoutCost`, na mesma base do número de vendas, sem a totalmente devolvida; sem nenhuma venda com custo no mês, a margem é nula e o card mostra "—".

No Insights, o mesmo seletor de mês e ano (o corrente e os quatro anteriores) serve ao dashboard e aos exports, e a tela não baixa mais a lista de vendas. Nos gráficos por item (mais vendidos, ocupação, cobertura e capital parado) cada barra é uma série com o nome completo, porque o tooltip do `MudChart` só mostra o nome da série, o rótulo do eixo e o valor; por isso esses gráficos não têm legenda.

Do roteiro e2e, só o CT-63 chama esses endpoints, para conferir que o relatório e o dashboard de uma empresa não têm dados da outra; à IA ele só manda a pergunta vazia, recusada antes do provedor, para não gastar cota, mas cada empresa exporta um PDF com vendas, e cada um pede um resumo à IA. `InsightsTests` (bUnit) cobre só o lado da tela: o mês e o ano vão no pedido do dashboard, nada é pedido às vendas, cards e gráficos aparecem, e `AiService` e `ReportsService` lançam `ApiException` em resposta de erro, como os demais serviços, com o Insights mostrando o aviso sem travar os seletores nem pôr o erro da IA no chat.

### Papéis

`SmartStorage.Shared/Auth/Role.cs` é canônico: `Admin = "Administrador"`, `Client = "Usuario"` — os valores em português, porque três `.razor` (`Home`, `Account`, `EditUser`) comparam contra os literais. Endpoints `[Authorize(Roles = Role.Admin)]` só funcionam se a claim emitida no login usar exatamente essas constantes.

Cadastrar, editar e excluir prateleiras e colaboradores (`POST`, `PUT` e `DELETE` de `shelf` e `employees`) exige administrador; a leitura continua aberta a qualquer usuário logado, porque a alocação e a venda listam prateleiras e colaboradores para o usuário comum.

### Sessão encerrada na hora

O `AddAuthConfiguration` liga um `OnTokenValidated` (`SessionValidation`, em `SmartStorage.Configurations/Config/Session/`) que, **a cada requisição autenticada dos cinco serviços**, lê `UseActive` e `UseSessionStamp` do usuário do token e o `ComActive` da empresa dele pelo `IUserSessionStore`: uma consulta de uma linha pelo índice único do username, sem cache, porque a sessão precisa cair na hora. Usuário ausente, inativo, com carimbo diferente da claim `session_stamp` ou de empresa inativa responde 401, mesmo com o token no prazo. Por isso todo serviço que chama `AddAuthConfiguration` precisa também do `AddDatabase`, e o nome da claim vem de `SessionClaims`, o mesmo para quem emite e quem confere.

Quem troca o carimbo: desativar (`PATCH /api/auth/v1/{userId}/active`) e a rota de senha do administrador, que também zeram o refresh token; excluir apaga a linha. Trocar a própria senha pelo `my-account` não troca, para não derrubar a sessão de quem trocou, e a troca de papel vale no próximo refresh. O login e o refresh do inativo respondem 401 igual à senha errada, e ninguém desativa a própria conta. Com a empresa inativa, o refresh também responde 401, mas o login com usuário e senha certos responde 400 "Empresa inativa.": quem lê o aviso já provou ter a senha, então ele não revela usuários (D-51). Como usuário que já movimentou estoque não pode ser excluído, desativar é o jeito de tirar o acesso dele.

Token sem `session_stamp` também é recusado: **depois do deploy, todos entram de novo uma vez**, porque os tokens emitidos antes da #33 não têm carimbo. `ChecagemDaSessaoTests` (`SmartStorage.Configurations.Tests`) testa a checagem com um `IUserSessionStore` falso; a `ApiEmMemoria` da AuthenticationAPI a desliga, porque não tem banco e os tokens dos testes não levam carimbo. O CT-57 do roteiro confere a cadeia com o banco real.

### Separação por empresa

Todo usuário e todo dado pertencem a uma `Company`, e a empresa da requisição é sempre a da claim `company_id` do token, lida pelo `ICompanyContext`; nenhum VO de entrada carrega esse campo. A separação mora no `SmartStorageContext`, em dois pontos que valem para todos os serviços:

- **Leitura:** `ApplyCompanyFilters` põe um global query filter em `User`, `Product`, `Shelf`, `Employee` e `Invoice` pelo próprio `ComId`, e em `Enter`, `Sale`, `ProductStockMovement` e `InvoiceItem` pela empresa do produto. Business e repositório não filtram nada à mão, e um ID de outra empresa volta vazio e cai na recusa de "não encontrado" de sempre, igual à de um ID que nunca existiu. Sem empresa na requisição, nada aparece. O `UserToken` (#29), os links de e-mail, fica sem filtro: ele é usado sem login, portanto sem empresa, e só é achado pelo hash de um token de 32 bytes aleatórios.
- **Gravação:** o `SaveChanges` põe a empresa do token nos registros novos que vieram sem `ComId`; sem empresa na requisição, a gravação falha.

**`IgnoreQueryFilters()` só é permitido na busca de usuário pelo username**, que roda antes de haver empresa na requisição: `UserRepository.FindByUsername` (login, refresh e username repetido, que é único no sistema todo) e `UserSessionStore.FindAsync` (checagem da sessão). As outras exceções vêm dos links de e-mail, usados sem login: o dono do link, `UserRepository.FindUserTokenOwner`, chamado só com o id de um token válido (do tipo certo, no prazo e ainda não usado), porque quem chega lá provou ter o token, como a senha no login; e `UserRepository.FindByEmail`, só no `forgot-password`, que aceita o usuário ou o e-mail, porque o e-mail também é único no sistema todo e a resposta é a mesma exista o usuário ou não. E, para o administrador geral, `UserRepository.Admins` (D-41), com o tipo `Administrador` explícito na consulta, usada só pelo `FindCompanyAdmins`, que acrescenta a empresa pedida, e pelo `FindAdminById`, que acha o alvo das rotas de ativar e de senha. Em qualquer outro lugar ele vaza dados de uma empresa para outra; o `ConsultasSemFiltroDeEmpresaTests` varre o código e falha com um uso fora dessa lista. Pelo mesmo motivo, o e-mail repetido (único no sistema todo) não é consultado antes de gravar: quem o recusa é o índice `UQ_User_email`.

Entidade nova com dado de empresa precisa do filtro e de um caso em `FiltroPorEmpresaTests`; se tiver `ComId` próprio, precisa também entrar no `CompanyColumns` do contexto. Quem consome fila não tem token, então a mensagem leva a empresa, como o `LowStockAlertVO`.

No Blazor, o `VariablesExtensions` vive enquanto a aba estiver aberta, e sair e entrar não recarrega a página. Por isso o `AuthService` chama o `Clear()` dele em toda entrada e saída, antes de avisar as telas: sem isso, quem entrava em seguida via os colaboradores da empresa anterior. Propriedade nova ali entra no `Clear()`, e o `TrocaDeUsuarioTests` falha se faltar.

Os CT-59 a CT-64 do roteiro conferem a separação pelo gateway, com uma segunda empresa criada no banco; o CT-65 desativa uma, o CT-66 cadastra outra pela API, o CT-67 confere que o administrador não lista, edita, desativa nem exclui usuário da outra, e o CT-71, que o administrador geral gerencia os administradores de uma empresa sem ver os dados nem os usuários comuns dela.

O cadastro de empresas (`/api/companies/v1`, na AuthenticationAPI) é só do `AdministradorGeral`. O `POST` cria a empresa, o colaborador padrão e o primeiro administrador, **tudo ou nada**: `CompanyServiceImplementation` valida tudo antes, e o `CompanyRepository.CreateNewCompany` grava numa transação em duas etapas, porque o `SaveChanges` poria na empresa de quem cadastra os registros que fossem com o `ComId` ainda zerado. O CNPJ vai sem pontuação e é conferido pelo `CnpjPolicy`. Empresa não tem exclusão, e a do administrador geral não pode ser desativada. A lista não conta os usuários de cada empresa, porque isso furaria o filtro. `GET` e `POST /api/companies/v1/{companyId}/admins` (#40) listam, com os inativos, e cadastram os administradores de qualquer empresa; os usuários comuns dela nunca aparecem. Para desativar, reativar e redefinir a senha deles, o administrador geral usa as mesmas rotas do administrador da empresa (`PATCH /api/auth/v1/{userId}/active` e `PUT /api/auth/v1/{userId}/password`), que para ele só alcançam alvo `Administrador`: o usuário comum responde como inexistente, até na empresa dele. No Blazor, as telas `/companies`, `/companies/new`, `/companies/edit/{id}` e `/companies/{id}/admins` e o menu Empresas são só do administrador geral; o `CompanyForm` aceita o CNPJ com pontuação e o envia sem ela (`CnpjText`).

## Banco

Modelos com prefixo de três letras por tabela (`ProId`, `ProName`, `EmpId`, `EntQntd`, `SalEntId`). **`Product` não tem FK para `Shelf`** — `Enter` é a tabela de junção (produto alocado em prateleira, com quantidade e preço), e `Sale` referencia `Enter`, não `Product`.

O autor de cada movimentação (`PsmUseId`, FK para `User`) e o instante (`PsmDate`) são decididos pelo servidor dentro de `ProductStockMovementRepository`: o autor sai do `unique_name` do token via `IHttpContextAccessor`, e nenhum VO carrega esses campos. A FK é `Restrict`, então a AuthenticationAPI recusa excluir usuário que já movimentou estoque. Pelo mesmo motivo **produto não tem exclusão** — nem tela, nem endpoint, nem rota no gateway: excluir apagava as movimentações junto e o histórico sumia.

Devolução de venda (`POST /sales/{id}/return`) soma em `Sale.SalReturnedQntd` e lança `Devolucao` com sinal positivo **no depósito**, não na prateleira, com motivo `Devolução da venda {id}`. A listagem de vendas mostra quantidade e total líquidos e esconde a venda totalmente devolvida, que continua no banco. Venda com devolução não pode ser cancelada nem editada abaixo do devolvido: o estorno do cancelamento voltaria para a prateleira unidades que já voltaram ao depósito.

A venda guarda o preço do momento em `Sale.SalPrice`, copiado do `EntPrice` da prateleira na criação e nunca mais alterado; o total da venda (API, Excel e PDF) sai dele. Como a alocação repreça a prateleira, calcular pelo `EntPrice` fazia o repreço reescrever o faturamento de vendas antigas. Sem FIFO nem custo por lote: um produto tem um preço por prateleira. As vendas anteriores à migration `AddSalePrice` receberam o `EntPrice` vigente na hora da migration.

A data de uma venda nova, avulsa ou pelo carrinho, vai do dia 1º do mês corrente até hoje, pelo relógio do servidor (`SaleDatePolicy`, em `SmartStorage.Shared/Validation`); no próprio dia 1º, o dia anterior também vale. Fora disso a API responde 400 sem gravar nada, para uma venda nova não mudar o faturamento de um mês fechado. O CT-58 confere os dois lados do limite e, rodado num dia 1º, a exceção.

O carrinho (#21) grava várias vendas num único `POST /sales/v1/batch` (`SaleBatchVO`), **tudo ou nada**: `CreateNewSales` valida todos os itens antes de escrever — entrada existente, quantidade positiva e saldo da entrada somando os itens repetidos dela — e responde 400 com `Item N (produto na prateleira): motivo` sem gravar nada; a gravação corre numa transação, com o mesmo `PsmDate` em todos os lançamentos. Cada item continua uma `Sale` independente (não há pedido), e o alerta de estoque mínimo sai uma vez por produto, depois do commit. No Blazor o carrinho é o `SaleCart` (scoped), salvo no `localStorage` na chave `saleCart:{usuário}` — por usuário, para sobreviver à sessão expirada sem passar para outro login no mesmo navegador. A tela `/products/sales/cart` confere preço e saldo na API ao abrir e depois de uma recusa, e só esvazia o carrinho quando a API aceita.

Transferência entre prateleiras (`POST /shelf/allocation/{enterId}/transfer`) move **todo o saldo** do `Enter` de origem para a prateleira de destino, em dois lançamentos `Transferencia` com o mesmo instante. O destino sempre recebe o preço da origem: como o produto só tem saldo numa prateleira, o destino que já tem o produto é uma entrada zerada de quando ele esteve lá, e o preço que ela guardava é antigo. O `Enter` de origem fica com saldo zero, porque as vendas apontam para ele.

O inventário cíclico (#12) é `POST /shelf/v1/{shelfId}/inventory` (`InventoryCountVO`: motivo e, por entrada, a quantidade contada), **tudo ou nada** como o lote: `CountShelfInventory` recusa entrada de outra prateleira, entrada repetida e contagem sem nenhuma diferença, com `Item N (produto): motivo`. A quantidade contada é absoluta e a diferença sai do saldo do momento no servidor, não do que a tela carregou; cada entrada com diferença vira um lançamento `Ajuste` na prateleira, todos com o mesmo instante e o motivo `Inventário da {prateleira}: {motivo}` (motivo até 180 caracteres, para caber nos 300 do `PsmReason`). Não checa capacidade — a contagem registra o que já está lá — e dispara o alerta de estoque mínimo por produto depois do commit. No Blazor, o botão Inventário de Produtos nas prateleiras leva a `/products/shelves/inventory`: escolhida a prateleira, carrega as entradas com saldo dela e envia só as linhas alteradas; numa recusa, mantém as contagens e atualiza o saldo do sistema.

A importação de NF-e (#25) tem duas rotas em `InvoicesController`: `POST /invoices/v1/preview` lê o XML e devolve cabeçalho e itens, cada um já ligado ao produto cujo `ProCodigo` é o `cEAN` do item, com o fator de conversão desse produto e a quantidade sugerida `qCom × fator` (nula quando não dá inteira); `POST /invoices/v1` recebe o mesmo XML de novo, relido no servidor, e para cada item um `productId` **ou** um `newProduct` (`ProductVO`), com fator e quantidade de entrada. É **tudo ou nada**: item sem resolução, código que pertence a outro produto, nome repetido e nota já importada (chave única em `Invoice`) são recusados com `Item N (descrição): motivo`. Grava numa transação os produtos novos, um lançamento `Entrada` no depósito por item com o mesmo instante e motivo `NF-e {número}/{série} de {fornecedor}`, e a nota em `Invoice`/`InvoiceItem`. O produto ganhou `ProCodigo` (GTIN com dígito verificador conferido, único quando preenchido), `ProFatorConversao` (padrão 1) e `ProCusto`, o **custo médio ponderado** pelo saldo total antes da entrada, com o custo do item calculado como `vProd ÷ quantidade de entrada`. Produto novo sem colaborador recebe o colaborador **Admin** do seed, achado por consulta pelo nome (`Employee.DefaultEmployeeName`) e não por id fixo; sem ele cadastrado, o item é recusado. As duas telas de alocação escolhem o responsável do produto, já carregado com o atual; alocar sem `employeeId` mantém o responsável. A assinatura do XML não é validada, e a importação não publica o e-mail de produto novo. No Blazor, o botão Importar NF-e de Produtos em estoque leva a `/product/invoice/import`; imagem e colaborador do produto novo usam os mesmos `ProductImagePicker` e `EmployeeSelect` do `ProductForm`.

Um produto só fica em **uma prateleira por vez**: `EnsureSingleShelf` recusa a alocação quando o produto tem saldo (`EntQntd > 0`) em outra prateleira. Complementar a mesma prateleira continua permitido, e `Enter` zerado não conta, então depois de desfazer a alocação ou transferir o saldo o produto pode ir para outra prateleira. A transferência não passa por essa checagem, porque move o saldo inteiro e o produto continua numa prateleira só.

A alocação em lote (#20) é `POST /shelf/v1/allocation/batch` (`AllocationBatchVO`), **tudo ou nada** como o carrinho: `AllocateProductsToShelves` valida todos os itens antes de escrever — produto e prateleira existentes, produto repetido no lote (recusado), quantidade e preço positivos, saldo do depósito, `EnsureSingleShelf` e `EnsureShelfFits` com o volume dos itens anteriores do lote na mesma prateleira já descontado — e responde `Item N (produto na prateleira): motivo`. Grava numa transação, dois lançamentos `Alocacao` por item com o mesmo instante, e repreça cada prateleira como a alocação individual. `Product.ProPrecoInicial` (`decimal(18,2)`, opcional, `PrecoInicial` no VO) é só o preço padrão das telas de alocação e nunca muda ao alocar; a migration `AddProductInitialPrice` copiou para os produtos existentes o `EntPrice` da prateleira com saldo, ou da entrada mais recente. No Blazor, os cards de Produtos em estoque têm seleção e levam a `/product/allocation/batch?ids=…`, que abre cada produto com quantidade 1, o preço inicial e a prateleira onde ele já tem saldo, e avisa teto somado e segunda prateleira — quem recusa é a API.

Capacidade de prateleira (#11) é por **volume em litros**: `Product.ProVolume` e `Shelf.SheVolume`, `decimal(18,3)` e opcionais. O teto útil é **90% do volume da prateleira** (`ShelfVO.UsableFraction`), porque volume não considera encaixe. `EnsureShelfFits` em `ShelfBusinessImplementation` recusa a alocação e a transferência quando o produto ou a prateleira destino não têm volume, ou quando `quantidade × volume do produto` passa do que resta do teto — a prateleira no limite não aceita mais nada. O volume usado é `SUM(EntQntd × ProVolume)` das entradas da prateleira, calculado em lote no `ShelfConverter`, que devolve `volume`, `usedVolume`, `usableVolume`, `freeVolume` e `occupancy` no `ShelfVO`. Cancelar venda e desfazer alocação não checam capacidade: devolvem o que já estava lá. A edição da prateleira recusa volume menor que o ocupado, e sem volume conta como zero; entre o ocupado e o teto ela aceita, e a prateleira acima do teto só recusa alocação nova. Não há tela de cadastro de prateleiras; o volume entra pelo POST/PUT de `/shelf/v1` e pelo seed. A tela de alocação sempre busca as prateleiras na API, porque a ocupação em cache ficaria velha.

A imagem do produto (#51) é conferida na API por `ProductImagePolicy` (`SmartStorage.Shared/Validation`), no cadastro, na edição e no produto novo da NF-e, onde a recusa sai como `Item N (descrição): motivo`: PNG ou JPEG **pela assinatura do arquivo**, porque o corpo da requisição só traz os bytes, e até 10 MB; imagem vazia é permitida. O seletor da tela (`ProductImagePicker`) filtra só a extensão e redimensiona antes de enviar, então é a API que barra o conteúdo errado, e um arquivo acima de 10 MB pode passar pela tela por chegar reduzido. A alocação individual recusa preço menor ou igual a zero no `ShelfController`, antes de qualquer gravação e com a mesma mensagem do lote.

O seed vive em `Context/Seed/SeedData.cs` via `HasData` no `OnModelCreating`, então viaja com as migrations e é aplicado pelo `migrator`. Todas as datas do seed são `static readonly` constantes: qualquer `DateTime.Now` em `HasData` faz o EF detectar mudança de modelo a cada `migrations add`. As imagens dos produtos são PNGs em base64 em `SeedImages.cs`, porque `Product.ProImage` é `varbinary(max)`.

Logins do seed: `admin` / `admin123` (Administrador), `usuario` / `usuario123` (Usuário comum, para exercitar o que é barrado fora do papel de admin) e `admingeral` / `admingeral123` (AdministradorGeral, da empresa padrão), todos com e-mail `@example.com` já confirmado. Usuários de antes da #29 ficam sem e-mail e continuam entrando. O `admingeral` entra por um `InsertData` escrito à mão na migration `SeedGeneralAdmin`, fora do `HasData`, para o id sair do banco em vez de colidir com o de um usuário já cadastrado. Editar, trocar a senha, desativar e excluir um administrador geral respondem 400 "Usuário não encontrado com o ID informado", para o administrador da mesma empresa não assumir a conta dele. A senha é SHA-256 puro sem salt (`Sha256PasswordHasher`).

## Docker

Todo Dockerfile de serviço .NET segue o mesmo template: `sdk:10.0` → `aspnet:10.0`, `useradd --no-create-home appuser` (a imagem aspnet não tem `adduser`), `EXPOSE 8080`. Mantenha o padrão ao adicionar serviço.

O Blazor é WebAssembly: a imagem final é `nginx-unprivileged:alpine` servindo `wwwroot`, com `try_files $uri $uri/ /index.html`. Não adicione bloco `types { }` no `nginx.conf` — a `mime.types` da imagem já mapeia `application/wasm`, e um `types` em contexto de server substitui a tabela inteira. **A configuração do WASM é escolhida no build** (`cp appsettings.Docker.json appsettings.json` no Dockerfile), não por `ASPNETCORE_ENVIRONMENT`: um ambiente novo exige imagem nova.

Healthchecks: a âncora `x-dotnet-healthcheck` abre `/dev/tcp` pelo bash porque as imagens aspnet não têm curl nem wget. O check do SQL Server exige que nenhum banco de usuário esteja fora de `ONLINE` (um `SELECT 1` no `master` responde antes do banco da aplicação terminar a recuperação) e o `-b` do `sqlcmd` é obrigatório, senão erro de T-SQL sai com código 0.

O SQL Server e os serviços .NET rodam com `TZ: America/Sao_Paulo`. O Blazor manda as datas com o fuso do navegador (`-03:00`) e o model binding converte para a hora local do container: em UTC, a venda das 09:00 era gravada como 12:00, e `DateTime.Now` e `GETDATE()` carimbavam o ledger três horas adiantado. Linhas gravadas antes dessa mudança continuam em UTC.

Env var só entra no container na **criação**: depois de mexer no `.env`, `docker compose up -d --force-recreate <serviço>`. E `docker compose exec <svc> printenv` **não** prova o ambiente do processo rodando — leia `/proc/1/environ` dentro do container.

Antes de publicar imagens, sempre `docker compose build` — uma imagem local velha já quase subiu com um segredo removido do código.

## CI

`.github/workflows/ci.yml`: job `build` (restore, build Release e `dotnet test` da solution, que roda o bUnit e os testes de unidade da API) e job `images` (`docker compose build`, login e push só em `push`, nunca em PR). Cada imagem sai com a tag do SHA curto e também como `latest`, e o push enumera as imagens próprias com `docker compose config --images | grep '^lelep0/'`.

`SmartStorage.MessageBus` ainda tem como alvo `net6.0` enquanto o resto é `net10.0`. Compila sob o SDK 10, só emite aviso de fora de suporte — **não transforme warnings em erros no CI**.

## Convenções

- Commits em português, presente do indicativo na terceira pessoa: "Implementa o .yml de CI/CD", "Corrige o remetente e torna o destinatário do e-mail configurável".
- Comentários no código explicam **decisões não óbvias** (o porquê de uma ordem de configuração, de um healthcheck, de um `ENV`), não o que a linha faz. Vários já existem no compose e nos Dockerfiles; siga esse padrão em vez de narrar o código.
- Mensagens de validação e de exceção são em português.
- `#region Propriedades / Construtores / Métodos` é o padrão nas classes de negócio e controllers.
