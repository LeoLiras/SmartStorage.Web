# Roteiro de testes manuais — SmartStorage

Checklist para testar pela tela as features de set/2026 (NF-e, alocação em lote, carrinho, devolução, transferência, inventário) e as correções de 22/10/2026 (vírgula decimal e hora da venda), nas seções 1 a 9, e as issues de out. a dez./2026, nas seções 10 a 20. Começa do zero e cria os próprios dados. Complementa o `roteiro_ui.md`, que é a versão com o resultado esperado no banco.

**Antes de começar**
- Stack de pé (`docker compose up -d`). Abra `http://localhost:5000` e entre com `admin` / `admin123`.
- Gere as notas fiscais de teste:
  ```
  python tests/gera_nfe_ui.py C:\temp\nfe1
  ```
  O script cria `nfe_ui.xml`, `nfe_gtin_invalido.xml` e `nao_e_nfe.xml`, e imprime o GTIN do item 1. **Anote esse GTIN.**
- Os produtos saem da nota. "Adicionar produto" manda e-mail: para o Mailpit, ou de verdade se o `.env` tiver `EMAIL_PROVEDOR`.

## 1. Importação de NF-e

**Aprovado em 23/10/2026.**

- [x] **1.1** Abra Produtos em estoque → **Importar NF-e** → escolha `C:\temp\nfe1\nfe_ui.xml`.
  **Esperado:** número 1/1, fornecedor "ZZ Roteiro UI Fornecedor", "0 existente(s) · 2 novo(s)".
- [x] **1.2** No item 2 (CX, 2 caixas), mude o **Fator de conversão** para 12.
  **Esperado:** quantidade de entrada vira 24 e o custo unitário vira 5,0000.
- [x] **1.3** Item 1: nome "ZZ Roteiro UI Produto A", volume `0,01`, preço inicial `15,90`. Item 2: nome "ZZ Roteiro UI Produto B", volume `0,01`.
  **Esperado:** os campos mostram `0,01` e `15,90`, sem erro.
- [x] **1.4** Apague o nome do item 2 e digite só `ABC`.
  **Esperado:** campo vermelho ("Entre 5 e 100 caracteres") e **Importar nota** desabilitado. Depois volte o nome.
- [x] **1.5** Clique em **Importar nota**.
  **Esperado:** "2 item(ns), 2 produto(s) novo(s)". Em Produtos em estoque, A aparece com 5 e B com 24.
- [x] **1.6** Gere a segunda nota com o GTIN anotado e importe:
  ```
  python tests/gera_nfe_ui.py C:\temp\nfe2 --gtin-existente <GTIN anotado>
  ```
  **Esperado:** item 1 já ligado ao Produto A, com "Encontrado pelo código de barras".
- [x] **1.7** No item 2, escolha **Produto B** no seletor e clique em importar.
  **Esperado:** erro "o produto … Produto B tem o código …, e a nota traz …" e nada gravado.
- [x] **1.8** Volte o item 2 para "Cadastrar novo produto", dê o nome "ZZ Roteiro UI Produto C" e volume `0,01`, e importe.
  **Esperado:** sucesso. A passa a ter 10 em estoque.
- [x] **1.9** Abra de novo `C:\temp\nfe1\nfe_ui.xml`.
  **Esperado:** alerta vermelho "Esta nota já foi importada em …" e botão desabilitado.
- [x] **1.10** Abra `nfe_gtin_invalido.xml`.
  **Esperado:** aviso amarelo "O código … não é um GTIN válido e foi ignorado". **Não importe.**
- [x] **1.11** Abra `nao_e_nfe.xml`.
  **Esperado:** erro "O arquivo não é uma NF-e" e volta à escolha de arquivo.

## 2. Campos decimais e datas (correção de 22/10)

**Aprovado em 23/10/2026.**

- [x] **2.1** Edite o Produto B. Volume `0,02`, preço inicial `8,50` → **Atualizar** → reabra o produto.
  **Esperado:** mostra `0,02` e `8,50`, e não 2 e 850.
- [x] **2.2** No mesmo campo de volume, digite `0.02` (com ponto).
  **Esperado:** campo vermelho; o valor não vira 2. Saia sem salvar.
- [x] **2.3** Repare na data de registro.
  **Esperado:** formato dia/mês/ano (`22/10/2026`).

