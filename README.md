# SmartStorage

**Sistema de gestão de estoque construído como uma arquitetura de microsserviços em .NET, do banco de dados à interface, inteiramente containerizado.**

![.NET](https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square&logo=dotnet&logoColor=white)
![Blazor](https://img.shields.io/badge/Blazor-WebAssembly-512BD4?style=flat-square&logo=blazor&logoColor=white)
![SQL Server](https://img.shields.io/badge/SQL_Server-2022-CC2927?style=flat-square&logo=microsoftsqlserver&logoColor=white)
![RabbitMQ](https://img.shields.io/badge/RabbitMQ-3.13-FF6600?style=flat-square&logo=rabbitmq&logoColor=white)
![Docker](https://img.shields.io/badge/Docker-Compose-2496ED?style=flat-square&logo=docker&logoColor=white)
![Gemini](https://img.shields.io/badge/Google-Gemini_2.5-4285F4?style=flat-square&logo=google&logoColor=white)

---

## Sobre o projeto

O SmartStorage controla o ciclo completo de um almoxarifado: cadastro de produtos e colaboradores, alocação de produtos em prateleiras, registro de vendas, relatórios gerenciais e análise de dados por IA.

O foco do projeto não é o domínio em si — é a **arquitetura**. Cada responsabilidade vive em um serviço próprio, com seu próprio ciclo de build e sua própria imagem Docker, coordenados por um API Gateway e por um broker de mensagens. É o tipo de estrutura que normalmente só se encontra em ambiente corporativo, construída aqui do zero para exercitar as decisões que ela exige.

| | |
|---|---|
| **7 serviços** de aplicação | **11 containers** orquestrados |
| **~16.000 linhas** de C# e Razor | **59 rotas** roteadas pelo gateway |
| **353 commits** desde abril de 2025 | **1 comando** para subir tudo |

---

## A aplicação

As telas abaixo são do sistema logo depois de um `docker compose up`: tudo o que aparece nelas veio do seed que viaja nas migrations.

### Acesso

![Tela de login](docs/screenshots/login.jpg)

A `AuthenticationAPI` emite JWT e refresh token; o Blazor guarda o par no LocalStorage e um `AuthenticationStateProvider` próprio lê as claims dele. Quando alguma API responde 401 — token expirado, revogado ou adulterado —, a SPA avisa que a sessão expirou, limpa o estado e devolve o usuário para esta tela.

![Home](docs/screenshots/home.jpg)

A home é o mapa do sistema. O papel vem da claim e comanda o menu: **Cadastrar usuário** só existe para administrador, e o mesmo papel é verificado de novo na API — esconder o botão é conveniência, não segurança.

### Catálogo

![Produtos em estoque](docs/screenshots/produtos.jpg)

O depósito. Cada card mostra o estoque total e como ele se divide entre depósito e prateleiras, mais o volume unitário em litros. O selo **sem volume** marca o produto que ainda não pode ser alocado: sem volume não há como conferir a capacidade da prateleira. As caixas de seleção abrem a alocação em lote.

![Novo produto](docs/screenshots/novo-produto.jpg)

No cadastro, os campos que não são óbvios: o **fator de conversão** traduz a unidade da nota fiscal (a caixa com doze) para a unidade de estoque; o **estoque mínimo** dispara o aviso por e-mail e zero o desliga; o **preço inicial** é o que a prateleira herda quando o produto é alocado.

![Conferência da NF-e](docs/screenshots/importar-nfe-conferencia.jpg)

A importação de NF-e lê o XML e o coloca em conferência antes de gravar qualquer coisa. O painel resume a nota — número, fornecedor, CNPJ, chave de acesso — e diz quantos itens já existem e quantos são novos: os conhecidos são reconhecidos pelo GTIN, os novos entram com nome, imagem e colaborador. Nada toca o banco até **Importar nota**.

### Armazenamento

![Seleção em lote](docs/screenshots/selecao-lote.jpg)

Selecionar produtos no catálogo troca o cabeçalho pela ação do lote.

![Alocação em lote](docs/screenshots/alocacao-lote.jpg)

Cada item entra com sua quantidade, preço e prateleira, e o painel da direita soma o volume do lote contra o espaço livre do destino. A alocação respeita o teto de 90% da prateleira e a regra de uma prateleira por produto — o mesmo produto não se espalha por dois lugares.

![Produtos nas prateleiras](docs/screenshots/prateleiras.jpg)

O que está efetivamente disponível para venda, com o preço congelado no momento da alocação. Cada linha carrega as quatro ações do dia a dia: mandar ao carrinho, vender, transferir para outra prateleira e devolver o saldo ao depósito.

![Inventário de prateleira](docs/screenshots/inventario.jpg)

O inventário carrega o saldo que o sistema acredita ter, recebe a contagem física e mostra a diferença item a item. O motivo é gravado junto do ajuste, então a correção fica rastreável no histórico.

![Transferência entre prateleiras](docs/screenshots/transferencia.jpg)

A transferência move todo o saldo da prateleira atual para a de destino, registrando a movimentação como tal em vez de simular uma saída seguida de uma entrada.

### Vendas

![Carrinho](docs/screenshots/carrinho.jpg)

O carrinho junta itens de prateleiras diferentes e fecha tudo em uma submissão só, com a data da venda escolhida no resumo. Cada linha lembra quanto há disponível na prateleira de origem.

![Vendas registradas](docs/screenshots/vendas.jpg)

A venda guarda o preço praticado no momento em que aconteceu, e não o preço atual do produto — o relatório de ontem continua dizendo o que dizia ontem. Daqui saem a devolução e o cancelamento.

![Devolução de venda](docs/screenshots/devolucao.jpg)

A devolução pode ser parcial: o saldo devolvido volta para o depósito, a venda passa a valer pela diferença e some da listagem quando devolvida por inteiro. Uma venda com devolução registrada não pode mais ser cancelada.

### Análise

![Estatísticas](docs/screenshots/estatisticas.jpg)

O painel gerencial: total vendido por mês, participação de cada produto nas vendas do mês e a exportação dos relatórios.

![Chat com a IA](docs/screenshots/ia-chat.jpg)

O chat monta o contexto no servidor, a partir das vendas reais do banco, e manda a pergunta ao Gemini ou a um modelo local no Ollama. A chave da API fica na `AIAPI` — o WebAssembly conversa apenas com o endpoint interno.

![Relatório em PDF](docs/screenshots/relatorio-pdf.jpg)

O relatório em PDF sai da `ReportsAPI` pelo QuestPDF, com os gráficos rasterizados no servidor pelo ScottPlot e um resumo do mês escrito pela IA; sem ela, sai só sem o resumo. A mesma tela exporta a versão em Excel, montada com ClosedXML.

### Conta

![Conta e usuários](docs/screenshots/conta.jpg)

Cada um altera seus próprios dados; o administrador ganha, na mesma tela, a lista de usuários para editar papéis ou remover contas.

---

## Arquitetura

```mermaid
flowchart TB
    subgraph browser["Navegador"]
        UI["Blazor WebAssembly<br/>MudBlazor · :5000"]
    end

    GW["API Gateway<br/>Ocelot · :4480"]

    subgraph services["Microsserviços"]
        AUTH["AuthenticationAPI<br/>JWT + Refresh · :5202"]
        CORE["SmartStorage.API<br/>CRUD + HATEOAS · :5100"]
        REP["ReportsAPI<br/>PDF · Excel · :5105"]
        AI["AIAPI<br/>Gemini ou Ollama · :5103"]
        MAIL["EmailAPI<br/>MailKit · :5107"]
    end

    subgraph infra["Infraestrutura"]
        DB[("SQL Server")]
        MQ{{"RabbitMQ"}}
        MIG["migrator<br/>EF bundle"]
        PIT["Mailpit<br/>caixa de teste · :8025"]
    end

    UI -- "todo o tráfego" --> GW
    GW --> AUTH
    GW --> CORE
    GW --> REP
    GW --> AI
    AUTH --> DB
    CORE --> DB
    REP --> DB
    AI --> DB
    MAIL --> DB
    CORE -. "produto criado" .-> MQ
    AUTH -. "e-mails de conta" .-> MQ
    MQ -. "uma fila por tipo de e-mail" .-> MAIL
    MAIL -- "SMTP" --> PIT
    MIG == "migrations + seed" ==> DB
```

O **gateway** é a única porta de entrada: o front não conhece o endereço de nenhum serviço, só o dele. São 59 rotas mapeadas no Ocelot — o CRUD completo do domínio mais autenticação, relatórios e IA —, o que deixa CORS, roteamento e a superfície exposta ao navegador em um lugar só.

A comunicação entre serviços é assíncrona onde faz sentido: criar um produto publica um evento no **RabbitMQ**, e o envio de e-mail acontece fora do ciclo da requisição — o usuário não espera pelo SMTP.

---

## Módulos

### 🔐 AuthenticationAPI
Autenticação própria com **JWT + refresh token**: `signin`, `refresh`, `revoke`, CRUD de usuários e alteração de credenciais. Dois papéis (`Usuário` e `Administrador`) propagados como *claims* e verificados tanto nas APIs quanto na interface, que esconde ações restritas.

### 📦 SmartStorage.API
Núcleo do domínio — produtos, colaboradores, prateleiras e vendas. Organizado em camadas explícitas (`Business` → `Repository` → `Converter`), com **HATEOAS** implementado de verdade: cada recurso retorna os links das ações possíveis, montados por *enrichers* dedicados e injetados por um action filter.

### 📊 ReportsAPI
Geração de relatórios gerenciais em dois formatos:
- **Excel** via ClosedXML, com formatação monetária e colunas autoajustadas
- **PDF** via QuestPDF, incluindo **gráficos renderizados server-side** com ScottPlot (produtos mais vendidos do mês, total de vendas por período)

### 🤖 AIAPI
Integração com o **Google Gemini 2.5 Flash** ou com um modelo local no **Ollama**, escolhido por configuração ([como trocar](#provedor-de-ia)). A interface expõe um chat onde o gestor faz perguntas em linguagem natural sobre as vendas; o serviço monta o contexto a partir dos dados reais do banco e devolve a análise. A chave da API nunca sai do servidor — o WebAssembly conversa apenas com o endpoint interno.

### ✉️ EmailAPI
Consumidor RabbitMQ rodando como `BackgroundService`, com uma fila por tipo de mensagem e envio por MailKit. Saem daqui os avisos de produto novo e de estoque mínimo e os e-mails de conta: a confirmação do endereço, o link de "Esqueci minha senha" e o aviso de senha alterada.

No compose, os e-mails vão para o **Mailpit**, uma caixa de entrada de teste em **http://localhost:8025**: nada é entregue de verdade até o `.env` apontar para um SMTP real.

### 🖥️ Blazor WebAssembly
SPA em **MudBlazor** com autenticação persistida em LocalStorage, `AuthenticationStateProvider` customizado lendo as claims do JWT, upload de imagens de produto, dashboard de insights e exportação de relatórios.

---

## Diferenciais técnicos

Os pontos abaixo são as decisões que considero mais representativas do projeto.

**HATEOAS de verdade, não só REST no nome.**
A maioria dos projetos para por CRUD sobre HTTP. Aqui há uma camada de hipermídia real: `ProductEnricher`, `SaleEnricher`, `ShelfEnricher` e afins enriquecem cada resposta com os links das transições disponíveis, aplicados por filtro global.

**Versionamento de API desde o início.**
Todas as rotas seguem `api/storage/[controller]/v{version}` via `Asp.Versioning`, permitindo evoluir contratos sem quebrar consumidores.

**Comunicação assíncrona onde importa.**
O cadastro de produto publica no RabbitMQ e retorna imediatamente. O envio de e-mail é problema de outro serviço, em outro processo, no seu próprio ritmo.

**Schema versionado e aplicado por um container dedicado.**
Em vez de rodar migrations pela aplicação — o que daria a cinco serviços permissão de DDL e criaria concorrência entre eles —, existe um serviço `migrator` que aplica e morre. Seu Dockerfile gera um **EF migrations bundle** autocontido no estágio de build, e a imagem final roda em `runtime-deps`: **sem SDK, sem `dotnet-ef`, apenas o binário**. Os serviços que usam o banco só sobem depois dele, via `service_completed_successfully` — se a migration falhar, o stack inteiro se recusa a subir em vez de correr contra um schema errado.

**Healthchecks que verificam o serviço, não o processo.**
"Container iniciou" e "serviço utilizável" são coisas diferentes, e ignorar isso gera bugs que só aparecem em máquina limpa. O RabbitMQ é checado por `check_port_connectivity`, porque o consumidor conecta durante o `Host.StartAsync`. E o SQL Server não é checado apenas por um `SELECT 1` no `master` — que responde enquanto o banco da aplicação ainda está em recuperação — mas por uma condição que exige nenhum banco de usuário fora do estado `ONLINE`.

**Imagens preparadas para produção.**
Todo serviço usa *multi-stage build* (`sdk` → `aspnet`), roda como usuário **não-root** e expõe 8080. O Blazor, por ser WebAssembly, termina em `nginx-unprivileged` servindo arquivos estáticos, com `try_files` para as rotas do SPA sobreviverem a um F5.

**Configuração por ambiente.**
As rotas do Ocelot e as origens de CORS trocam de valor via `appsettings.Docker.json`, ativado por `ASPNETCORE_ENVIRONMENT` — sem precisar sobrescrever dezenas de chaves aninhadas por variável de ambiente. Nenhuma credencial mora em `appsettings`: no Docker elas entram por variável de ambiente a partir de um `.env` fora do versionamento, e fora dele vêm dos *user secrets* de cada projeto — com a precedência montada para que o ambiente sempre vença o arquivo.

**Banco que nasce utilizável.**
O seed é declarado por `HasData` no `OnModelCreating`, então viaja junto com as migrations e é aplicado pelo mesmo `migrator` — sem passo manual e sem serviço extra. Um `docker compose up` em máquina limpa entrega um banco com usuário administrador e estoque de exemplo pronto para navegar.

---

## Como executar

**Pré-requisito:** Docker Desktop.

```bash
git clone https://github.com/LeoLiras/SmartStorage.Web.git
cd SmartStorage.Web
cp .env.example .env      # preencha as variáveis — o arquivo vem com os campos vazios
docker compose up -d
```

> A senha do SQL Server precisa satisfazer a política de senha forte: mínimo de 8 caracteres, com maiúscula, minúscula, número e símbolo. A `GOOGLE_API_KEY` é opcional — sem ela tudo funciona, exceto a análise por IA, que também pode usar um [modelo local](#provedor-de-ia).

Cerca de 20 segundos depois, o sistema está no ar em **http://localhost:5000**.

As imagens de todos os serviços estão publicadas em [hub.docker.com/u/lelep0](https://hub.docker.com/u/lelep0), então o `up` acima baixa em vez de buildar. Cada imagem tem a tag `latest` e uma tag com o hash do commit que a gerou — para fixar uma versão, basta apontar `IMAGE_TAG` no `.env` para esse hash. Para buildar localmente em vez de baixar, use `docker compose up -d --build`.

| Acesso | Usuário | Senha |
|---|---|---|
| **Administrador geral** | `admingeral` | `admingeral123` |
| **Administrador** | `admin` | `admin123` |
| **Usuário comum** | `usuario` | `usuario123` |

O banco já sobe com colaboradores, prateleiras, produtos e suas alocações — dá para navegar por tudo sem cadastrar nada antes.

### E-mails

Quem é cadastrado precisa confirmar o e-mail antes do primeiro login, pelo link que recebe. Com o `.env` sem `EMAIL_PROVEDOR`, esse e-mail e todos os outros ficam no **Mailpit**: abra **http://localhost:8025** e clique no link por lá. Os usuários da tabela acima já vêm confirmados.

Os avisos de produto novo e de estoque mínimo vão para os administradores ativos da empresa que têm e-mail confirmado. O `admin` do seed usa um endereço de exemplo, então, com um SMTP real, troque o e-mail dele em **Conta** para receber os avisos.

| Variável do `.env` | Para que serve |
|---|---|
| `EMAIL_PROVEDOR` e `EMAIL_PORTA` | Servidor SMTP real, como `smtp.gmail.com` e `587`. Vazias, usam o Mailpit |
| `EMAIL_USERNAME` e `EMAIL_PASSWORD` | Login no SMTP real. Com o Mailpit podem ficar vazias |
| `FRONTEND_BASE_URL` | Endereço do Blazor nos links dos e-mails (`Frontend:BaseUrl`). Vazia, usa `http://localhost:5000` |

Depois de mudar o `.env`, recrie os dois serviços que leem essas variáveis: `docker compose up -d --force-recreate emailapi authenticationapi`.

### Provedor de IA

O chat do Insights usa o **Gemini** por padrão, com a `GOOGLE_API_KEY`. A alternativa é o **Ollama**, que roda o modelo na própria máquina, sem chave, sem cota e sem enviar as vendas para fora. Ele fica atrás de um profile do compose, para não subir sem ser pedido. Para usá-lo, defina `AI_PROVIDER=Ollama` no `.env` e rode:

```bash
docker compose --profile ollama up -d
```

Na primeira vez, o container `ollama-model` baixa o modelo, que ocupa alguns GB e fica guardado num volume; acompanhe com `docker compose --profile ollama logs -f ollama-model`. Enquanto o download não termina, o chat avisa que o modelo não foi baixado.

| Variável do `.env` | Para que serve |
|---|---|
| `AI_PROVIDER` | `Gemini` ou `Ollama` (`AI:Provider`). Vazia, usa o Gemini; outro valor impede a AIAPI de subir |
| `GOOGLE_API_KEY` | Chave do Gemini. Com o Ollama pode ficar vazia |
| `OLLAMA_MODEL` | Modelo do Ollama (`AI:Ollama:Model`). Vazia, usa `qwen3:4b-instruct` |

O modelo local ocupa de 2 a 6 GB de memória e, na prática, precisa de placa de vídeo: o gateway corta a requisição em 90 segundos, e só em CPU a leitura das vendas já leva uns 2 minutos, então o chat falha e o PDF sai sem o resumo. Com placa NVIDIA, suba com o arquivo que a liga:

```bash
docker compose -f docker-compose.yml -f docker-compose.gpu.yml --profile ollama up -d
```

Numa RTX 3050, as respostas levaram de 11 a 33 segundos. As primeiras perguntas depois de subir ainda podem estourar o prazo, enquanto o modelo carrega; espere um pouco e tente de novo. Prefira um modelo que não raciocine antes de responder, porque o raciocínio também conta no prazo.

Para voltar ao Gemini, apague o valor de `AI_PROVIDER` e rode `docker compose up -d`; para liberar a memória do modelo, `docker compose --profile ollama stop ollama`.

<details>
<summary><b>Rodando fora do Docker (Visual Studio / <code>dotnet run</code>)</b></summary>

Os `appsettings.json` não guardam credenciais. A connection string, o segredo do JWT e as credenciais de e-mail ficam em [user secrets](https://learn.microsoft.com/aspnet/core/security/app-secrets), fora do repositório, e cada projeto executável precisa dos seus:

```bash
cd src
dotnet user-secrets set "ConnectionStrings:SqlServerConnection" "<sua connection string>" -p SmartStorage.API/SmartStorage.API.csproj
dotnet user-secrets set "TokenConfigurations:Secret" "<segredo do JWT>" -p SmartStorage.API/SmartStorage.API.csproj
```

O mesmo para `SmartStorage.AIAPI`, `SmartStorage.AuthenticationAPI` e `SmartStorage.ReportsAPI`. O `SmartStorage.EmailAPI` usa `TokenConfigurations:Secret`, `Email:Username` e `Email:Password`. O segredo do JWT precisa ser **o mesmo em todos** — é ele que assina e valida os tokens.

Fora do Docker, a EmailAPI envia pelo Gmail, e não pelo Mailpit. Para usar o Mailpit do compose, publique a porta SMTP dele (1025) e defina `Email:Provedor` como `localhost` e `Email:Porta` como `1025` nos user secrets. Os links dos e-mails usam o `Frontend:BaseUrl` do `appsettings.Shared.json`, que aponta para `https://localhost:5000`.

A `SmartStorage.AIAPI` lê a chave do Gemini da variável de ambiente `GOOGLE_API_KEY`, e não dos user secrets. Para usar o Ollama instalado na máquina, defina nos user secrets dela `AI:Provider` como `Ollama` e `AI:Ollama:Model` com um modelo já baixado; o endereço padrão é `http://localhost:11434` (`AI:Ollama:Url`). Suba o Ollama com `OLLAMA_CONTEXT_LENGTH=8192`, como no compose, porque um contexto menor corta as vendas sem avisar.

No Docker nada disso é necessário: o compose injeta tudo por variável de ambiente a partir do `.env`.

</details>

<details>
<summary><b>Testando a API pelo Postman</b></summary>

A pasta [`docs/postman`](docs/postman) traz uma requisição para cada rota do gateway, todas pela porta 4480, em pastas por domínio.

1. No Postman, clique em **Import** e selecione os três arquivos da pasta: a coleção `SmartStorage.postman_collection.json` e os ambientes `SmartStorage-Docker.postman_environment.json` e `SmartStorage-Local.postman_environment.json`.
2. No seletor de ambientes, escolha **SmartStorage Docker** para o stack do compose ou **SmartStorage Local** para os serviços rodando fora do Docker.
3. Rode **Autenticação › Entrar**. O token fica guardado numa variável da coleção e vale 60 minutos; depois disso, rode de novo.

No ambiente **Local**, o gateway responde em HTTPS com o certificado de desenvolvimento, então é preciso desligar a verificação de SSL em **Settings › General › SSL certificate verification**.

Os corpos e IDs de exemplo valem para um banco recém-criado pelo seed, com a coleção rodada na ordem; em um banco já usado, ajuste as variáveis da coleção. Rodar a coleção altera os dados, e **Cadastrar produto** envia e-mail: para o Mailpit, ou de verdade se o `.env` tiver `EMAIL_PROVEDOR`.

</details>

<details>
<summary><b>Publicando novas imagens no Docker Hub</b></summary>

```bash
docker login
IMAGE_TAG=$(git rev-parse --short HEAD) docker compose build
IMAGE_TAG=$(git rev-parse --short HEAD) docker compose push
IMAGE_TAG=latest docker compose build && IMAGE_TAG=latest docker compose push
```

O `build` e o `push` do compose usam o nome declarado em `image:` de cada serviço, então não é preciso taguear as oito imagens à mão. O `sqlserver`, o `rabbitmq` e o `mailpit` são ignorados no push por não terem `build`.

</details>

<details>
<summary><b>Portas expostas</b></summary>

| Serviço | Porta |
|---|---|
| Blazor | 5000 |
| API Gateway | 4480 |
| SmartStorage.API | 5100 |
| AIAPI | 5103 |
| ReportsAPI | 5105 |
| EmailAPI | 5107 |
| AuthenticationAPI | 5202 |
| SQL Server | 1433 |
| RabbitMQ (management) | 15672 |
| Mailpit (caixa de entrada de teste) | 8025 |

</details>

---

## Stack

| Camada | Tecnologias |
|---|---|
| **Backend** | .NET 10, ASP.NET Core, Asp.Versioning |
| **Frontend** | Blazor WebAssembly, MudBlazor, Blazored.LocalStorage |
| **Dados** | SQL Server 2022, Entity Framework Core |
| **Gateway** | Ocelot |
| **Mensageria** | RabbitMQ |
| **Autenticação** | JWT Bearer, refresh tokens, autorização por papel |
| **Relatórios** | QuestPDF, ClosedXML, ScottPlot |
| **IA** | Google Gemini 2.5 Flash, Ollama, Microsoft.Extensions.AI |
| **E-mail** | MailKit |
| **Infra** | Docker, Docker Compose, nginx |
| **Documentação** | Swagger / OpenAPI |

---

## Estrutura

```
SmartStorage.Web/
├── docker-compose.yml              # orquestração dos 11 containers
├── docker-compose.gpu.yml          # liga a placa NVIDIA no Ollama
├── .env.example                    # modelo das variáveis de ambiente
├── docs/screenshots/               # telas usadas neste README
├── docs/postman/                   # coleção e ambientes do Postman
├── tests/                          # roteiro fim a fim do ledger
└── src/
    ├── SmartStorage.API/           # API core (domínio + HATEOAS)
    ├── SmartStorage.APIGateway/    # Ocelot
    ├── SmartStorage.AuthenticationAPI/
    ├── SmartStorage.ReportsAPI/
    ├── SmartStorage.AIAPI/
    ├── SmartStorage.EmailAPI/
    ├── SmartStorage.Blazor/        # SPA WebAssembly
    ├── SmartStorage.Infraestructure/  # DbContext, migrations, seed
    ├── SmartStorage.Configurations/   # configuração compartilhada
    ├── SmartStorage.MessageBus/
    └── SmartStorage.Shared/        # modelos, VOs, hipermídia
```

---

## Autor

**Leonardo de Lira Siqueira**

[![GitHub](https://img.shields.io/badge/GitHub-LeoLiras-181717?style=flat-square&logo=github)](https://github.com/LeoLiras)