## 3. Alocação em lote

**Aprovado em 23/10/2026.**

- [x] **3.1** Em Produtos em estoque, pesquise "ZZ Roteiro UI", marque A, B e C e clique em **Alocar selecionados (3)**.
  **Esperado:** cada produto com quantidade 1; A já com preço 15,90 ("Preço inicial do produto"); responsável Admin.
- [x] **3.2** No Produto A, digite quantidade 11.
  **Esperado:** campo vermelho (o depósito tem 10).
- [x] **3.3** Preencha A = 3 a `15,90`, B = 4 a `9,90` e C = 2 a `7,50`, todos na **Prateleira B2**. No C, troque o responsável para Bruno.
  **Esperado:** o painel "Prateleiras do lote" mostra B2 com 0,09 L.
- [x] **3.4** Clique em **Alocar 3 produto(s)**.
  **Esperado:** sucesso. Em Produtos nas prateleiras os três aparecem na B2 com esses preços. Ao editar o C, o responsável é Bruno.
- [x] **3.5** Selecione só o A de novo, alocação em lote, e troque a prateleira para a C1.
  **Esperado:** alerta vermelho "O produto já está na Prateleira B2…". Clique em alocar: a API recusa com "Item 1 (…)" e nada é gravado.

## 4. Carrinho

**Aprovado em 23/10/2026.** No 4.4, a primeira tentativa reabriu o carrinho depois da venda na outra aba, e ele bloqueou o envio com o saldo novo; refeito com o carrinho aberto, a API recusou como esperado. Por isso o Produto A teve uma venda avulsa a mais, e o 4.5 registrou A = 1.

- [x] **4.1** Em Produtos nas prateleiras, clique no ícone de carrinho de A e de B.
  **Esperado:** badge 2 no topo e um aviso a cada item.
- [x] **4.2** Abra o carrinho e aperte F5.
  **Esperado:** os itens continuam; o total mostra R$ 25,80; a data aparece como dia/mês/ano.
- [x] **4.3** Mude a quantidade de A para 5.
  **Esperado:** alerta "Há item acima do saldo…" e **Registrar vendas** desabilitado.
- [x] **4.4** Ponha A = 3 e B = 2. Em **outra aba**, venda 1 unidade de A pelo ícone **Vender**. Volte à aba do carrinho e clique em **Registrar vendas**.
  **Esperado:** "Nenhuma venda foi registrada. Item 1 … há 2 e o carrinho pede 3"; o carrinho é mantido e o campo mostra "Há 2 na prateleira".
- [x] **4.5** Mude A para 2 e registre.
  **Esperado:** "2 venda(s) registrada(s)", carrinho vazio e as vendas aparecem em Vendas com os preços 15,90 e 9,90.
- [x] **4.6** Ponha C no carrinho. Em Conta → **Sair**, entre como `usuario` / `usuario123` e abra o carrinho.
  **Esperado:** vazio. Saia, volte como `admin`: o C continua no carrinho.

## 5. Venda individual e hora gravada (correção de 22/10)

**Aprovado em 23/10/2026.**

- [x] **5.1** Anote a hora, clique em **Vender** no Produto B, espere 1 a 2 minutos com a tela aberta e venda 1 unidade.
  **Esperado:** em Vendas, a hora da venda é a do clique em Vender, não a da abertura da tela.

## 6. Devolução e cancelamento

**Aprovado em 23/10/2026.**

- [x] **6.1** Em Vendas, na venda de 2 unidades do Produto B, clique em **Registrar devolução** e devolva 1.
  **Esperado:** "O saldo voltou para o depósito"; a listagem mostra 1 unidade e R$ 9,90.
- [x] **6.2** Clique em **Cancelar venda** nessa mesma venda e confirme.
  **Esperado:** erro "Não é possível cancelar a venda pois ela já tem devoluções registradas".
- [x] **6.3** Devolva a unidade restante.
  **Esperado:** a venda some da listagem.

## 7. Transferência

**Aprovado em 23/10/2026.** O C já não estava no carrinho, então o 7.2 foi feito com o Capacete de Segurança Branco, do seed, transferido da A2 para a B1.

- [x] **7.1** Em Produtos nas prateleiras, no Produto C, clique em **Transferir** e escolha a Prateleira C1.
  **Esperado:** "2 unidade(s) transferida(s)"; C aparece na C1 com preço 7,50.
- [x] **7.2** Abra o carrinho (o C ainda está lá, apontando para a B2).
  **Esperado:** "Há 0 na prateleira" e botão bloqueado. Clique em **Limpar carrinho** e confirme.

## 8. Inventário

**Aprovado em 23/10/2026.**

- [x] **8.1** Em Produtos nas prateleiras → **Inventário**, escolha a C1.
  **Esperado:** C listado com 2 no sistema e **Registrar inventário** desabilitado (nenhuma diferença).
- [x] **8.2** Mude a contagem para 1 e escreva o motivo "Contagem de teste" → registrar.
  **Esperado:** "1 ajuste(s)"; C passa a ter 1 na C1.

## 9. Listagens

**Aprovado em 23/10/2026.**

- [x] **9.1** Em Vendas, Produtos em estoque e Produtos nas prateleiras: vá à página 2 e pesquise "ZZ Roteiro UI".
  **Esperado:** volta para a página 1 e mostra só os produtos do teste.

---

# Segunda rodada — issues de out. a dez./2026

As seções 10 a 20 testam o que entrou depois da primeira rodada. Siga na ordem: os usuários, a empresa e os produtos de uma seção são usados nas seguintes. Os dados levam o prefixo `ZZ Roteiro 2`, e os logins, `zz.`.

**Antes de começar**
- Suba o stack com as imagens do código atual: `docker compose up -d --build`.
- O `.env` precisa estar **sem** `EMAIL_PROVEDOR`. Assim os e-mails ficam no Mailpit, em `http://localhost:8025`, e nada é entregue de verdade.
- Use duas janelas: a **normal**, para o administrador e o Mailpit, e uma **anônima**, para o outro usuário.
- Gere as notas fiscais:
  ```
  python tests/gera_nfe_ui.py C:\temp\nfe3
  ```

**Limites que podem atrapalhar o teste**
- Cinco tentativas por minuto, somando abrir link de e-mail, reenviar, "Esqueci minha senha" e salvar a senha nova. Se aparecer "Muitas tentativas. Tente de novo em alguns minutos.", espere um minuto.
- Três links por e-mail por hora para cada usuário. O quarto não sai, e a tela não avisa.

**Sem passo de tela:** a #32 (só administrador altera prateleiras e colaboradores), a #51 (imagem e preço conferidos na API) e a #52 (coleção do Postman) não mudam tela. Quem as cobre são o `ledger_e2e.py` e o `dotnet test`.

## 10. Cadastro de usuário e regra de senha (#54, #34, #30)

- [ ] **10.1** Na janela normal, entre como `admin` / `admin123`. Em **Cadastrar usuário**, preencha nome "ZZ Roteiro 2 João", login `zz.joao`, e-mail `zz.joao@example.com`, senha `roteiro1`.
  **Esperado:** senha recusada com "A senha precisa ter ao menos 8 caracteres, com uma letra, um número e um caractere especial."
- [ ] **10.2** Troque a senha para `Roteiro@2026`, confirme, escolha **Usuário** e cadastre.
  **Esperado:** "Cadastro realizado com sucesso."; a tela vai para Conta, você continua como `admin`, e o João aparece na lista com o selo **E-mail pendente**.
- [ ] **10.3** Cadastre outro usuário com o mesmo login `zz.joao` e o e-mail `zz.outro@example.com`.
  **Esperado:** "Falha ao cadastrar novo usuário. Já existe um usuário com esse nome." Se a tela ficar em "Cadastrando...", é um defeito antigo já conhecido: saia pelo menu.
- [ ] **10.4** Repita com o login `zz.outro` e o e-mail `zz.joao@example.com`.
  **Esperado:** "Já existe um usuário com esse e-mail."

## 11. Confirmação de e-mail e recuperação de senha (#29, #30)

- [ ] **11.1** Na janela anônima, entre como `zz.joao` / `Roteiro@2026`.
  **Esperado:** não entra; aparece "Seu e-mail ainda não foi confirmado. Use o link que enviamos ou peça outro."
- [ ] **11.2** Clique em **Reenviar e-mail de confirmação**.
  **Esperado:** "Se houver um e-mail aguardando confirmação, enviamos um link novo. Ele vale 24 horas." No Mailpit há dois e-mails "Confirme o seu e-mail" para o João.
- [ ] **11.3** No Mailpit, abra o link do e-mail **mais antigo** e depois o do mais novo.
  **Esperado:** o antigo mostra "Link inválido ou vencido."; o novo, "E-mail confirmado. Você já pode entrar."
- [ ] **11.4** Abra de novo o link que funcionou.
  **Esperado:** "Link inválido ou vencido.", porque ele só vale uma vez.
- [ ] **11.5** Na janela anônima, entre como `zz.joao`.
  **Esperado:** entra. O menu não tem **Cadastrar usuário** nem **Empresas**, e a tela Conta não mostra a lista de usuários.
- [ ] **11.6** Em Conta, mude o nome para "ZZ Roteiro 2 João Silva", digite a senha atual **errada** e clique em **Atualizar**. Depois repita com a senha certa.
  **Esperado:** primeiro "A senha atual está incorreta."; depois "Usuário atualizado com sucesso.". O campo Login é só leitura, e não há campo para trocar o tipo da conta.
- [ ] **11.7** Na janela normal, abra `http://localhost:5000/user/forgot-password` e peça o link para `nao.existe`.
  **Esperado:** "Se o usuário existir e tiver o e-mail confirmado, enviamos um link…", e nenhum e-mail no Mailpit.
- [ ] **11.8** Recarregue a página e peça o link para `zz.joao`.
  **Esperado:** a mesma mensagem, e agora o e-mail "Redefinição de senha" chega ao Mailpit.
- [ ] **11.9** Abra o link e tente a senha que ele já usa, `Roteiro@2026`.
  **Esperado:** "A nova senha precisa ser diferente da atual.", e a tela deixa tentar outra.
- [ ] **11.10** Salve `Roteiro@2027`.
  **Esperado:** "Senha redefinida. Entre com a senha nova." e o e-mail "Sua senha foi alterada" no Mailpit.
- [ ] **11.11** Volte à janela anônima, onde o João continuava logado, e clique em Vendas.
  **Esperado:** "Sua sessão expirou. Faça login novamente para continuar." e a tela de login. `Roteiro@2026` não entra mais; `Roteiro@2027` entra.

## 12. Sessão e usuário desativado (#31, #33)

- [ ] **12.1** Com o João logado na janela anônima, vá em Conta e troque a própria senha para `Roteiro@2028`.
  **Esperado:** sucesso, e ele **continua** logado.
- [ ] **12.2** Na janela normal, como `admin`, clique em **Desativar** no card do João e confirme. Na janela anônima, clique em Vendas.
  **Esperado:** o card ganha o selo **Inativo**, e a sessão do João cai na hora.
- [ ] **12.3** Tente entrar como João com a senha certa.
  **Esperado:** "Usuário ou senha incorreto(s).", igual à senha errada.
- [ ] **12.4** Como `admin`, clique em **Reativar**. Entre como João.
  **Esperado:** entra.
- [ ] **12.5** Como `admin`, clique em **Editar** no João, preencha só a nova senha `Roteiro@2029` e salve. Na janela anônima, clique em Vendas.
  **Esperado:** a sessão do João cai, e só a senha nova entra.
- [ ] **12.6** Procure o próprio `admin` na lista de usuários da tela Conta.
  **Esperado:** ele não aparece, então não há como se desativar.
- [ ] **12.7** Deixe uma janela logada e parada por **70 minutos** e clique em Vendas.
  **Esperado:** a lista carrega sem pedir login. A sessão só termina 9 horas depois da entrada.
- [ ] **12.8** Em Conta, clique em **Sair** e depois no Voltar do navegador.
  **Esperado:** a tela de login, sem nenhum dado.

## 13. Empresas (#28)

- [ ] **13.1** Na janela normal, entre como `admingeral` / `admingeral123`.
  **Esperado:** o menu tem **Empresas** e não tem **Cadastrar usuário**; o topo mostra "SmartStorage · admingeral · AdministradorGeral".
- [ ] **13.2** Em Empresas → **Nova empresa**, digite o nome "ZZ Roteiro 2 Empresa" e o CNPJ `20.181.023/0001-58`.
  **Esperado:** campo vermelho com "CNPJ inválido."
- [ ] **13.3** Corrija o CNPJ para `20.181.023/0001-57`. No primeiro administrador: nome "ZZ Roteiro 2 Ana", login `zz.ana`, e-mail `zz.ana@example.com`, senha `Roteiro@2026`. Cadastre.
  **Esperado:** "Empresa cadastrada com sucesso."; ela aparece como **Ativa**, com o CNPJ pontuado.
- [ ] **13.4** Cadastre outra empresa com o mesmo CNPJ, sem pontuação (`20181023000157`), e o login `zz.ana2`.
  **Esperado:** "Já existe uma empresa com esse CNPJ."
- [ ] **13.5** Edite a empresa e mude o nome para "ZZ Roteiro 2 Filial".
  **Esperado:** "Empresa atualizada com sucesso.", e o nome novo na lista.
- [ ] **13.6** Olhe a linha da empresa SmartStorage.
  **Esperado:** não há botão **Desativar**, porque é a empresa do administrador geral.
- [ ] **13.7** Confirme o e-mail da Ana pelo link no Mailpit e entre como `zz.ana` na janela anônima.
  **Esperado:** o topo mostra "ZZ Roteiro 2 Filial · zz.ana · Administrador". Em estoque, prateleiras, Vendas e Estatísticas não aparece nada da SmartStorage.
- [ ] **13.8** Como Ana, clique em **Adicionar produto**: "ZZ Roteiro 2 Produto da Ana", quantidade 5, volume `0,01`. Abra a lista de colaboradores.
  **Esperado:** a lista só tem o colaborador **Admin**, e o produto aparece para ela depois de salvo.
- [ ] **13.9** Ainda como Ana, abra **Alocar** nesse produto e olhe a lista de prateleiras.
  **Esperado:** vazia. Empresa nova nasce sem prateleiras, e não há tela para cadastrá-las, só a API.
- [ ] **13.10** Como Ana, cadastre um usuário com o login `usuario`, que é da SmartStorage, e um e-mail ainda não usado.
  **Esperado:** "Já existe um usuário com esse nome.", porque o login é único no sistema todo.
- [ ] **13.11** Ainda como Ana, cadastre "ZZ Roteiro 2 Bia", login `zz.bia`, e-mail `zz.bia@example.com`, senha `Roteiro@2026`, tipo **Usuário**.
  **Esperado:** sucesso. Na lista da Ana só aparece a Bia; nenhum usuário da SmartStorage.
- [ ] **13.12** Na janela anônima, **sem apertar F5**, saia da conta da Ana e entre como `admin`. Pesquise "da Ana" em Produtos em estoque e abra a edição de um produto.
  **Esperado:** o produto da Ana não aparece, e a lista de colaboradores é a da SmartStorage. Saia e volte como Ana: nada da SmartStorage ficou na tela.
- [ ] **13.13** Com a Ana logada na janela anônima, volte à normal, como `admingeral`, e clique em **Desativar** na empresa dela. Na anônima, clique em Vendas.
  **Esperado:** a confirmação avisa que os usuários saem na hora, a empresa fica **Inativa**, e a sessão da Ana cai.
- [ ] **13.14** Tente entrar como Ana com a senha certa e depois com uma errada.
  **Esperado:** com a certa, "Empresa inativa."; com a errada, "Usuário ou senha incorreto(s)."
- [ ] **13.15** Clique em **Reativar** na empresa e entre como Ana.
  **Esperado:** entra, e o produto dela continua lá.
- [ ] **13.16** Como Ana, digite `http://localhost:5000/companies` na barra de endereço.
  **Esperado:** a lista de empresas não aparece, e o menu dela não tem **Empresas**.

## 14. Administradores da empresa e troca de e-mail (#40, #29)

- [ ] **14.1** Como `admingeral`, em Empresas, clique no ícone **Administradores** da ZZ Roteiro 2 Filial.
  **Esperado:** só a Ana. A Bia, que é usuária comum, não aparece.
- [ ] **14.2** Clique em **Novo administrador**: "ZZ Roteiro 2 Caio", login `zz.caio`, e-mail `zz.caio@example.com`, senha `Roteiro@2026`.
  **Esperado:** "Administrador cadastrado com sucesso. Enviamos o link de confirmação por e-mail; ele só entra depois de confirmar." Confirme o e-mail dele no Mailpit.
- [ ] **14.3** Com a Ana logada na janela anônima, clique em **Redefinir senha** no card dela e salve `Roteiro@2027`.
  **Esperado:** "Senha redefinida com sucesso. O administrador saiu do sistema e só entra de novo com a senha nova."; a sessão dela cai no próximo clique.
- [ ] **14.4** **Desative** o Caio e tente entrar com ele.
  **Esperado:** selo **Inativo** e "Usuário ou senha incorreto(s).". Reative: ele volta a entrar.
- [ ] **14.5** Como `admingeral`, abra Produtos em estoque e pesquise "da Ana".
  **Esperado:** nada. O administrador geral não vê os dados das outras empresas.
- [ ] **14.6** Entre como Ana (`Roteiro@2027`). Em Conta, troque o e-mail para `zz.ana.nova@example.com`, com a senha atual.
  **Esperado:** "Enviamos o link de confirmação para zz.ana.nova@example.com."; a conta mostra **E-mail confirmado** e **Troca pendente**, e o endereço antigo continua valendo.
- [ ] **14.7** Abra o link que chegou ao endereço novo e volte à Conta.
  **Esperado:** o e-mail passa a ser o novo, sem o selo de troca pendente.

## 15. NF-e e tela de produtos (#41, #42, #43, #44, #47, #48, #53)

- [ ] **15.1** Na janela normal, entre como `admin`. Olhe a aba do navegador, a barra do topo e, ao sair, a tela de login.
  **Esperado:** o ícone do SmartStorage nos três, e o título "Smart Storage" na aba.
- [ ] **15.2** Em Produtos em estoque, estreite e alargue a janela, na página 1.
  **Esperado:** até 12 produtos por página. Com a página cheia, a última linha não fica com buracos em nenhuma largura.
- [ ] **15.3** Abra **Importar NF-e** → `C:\temp\nfe3\nfe_ui.xml`.
  **Esperado:** **Valor na nota** de 50,00 no item 1 e de 120,00 no item 2. Esse campo e o **Custo unitário** têm fundo diferente dos campos que se digitam.
- [ ] **15.4** No item 2, mude o fator para 12.
  **Esperado:** quantidade 24 e custo 5,0000; o valor na nota continua 120,00.
- [ ] **15.5** Ainda no item 2, digite a quantidade 20.
  **Esperado:** "Editada à mão · sugerida: 24", custo 6,0000 e o botão **Usar sugerida**.
- [ ] **15.6** Mude o fator para 6 e clique em **Usar sugerida**. Depois volte o fator para 12.
  **Esperado:** a quantidade fica em 20 até o clique, quando vira 12; com o fator 12, volta sozinha a 24.
- [ ] **15.7** Item 1: "ZZ Roteiro 2 Produto A", volume `0,01`, estoque mínimo 4, preço inicial `15,90`. Adicione uma imagem. Item 2: "ZZ Roteiro 2 Produto B", volume `0,01`, preço inicial `9,90`. Importe.
  **Esperado:** há espaço entre a imagem e os botões **Adicionar Imagem** e **Limpar**. Depois de importar, A tem 5 e B tem 24.
- [ ] **15.8** Abra **Editar** no Produto A, mude o nome e clique em **Voltar**.
  **Esperado:** volta para Produtos em estoque, e o nome não mudou.

## 16. Alocação, transferência e data da venda (#11, #35, #37, #45, #49)

- [ ] **16.1** Selecione A e B em Produtos em estoque e clique em **Alocar selecionados (2)**. No A, digite a quantidade 6.
  **Esperado:** campo vermelho com "Há 5 no depósito", e o motivo continua visível enquanto você digita.
- [ ] **16.2** No A, mude o preço para `20,00` e depois volte para `15,90`.
  **Esperado:** o texto passa a "Preço inicial: R$ 15,90" e volta a "Preço inicial do produto".
- [ ] **16.3** Ponha A = 3 a `15,90` e B = 10 a `9,90`, os dois na **Prateleira B2**, e aloque.
  **Esperado:** "2 produto(s) alocado(s) com sucesso."
- [ ] **16.4** Em Produtos nas prateleiras, transfira o B para a **Prateleira C1**.
  **Esperado:** 10 unidades na C1, a 9,90. Na tela da transferência, só a prateleira de destino parece editável.
- [ ] **16.5** Aloque mais 1 unidade do B na C1, a `12,00`.
  **Esperado:** B com 11 unidades na C1, a 12,00.
- [ ] **16.6** Transfira o B de volta para a **B2**.
  **Esperado:** o preço continua **12,00**. Antes da correção, voltava ao 9,90 que a B2 guardava.
- [ ] **16.7** Em **Alocar** no Produto B, escolha a B2 e digite a quantidade 30000. **Não envie.**
  **Esperado:** alerta "não comporta a alocação: são necessários 300 L e restam …", porque a prateleira usa até 90% dos 300 L.
- [ ] **16.8** Ponha o A no carrinho, abra o carrinho e digite a quantidade 4.
  **Esperado:** "Há 3 na prateleira", e **Registrar vendas** desabilitado. Limpe o carrinho.
- [ ] **16.9** Clique em **Vender** no A, escolha a data de **amanhã** e venda 1.
  **Esperado:** "A data da venda não pode ser futura.", e nada é vendido.
- [ ] **16.10** Repita com uma data do **mês passado**.
  **Esperado:** "A data da venda não pode ser de um mês anterior ao corrente." No dia 1º do mês, o dia anterior é aceito: escolha uma data mais antiga.

## 17. Avisos por e-mail (#8, #38, #39)

Antes de cada passo, apague os e-mails do Mailpit, para só ver os novos.

- [ ] **17.1** Como `admin`, venda 2 unidades do A com a data de hoje.
  **Esperado:** "Estoque abaixo do mínimo: ZZ Roteiro 2 Produto A", com estoque total 3, mínimo 4 e a empresa SmartStorage. Vai para `admin@example.com` e não para a Ana nem para o `admingeral`.
- [ ] **17.2** Na janela anônima, entre como João (`Roteiro@2029`) e venda a última unidade do A.
  **Esperado:** a venda passa, e **nenhum** e-mail novo sai, porque o estoque já estava baixo.
- [ ] **17.3** Como `admin`, em Conta, clique em **Excluir** no João.
  **Esperado:** "Não é possível excluir o usuário pois há movimentações de estoque registradas por ele."
- [ ] **17.4** Edite o B, ponha o estoque mínimo em 20 e salve. Abra de novo e, em **Ajustar estoque do depósito**, informe o saldo real 5 e o motivo "Contagem de teste".
  **Esperado:** ao salvar o mínimo, nenhum e-mail; depois do ajuste, o aviso do B, com estoque total 16 e "Movimentação que disparou o aviso: Ajuste".
- [ ] **17.5** Clique em **Adicionar produto** e cadastre "ZZ Roteiro 2 Produto C", quantidade 10.
  **Esperado:** "Novo Produto Cadastrado" para `admin@example.com`, e não para os administradores da outra empresa.
- [ ] **17.6** Como Ana, cadastre "ZZ Roteiro 2 Produto da Ana 2", quantidade 5.
  **Esperado:** um e-mail para a Ana, no endereço novo, e para o Caio, e não para `admin@example.com`.

## 18. Código de barras pela câmera (#13)

Precisa de webcam e de dois produtos com código de barras na embalagem.

- [ ] **18.1** Edite o Produto C, digite em **Código de barras** o número de uma das embalagens e salve.
  **Esperado:** sucesso. Com um dígito trocado, a API recusa com "O código de barras não é um GTIN válido: confira os dígitos."
- [ ] **18.2** Em Produtos em estoque → **Ler código**, permita a câmera e aponte para essa embalagem.
  **Esperado:** a leitura abre a edição do Produto C.
- [ ] **18.3** Leia a outra embalagem.
  **Esperado:** "Erro ao buscar o produto pelo código …. Produto não encontrado com o código informado."
- [ ] **18.4** Abra o leitor e clique em **Cancelar**.
  **Esperado:** a luz da câmera apaga.
- [ ] **18.5** Bloqueie a câmera nas configurações do site e clique em **Ler código**.
  **Esperado:** "O navegador não liberou a câmera. Permita o acesso nas configurações do site."
- [ ] **18.6** Num **celular Android** ligado por USB: em `chrome://inspect/#devices`, no computador, redirecione as portas 5000 e 4480. Abra `http://localhost:5000` no celular e repita o 18.2.
  **Esperado:** lê com a câmera do celular. Pelo IP da rede não funciona, porque o navegador só libera a câmera em HTTPS ou em localhost. **É o teste que ficou pendente da #13.**

## 19. Estatísticas (#36, #46, #50)

- [ ] **19.1** Como `admin`, abra Estatísticas.
  **Esperado:** mês e ano correntes, sete cards (Faturamento, Unidades vendidas, Ticket médio, Margem bruta, Valor do estoque, Abaixo do mínimo e Ocupação média) e oito gráficos.
- [ ] **19.2** Passe o mouse nas barras de **Mais vendidos do mês** e de **Capital parado**.
  **Esperado:** o nome completo do produto, mesmo quando o rótulo do eixo está cortado.
- [ ] **19.3** Em **Vendas por dia**, alterne entre R$ e Unidades.
  **Esperado:** o gráfico muda sem recarregar a página.
- [ ] **19.4** Anote a Margem bruta, venda 1 unidade do B, a 12,00, e volte às Estatísticas.
  **Esperado:** a margem sobe R$ 7,00, porque o custo do B é 5,00; o faturamento sobe R$ 12,00.
- [ ] **19.5** Escolha um mês sem vendas.
  **Esperado:** as vendas zeram, a margem mostra "—", e os cards de estoque continuam com os números de hoje.
- [ ] **19.6** Ainda nesse mês, clique em **Excel**.
  **Esperado:** "Não há vendas em MM/AAAA.", com o mês escolhido, e nenhum arquivo baixado.
- [ ] **19.7** Escolha um mês anterior com vendas e exporte o **Excel**.
  **Esperado:** o nome do arquivo tem o mês e o ano escolhidos, e a planilha só traz vendas daquele mês.
- [ ] **19.8** Estreite a janela até a largura de um celular.
  **Esperado:** os cards e os gráficos se empilham, sem rolagem para o lado.

## 20. IA no chat e no PDF (#5, #27)

Usa o Gemini, com a `GOOGLE_API_KEY` do `.env`.

- [ ] **20.1** Em Estatísticas, pergunte "Qual produto mais faturou nos últimos meses?".
  **Esperado:** a resposta cita produtos pelo **nome**, e não por número, com valores que batem com os gráficos.
- [ ] **20.2** Pergunte "Quem são os colaboradores?".
  **Esperado:** a IA responde que não tem essa informação, porque não a recebe.
- [ ] **20.3** Exporte o **PDF** do mês corrente.
  **Esperado:** a primeira página traz "Resumo do mês, escrito por IA", com o faturamento e o produto de maior faturamento certos. Os gráficos saem sem título nem rótulos: é um defeito já conhecido.
- [ ] **20.4** Pare a IA com `docker compose stop aiapi`, exporte o PDF e faça uma pergunta no chat.
  **Esperado:** o PDF sai sem o resumo e sem aviso nenhum. No chat, o erro aparece num diálogo, e não como resposta.
- [ ] **20.5** Suba a IA apontando para um Ollama que não está no ar e pergunte de novo. No PowerShell:
  ```
  docker compose --profile ollama stop ollama
  $env:AI_PROVIDER='Ollama'; docker compose up -d aiapi; Remove-Item Env:AI_PROVIDER
  ```
  **Esperado:** "Erro consultando a IA. O serviço de IA está fora do ar."
- [ ] **20.6** (opcional, com placa NVIDIA) Suba o Ollama:
  ```
  $env:AI_PROVIDER='Ollama'; docker compose -f docker-compose.yml -f docker-compose.gpu.yml --profile ollama up -d; Remove-Item Env:AI_PROVIDER
  ```
  **Esperado:** o chat responde. As primeiras perguntas podem estourar o prazo, enquanto o modelo carrega.
- [ ] **20.7** Volte ao Gemini com `docker compose --profile ollama stop ollama` e `docker compose up -d aiapi`, e faça uma pergunta.
  **Esperado:** o chat responde.

## Encerramento

Os produtos `ZZ Roteiro UI` saem direto do banco (a aplicação não exclui produto), na ordem: itens e notas da NF-e, vendas, movimentações, entradas e produtos.

Os dados da segunda rodada também saem direto do banco, depois dos produtos `ZZ Roteiro 2`: os links de e-mail e os usuários `zz.`, e por último o colaborador e a empresa ZZ Roteiro 2 Filial.
