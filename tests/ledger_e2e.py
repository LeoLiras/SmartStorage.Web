#!/usr/bin/env python3
"""
Roteiro de ensaio do ledger de movimentacoes (issue #6).

Exercita os pontos de escrita de estoque pelo gateway e, depois de cada
operacao, confere no banco o que o ledger gravou e o saldo que sobrou.
Nao depende do estado inicial: cria os proprios produtos de teste, mede
deltas e remove o que criou no fim.

Uso:
    python tests/ledger_e2e.py              # roda tudo
    python tests/ledger_e2e.py --caso CT-08 # roda um caso
    python tests/ledger_e2e.py --manter     # nao remove os produtos de teste

Saida: relatorio por caso e codigo de saida 1 se houver falha.
"""

import argparse
import base64
import copy
import io
import json
import os
import re
import subprocess
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
import zipfile
from datetime import datetime, timedelta, timezone

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
GATEWAY = os.environ.get("SMARTSTORAGE_GATEWAY", "http://localhost:4480")
USUARIO = os.environ.get("SMARTSTORAGE_USER", "admin")
SENHA = os.environ.get("SMARTSTORAGE_PASSWORD", "admin123")
# Usuario sem papel de administrador, para os casos que conferem o 403.
USUARIO_COMUM = os.environ.get("SMARTSTORAGE_COMMON_USER", "usuario")
SENHA_COMUM = os.environ.get("SMARTSTORAGE_COMMON_PASSWORD", "usuario123")
# Administrador geral, para os casos que cadastram e desativam empresas.
USUARIO_GERAL = os.environ.get("SMARTSTORAGE_GENERAL_USER", "admingeral")
SENHA_GERAL = os.environ.get("SMARTSTORAGE_GENERAL_PASSWORD", "admingeral123")
# Caixa de entrada do compose, para os casos que abrem o link do e-mail.
MAILPIT = os.environ.get("SMARTSTORAGE_MAILPIT", "http://localhost:8025")
BANCO = "SmartStorageWeb.db"
SERVICO_SQL = "sqlserver"

PREFIXO = "ZZ Ensaio Automatizado"
EXECUCAO = datetime.now().strftime("%m%d%H%M%S")
DESCRICAO = "Produto criado pelo roteiro de ensaio do ledger. Pode ser removido."

ENTRADA, ALOCACAO, VENDA, PERDA, AJUSTE, DEVOLUCAO, TRANSFERENCIA = 0, 1, 2, 3, 4, 5, 6
NOME_TIPO = {0: "Entrada", 1: "Alocacao", 2: "Venda", 3: "Perda", 4: "Ajuste", 5: "Devolucao", 6: "Transferencia"}

TOLERANCIA_SEGUNDOS = 120


# --------------------------------------------------------------------------- #
# infraestrutura
# --------------------------------------------------------------------------- #

class Erro(Exception):
    pass


def senha_sa():
    caminho = os.path.join(REPO, ".env")
    with open(caminho, encoding="utf-8") as f:
        for linha in f:
            if linha.startswith("SQLSERVER_SA_PASSWORD="):
                return linha.split("=", 1)[1].strip()
    raise Erro("SQLSERVER_SA_PASSWORD nao encontrada no .env")


def sql(consulta):
    """Roda a consulta no container e devolve lista de listas de strings."""
    cmd = [
        "docker", "compose", "exec", "-T", SERVICO_SQL,
        "/opt/mssql-tools18/bin/sqlcmd",
        "-S", "localhost", "-U", "sa", "-P", senha_sa(),
        "-C", "-I", "-b", "-d", BANCO, "-h-1", "-W", "-s|",
        "-Q", "SET NOCOUNT ON; " + consulta,
    ]
    p = subprocess.run(cmd, cwd=REPO, capture_output=True, text=True,
                       encoding="utf-8", errors="replace")
    if p.returncode != 0:
        raise Erro("sqlcmd falhou: " + (p.stderr or p.stdout).strip())
    linhas = []
    for linha in p.stdout.splitlines():
        linha = linha.strip()
        if not linha or linha.startswith("Changed database"):
            continue
        linhas.append(linha.split("|"))
    return linhas


def http(metodo, caminho, corpo=None, token=None):
    """Devolve (status, objeto_json_ou_texto). Nao levanta em 4xx."""
    dados = None if corpo is None else json.dumps(corpo).encode("utf-8")
    req = urllib.request.Request(GATEWAY + caminho, data=dados, method=metodo)
    req.add_header("Content-Type", "application/json")
    if token:
        req.add_header("Authorization", "Bearer " + token)
    try:
        with urllib.request.urlopen(req, timeout=60) as r:
            bruto = r.read().decode("utf-8", "replace")
            status = r.status
    except urllib.error.HTTPError as e:
        bruto = e.read().decode("utf-8", "replace")
        status = e.code
    except urllib.error.URLError as e:
        raise Erro("gateway inacessivel em %s: %s" % (GATEWAY, e.reason))
    try:
        return status, json.loads(bruto)
    except ValueError:
        return status, bruto


def entrar(usuario=USUARIO, senha=SENHA):
    status, corpo = http("POST", "/api/auth/v1/signin",
                         {"userName": usuario, "password": senha})
    if status != 200 or not isinstance(corpo, dict) or not corpo.get("accessToken"):
        raise Erro("login falhou (HTTP %s): %s" % (status, corpo))
    return corpo["accessToken"]


# --------------------------------------------------------------------------- #
# leitura de estado
# --------------------------------------------------------------------------- #

def ultimo_movimento():
    return int(sql("SELECT ISNULL(MAX(PsmId),0) FROM dbo.ProductStockMovement")[0][0])


def hora_servidor():
    t = sql("SELECT CONVERT(varchar(23), GETDATE(), 121)")[0][0]
    return datetime.strptime(t, "%Y-%m-%d %H:%M:%S.%f")


def saldos(produto):
    """{None: deposito, shelf_id: quantidade}"""
    fora = {}
    dep = sql("SELECT ProQntd FROM dbo.Product WHERE ProId=%d" % produto)
    fora[None] = int(dep[0][0]) if dep else 0
    for linha in sql("SELECT EntSheId, EntQntd FROM dbo.Enter WHERE EntProId=%d" % produto):
        fora[int(linha[0])] = int(linha[1])
    return fora


def movimentos_depois(psm_id, produto=None):
    filtro = "PsmId > %d" % psm_id
    if produto is not None:
        filtro += " AND PsmProId = %d" % produto
    linhas = sql(
        "SELECT PsmId, PsmProId, ISNULL(CAST(PsmSheId AS varchar(10)),'NULL'), "
        "PsmType, PsmQntd, ISNULL(PsmReason,''), "
        "CONVERT(varchar(23), PsmDate, 121), ISNULL(CAST(PsmUseId AS varchar(20)),'NULL') "
        "FROM dbo.ProductStockMovement WHERE %s ORDER BY PsmId" % filtro)
    saida = []
    for l in linhas:
        saida.append({
            "id": int(l[0]),
            "produto": int(l[1]),
            "prateleira": None if l[2] == "NULL" else int(l[2]),
            "tipo": int(l[3]),
            "qntd": int(l[4]),
            "motivo": l[5],
            "data": datetime.strptime(l[6], "%Y-%m-%d %H:%M:%S.%f"),
            "autor": None if l[7] == "NULL" else int(l[7]),
        })
    return saida


def id_do_usuario(username):
    linhas = sql("SELECT id FROM dbo.[User] WHERE UseUsername = '%s'"
                 % username.replace("'", "''"))
    if not linhas:
        raise Erro("usuario %r nao encontrado no banco" % username)
    return int(linhas[0][0])


def apaga_produtos_de_teste(produtos):
    """A aplicacao nao exclui produto, de proposito: o historico do ledger precisa
    sobreviver. Os produtos do roteiro saem direto do banco, e so eles."""
    if not produtos:
        return
    alvo = "SELECT ProId FROM dbo.Product WHERE ProId IN (%s) AND ProName LIKE '%s%%'" % (
        ",".join(str(int(p)) for p in produtos), PREFIXO.replace("'", "''"))
    sql("SET XACT_ABORT ON; BEGIN TRAN; "
        "DELETE FROM dbo.InvoiceItem WHERE IniProId IN (%(alvo)s); "
        "DELETE i FROM dbo.Invoice i WHERE i.InvEmitenteNome LIKE '%(prefixo)s%%' "
        "AND NOT EXISTS (SELECT 1 FROM dbo.InvoiceItem n WHERE n.IniInvId = i.InvId); "
        "DELETE s FROM dbo.Sale s JOIN dbo.Enter e ON e.EntId = s.SalEntId WHERE e.EntProId IN (%(alvo)s); "
        "DELETE FROM dbo.ProductStockMovement WHERE PsmProId IN (%(alvo)s); "
        "DELETE FROM dbo.Enter WHERE EntProId IN (%(alvo)s); "
        "DELETE FROM dbo.Product WHERE ProId IN (%(alvo)s); "
        "COMMIT" % {"alvo": alvo, "prefixo": PREFIXO.replace("'", "''")})


def apaga_prateleiras_de_teste():
    """Prateleiras do roteiro saem so depois dos produtos, quando nada mais aponta para elas."""
    sql("DELETE FROM dbo.Shelf WHERE SheName LIKE '%s%%' "
        "AND NOT EXISTS (SELECT 1 FROM dbo.Enter e WHERE e.EntSheId = SheId) "
        "AND NOT EXISTS (SELECT 1 FROM dbo.ProductStockMovement m WHERE m.PsmSheId = SheId)"
        % PREFIXO.replace("'", "''"))


def entrada_de(produto, prateleira):
    linhas = sql("SELECT EntId, EntQntd, EntPrice FROM dbo.Enter "
                 "WHERE EntProId=%d AND EntSheId=%d" % (produto, prateleira))
    if not linhas:
        return None
    return {"id": int(linhas[0][0]), "qntd": int(linhas[0][1]),
            "preco": float(linhas[0][2])}


def total_vendas():
    return int(sql("SELECT COUNT(*) FROM dbo.Sale")[0][0])


# --------------------------------------------------------------------------- #
# relatorio
# --------------------------------------------------------------------------- #

class Relatorio:
    def __init__(self):
        self.casos = []
        self.atual = None

    def abre(self, codigo, titulo):
        self.atual = {"codigo": codigo, "titulo": titulo, "falhas": [],
                      "notas": [], "estado": "ok"}
        self.casos.append(self.atual)
        return self.atual

    def exige(self, condicao, descricao, detalhe=""):
        if condicao:
            return True
        self.atual["falhas"].append(descricao + (" | " + detalhe if detalhe else ""))
        self.atual["estado"] = "falha"
        return False

    def nota(self, texto):
        self.atual["notas"].append(texto)

    def lacuna(self, texto):
        self.atual["estado"] = "lacuna"
        self.atual["notas"].append(texto)

    def pula(self, texto):
        self.atual["estado"] = "pulado"
        self.atual["notas"].append(texto)

    def erro(self, texto):
        self.atual["estado"] = "falha"
        self.atual["falhas"].append(texto)

    def imprime(self):
        simbolo = {"ok": "PASSOU", "falha": "FALHOU", "lacuna": "LACUNA",
                   "pulado": "PULADO"}
        largura = max(len(c["titulo"]) for c in self.casos) if self.casos else 20
        print()
        print("=" * (largura + 30))
        for c in self.casos:
            print("%-7s %-6s %s" % (c["codigo"], simbolo[c["estado"]], c["titulo"]))
            for n in c["notas"]:
                print("           . %s" % n)
            for f in c["falhas"]:
                print("           X %s" % f)
        print("=" * (largura + 30))
        conta = {}
        for c in self.casos:
            conta[c["estado"]] = conta.get(c["estado"], 0) + 1
        print("total %d  |  passou %d  |  falhou %d  |  lacuna %d  |  pulado %d" % (
            len(self.casos), conta.get("ok", 0), conta.get("falha", 0),
            conta.get("lacuna", 0), conta.get("pulado", 0)))
        return conta.get("falha", 0)


R = Relatorio()


# --------------------------------------------------------------------------- #
# verificacoes transversais
# --------------------------------------------------------------------------- #

def confere_carimbo(movs):
    """Toda movimentacao marca a hora do servidor, e pares de transferencia
    compartilham o mesmo instante. Foi o bug de 2026-09-12."""
    if not movs:
        return
    agora = hora_servidor()
    for m in movs:
        desvio = abs((agora - m["data"]).total_seconds())
        R.exige(desvio <= TOLERANCIA_SEGUNDOS,
                "PsmDate de #%d fora do relogio do servidor" % m["id"],
                "gravado %s, servidor %s, desvio %.0fs" % (
                    m["data"], agora, desvio))
    if len(movs) == 2:
        R.exige(movs[0]["data"] == movs[1]["data"],
                "as duas pernas da transferencia tem carimbos diferentes",
                "%s vs %s" % (movs[0]["data"], movs[1]["data"]))


def confere_autor(ctx, movs):
    """Toda movimentacao grava como autor o usuario do token."""
    for m in movs:
        R.exige(m["autor"] == ctx.usuario,
                "PsmUseId de #%d diferente do usuario logado" % m["id"],
                "gravado %s, esperado %s (%s)" % (m["autor"], ctx.usuario, USUARIO))


def confere_invariante(produto, antes, esperado_por_local, movs):
    """saldo_depois == saldo_antes + soma dos lancamentos daquele local."""
    depois = saldos(produto)
    locais = set(antes) | set(depois) | {m["prateleira"] for m in movs}
    for local in locais:
        soma = sum(m["qntd"] for m in movs if m["prateleira"] == local)
        de = antes.get(local, 0)
        para = depois.get(local, 0)
        nome = "deposito" if local is None else "prateleira %d" % local
        R.exige(para == de + soma,
                "invariante quebrada no %s" % nome,
                "antes %d, ledger %+d, esperado %d, banco %d" % (
                    de, soma, de + soma, para))
        if local in esperado_por_local:
            R.exige(para == esperado_por_local[local],
                    "saldo final do %s diferente do esperado" % nome,
                    "esperado %d, banco %d" % (esperado_por_local[local], para))
    return depois


def confere_linhas(movs, esperadas):
    """esperadas: lista de (prateleira, tipo, qntd)"""
    obtidas = [(m["prateleira"], m["tipo"], m["qntd"]) for m in movs]
    ok = R.exige(obtidas == esperadas,
                 "lancamentos diferentes do esperado",
                 "esperado %s, gravado %s" % (
                     [(p, NOME_TIPO.get(t, t), q) for p, t, q in esperadas],
                     [(p, NOME_TIPO.get(t, t), q) for p, t, q in obtidas]))
    return ok


# --------------------------------------------------------------------------- #
# fixtures
# --------------------------------------------------------------------------- #

class Contexto:
    def __init__(self, token):
        self.token = token
        self.criados = []
        self.usuario = id_do_usuario(USUARIO)
        self.funcionario = self.primeiro_funcionario()
        self.prateleira_a, self.prateleira_b = self.duas_prateleiras()

    def api(self, metodo, caminho, corpo=None):
        return http(metodo, caminho, corpo, self.token)

    def primeiro_funcionario(self):
        status, corpo = self.api("GET", "/api/storage/employees/v1")
        if status == 200 and isinstance(corpo, list) and corpo:
            return corpo[0].get("id")
        return None

    def duas_prateleiras(self):
        status, corpo = self.api("GET", "/api/storage/shelf/v1")
        if status != 200 or not isinstance(corpo, list) or len(corpo) < 2:
            raise Erro("preciso de pelo menos duas prateleiras cadastradas")
        return corpo[0]["id"], corpo[1]["id"]

    def cria_produto(self, qntd, sufixo, minimo=0, volume=0.01, preco_inicial=None):
        nome = "%s %s %s" % (PREFIXO, EXECUCAO, sufixo)
        corpo = {
            "name": nome,
            "descricao": DESCRICAO,
            "dateRegister": datetime.now().isoformat(),
            "qntd": qntd,
            "minimumStock": minimo,
            "volume": volume,
            "precoInicial": preco_inicial,
            "employeeId": self.funcionario,
            "proImage": None,
        }
        status, resposta = self.api("POST", "/api/storage/products/v1", corpo)
        if status != 200 or not isinstance(resposta, dict):
            raise Erro("falhou criar produto de teste (HTTP %s): %s" % (status, resposta))
        pid = resposta.get("id")
        if not pid:
            linhas = sql("SELECT MAX(ProId) FROM dbo.Product WHERE ProName = '%s'"
                         % nome.replace("'", "''"))
            if not linhas or linhas[0][0] in ("NULL", ""):
                raise Erro("produto %r nao encontrado depois do POST" % nome)
            pid = int(linhas[0][0])
        self.criados.append(pid)
        return pid

    def limpa(self):
        apaga_produtos_de_teste(self.criados)
        apaga_prateleiras_de_teste()
        return list(self.criados)


# --------------------------------------------------------------------------- #
# casos
# --------------------------------------------------------------------------- #

CASOS = []


def caso(codigo, titulo):
    def decorador(fn):
        CASOS.append((codigo, titulo, fn))
        return fn
    return decorador


@caso("CT-01", "Criar produto com quantidade maior que zero")
def ct01(ctx):
    marca = ultimo_movimento()
    pid = ctx.cria_produto(10, "CT01")
    movs = movimentos_depois(marca, pid)
    confere_linhas(movs, [(None, ENTRADA, 10)])
    confere_carimbo(movs)
    confere_autor(ctx, movs)
    confere_invariante(pid, {None: 0}, {None: 10}, movs)


@caso("CT-02", "Criar produto com quantidade zero")
def ct02(ctx):
    marca = ultimo_movimento()
    pid = ctx.cria_produto(0, "CT02")
    movs = movimentos_depois(marca, pid)
    confere_linhas(movs, [])
    R.exige(saldos(pid)[None] == 0, "produto novo com saldo diferente de zero")


@caso("CT-03", "Ajuste para cima")
def ct03(ctx):
    pid = ctx.cria_produto(10, "CT03")
    antes = saldos(pid)
    marca = ultimo_movimento()
    status, _ = ctx.api("POST", "/api/storage/products/v1/%d/adjust-stock" % pid,
                        {"quantity": 25, "reason": "Recontagem do roteiro"})
    R.exige(status == 200, "ajuste para cima recusado", "HTTP %s" % status)
    movs = movimentos_depois(marca, pid)
    confere_linhas(movs, [(None, AJUSTE, 15)])
    confere_carimbo(movs)
    confere_autor(ctx, movs)
    confere_invariante(pid, antes, {None: 25}, movs)
    if movs:
        R.exige(movs[0]["motivo"] == "Recontagem do roteiro",
                "motivo nao gravado no ajuste", "gravado %r" % movs[0]["motivo"])


@caso("CT-04", "Ajuste para baixo")
def ct04(ctx):
    pid = ctx.cria_produto(30, "CT04")
    antes = saldos(pid)
    marca = ultimo_movimento()
    status, _ = ctx.api("POST", "/api/storage/products/v1/%d/adjust-stock" % pid,
                        {"quantity": 12, "reason": "Perda no roteiro"})
    R.exige(status == 200, "ajuste para baixo recusado", "HTTP %s" % status)
    movs = movimentos_depois(marca, pid)
    confere_linhas(movs, [(None, AJUSTE, -18)])
    confere_carimbo(movs)
    confere_autor(ctx, movs)
    confere_invariante(pid, antes, {None: 12}, movs)


@caso("CT-05", "Ajuste sem motivo")
def ct05(ctx):
    pid = ctx.cria_produto(10, "CT05")
    antes = saldos(pid)
    marca = ultimo_movimento()
    status, corpo = ctx.api("POST", "/api/storage/products/v1/%d/adjust-stock" % pid,
                            {"quantity": 20, "reason": ""})
    R.exige(status == 400, "ajuste sem motivo foi aceito", "HTTP %s" % status)
    confere_linhas(movimentos_depois(marca, pid), [])
    R.exige(saldos(pid) == antes, "saldo mudou numa operacao que devia falhar")
    R.nota("mensagem: %s" % corpo)


@caso("CT-06", "Ajuste igual ao saldo atual do deposito")
def ct06(ctx):
    pid = ctx.cria_produto(10, "CT06")
    antes = saldos(pid)
    marca = ultimo_movimento()
    status, corpo = ctx.api("POST", "/api/storage/products/v1/%d/adjust-stock" % pid,
                            {"quantity": 10, "reason": "Sem mudanca"})
    R.exige(status == 400, "ajuste de delta zero foi aceito", "HTTP %s" % status)
    confere_linhas(movimentos_depois(marca, pid), [])
    R.exige(saldos(pid) == antes, "saldo mudou numa operacao que devia falhar")
    R.nota("mensagem: %s" % corpo)


@caso("CT-07", "Ajuste com quantidade negativa")
def ct07(ctx):
    pid = ctx.cria_produto(10, "CT07")
    antes = saldos(pid)
    marca = ultimo_movimento()
    status, corpo = ctx.api("POST", "/api/storage/products/v1/%d/adjust-stock" % pid,
                            {"quantity": -5, "reason": "Negativo"})
    R.exige(status == 400, "ajuste negativo foi aceito", "HTTP %s" % status)
    confere_linhas(movimentos_depois(marca, pid), [])
    R.exige(saldos(pid) == antes, "saldo mudou numa operacao que devia falhar")
    R.nota("mensagem: %s" % corpo)


@caso("CT-08", "Alocar do deposito para prateleira")
def ct08(ctx):
    pid = ctx.cria_produto(20, "CT08")
    antes = saldos(pid)
    marca = ultimo_movimento()
    status, _ = ctx.api("POST", "/api/storage/shelf/v1/allocation", {
        "productId": pid, "shelfId": ctx.prateleira_a,
        "productQuantity": 8, "productPrice": 19.9,
        "dateEnter": datetime.now().isoformat(),
    })
    R.exige(status == 200, "alocacao recusada", "HTTP %s" % status)
    movs = movimentos_depois(marca, pid)
    confere_linhas(movs, [(None, ALOCACAO, -8), (ctx.prateleira_a, ALOCACAO, 8)])
    confere_carimbo(movs)
    confere_autor(ctx, movs)
    confere_invariante(pid, antes, {None: 12, ctx.prateleira_a: 8}, movs)
    ent = entrada_de(pid, ctx.prateleira_a)
    R.exige(ent is not None, "Enter nao foi criado na alocacao")
    if ent:
        R.exige(abs(ent["preco"] - 19.9) < 0.001,
                "EntPrice nao gravado na alocacao", "gravado %s" % ent["preco"])


@caso("CT-09", "Alocar mais que o saldo do deposito")
def ct09(ctx):
    pid = ctx.cria_produto(5, "CT09")
    antes = saldos(pid)
    marca = ultimo_movimento()
    status, corpo = ctx.api("POST", "/api/storage/shelf/v1/allocation", {
        "productId": pid, "shelfId": ctx.prateleira_a,
        "productQuantity": 50, "productPrice": 10.0,
        "dateEnter": datetime.now().isoformat(),
    })
    R.exige(status == 400, "alocacao acima do saldo foi aceita", "HTTP %s" % status)
    confere_linhas(movimentos_depois(marca, pid), [])
    R.exige(saldos(pid) == antes, "saldo mudou numa operacao que devia falhar")
    R.exige(entrada_de(pid, ctx.prateleira_a) is None,
            "Enter foi criado mesmo com a operacao recusada")
    R.nota("mensagem: %s" % corpo)


@caso("CT-10", "Alocar produto que ja esta na prateleira")
def ct10(ctx):
    pid = ctx.cria_produto(20, "CT10")
    ctx.api("POST", "/api/storage/shelf/v1/allocation", {
        "productId": pid, "shelfId": ctx.prateleira_a,
        "productQuantity": 6, "productPrice": 30.0,
        "dateEnter": datetime.now().isoformat(),
    })
    antes = saldos(pid)
    marca = ultimo_movimento()
    status, _ = ctx.api("POST", "/api/storage/shelf/v1/allocation", {
        "productId": pid, "shelfId": ctx.prateleira_a,
        "productQuantity": 4, "productPrice": 11.0,
        "dateEnter": datetime.now().isoformat(),
    })
    R.exige(status == 200, "segunda alocacao recusada", "HTTP %s" % status)
    movs = movimentos_depois(marca, pid)
    confere_linhas(movs, [(None, ALOCACAO, -4), (ctx.prateleira_a, ALOCACAO, 4)])
    confere_carimbo(movs)
    confere_autor(ctx, movs)
    confere_invariante(pid, antes, {None: 10, ctx.prateleira_a: 10}, movs)
    quantas = len(sql("SELECT EntId FROM dbo.Enter WHERE EntProId=%d AND EntSheId=%d"
                      % (pid, ctx.prateleira_a)))
    R.exige(quantas == 1, "criou um Enter novo em vez de somar no existente",
            "%d registros" % quantas)
    ent = entrada_de(pid, ctx.prateleira_a)
    if ent:
        R.nota("EntPrice passou de 30,00 para %.2f: repreco e intencional, "
               "a alocacao tambem edita o preco do local" % ent["preco"])


@caso("CT-11", "Desfazer alocacao com saldo na prateleira")
def ct11(ctx):
    pid = ctx.cria_produto(20, "CT11")
    ctx.api("POST", "/api/storage/shelf/v1/allocation", {
        "productId": pid, "shelfId": ctx.prateleira_a,
        "productQuantity": 15, "productPrice": 25.0,
        "dateEnter": datetime.now().isoformat(),
    })
    ent = entrada_de(pid, ctx.prateleira_a)
    if not R.exige(ent is not None, "pre-condicao falhou: Enter nao existe"):
        return
    antes = saldos(pid)
    marca = ultimo_movimento()
    status, _ = ctx.api("PUT", "/api/storage/shelf/v1/allocation/%d" % ent["id"], {})
    R.exige(status == 200, "desfazer recusado", "HTTP %s" % status)
    movs = movimentos_depois(marca, pid)
    confere_linhas(movs, [(ctx.prateleira_a, ALOCACAO, -15), (None, ALOCACAO, 15)])
    confere_carimbo(movs)
    confere_autor(ctx, movs)
    confere_invariante(pid, antes, {None: 20, ctx.prateleira_a: 0}, movs)
    R.nota("devolve o EntQntd inteiro, nao uma parte")


@caso("CT-12", "Desfazer alocacao com prateleira zerada")
def ct12(ctx):
    pid = ctx.cria_produto(20, "CT12")
    ctx.api("POST", "/api/storage/shelf/v1/allocation", {
        "productId": pid, "shelfId": ctx.prateleira_a,
        "productQuantity": 5, "productPrice": 12.0,
        "dateEnter": datetime.now().isoformat(),
    })
    ent = entrada_de(pid, ctx.prateleira_a)
    if not R.exige(ent is not None, "pre-condicao falhou: Enter nao existe"):
        return
    ctx.api("PUT", "/api/storage/shelf/v1/allocation/%d" % ent["id"], {})
    antes = saldos(pid)
    marca = ultimo_movimento()
    status, _ = ctx.api("PUT", "/api/storage/shelf/v1/allocation/%d" % ent["id"], {})
    movs = movimentos_depois(marca, pid)
    confere_linhas(movs, [])
    R.exige(saldos(pid) == antes, "saldo mudou desfazendo prateleira ja zerada")
    R.nota("HTTP %s, sem lancamento: a guarda EntQntd > 0 segurou" % status)


@caso("CT-13", "Registrar venda")
def ct13(ctx):
    pid = ctx.cria_produto(20, "CT13")
    ctx.api("POST", "/api/storage/shelf/v1/allocation", {
        "productId": pid, "shelfId": ctx.prateleira_a,
        "productQuantity": 10, "productPrice": 40.0,
        "dateEnter": datetime.now().isoformat(),
    })
    ent = entrada_de(pid, ctx.prateleira_a)
    if not R.exige(ent is not None, "pre-condicao falhou: Enter nao existe"):
        return
    antes = saldos(pid)
    vendas = total_vendas()
    marca = ultimo_movimento()
    status, _ = ctx.api("POST", "/api/storage/sales/v1", {
        "idEnter": ent["id"], "productId": pid, "qntd": 3,
        "dateSale": datetime.now().isoformat(),
    })
    R.exige(status == 200, "venda recusada", "HTTP %s" % status)
    movs = movimentos_depois(marca, pid)
    confere_linhas(movs, [(ctx.prateleira_a, VENDA, -3)])
    confere_carimbo(movs)
    confere_autor(ctx, movs)
    confere_invariante(pid, antes, {None: 10, ctx.prateleira_a: 7}, movs)
    R.exige(total_vendas() == vendas + 1, "linha em Sale nao foi criada")


@caso("CT-14", "Venda acima do saldo da prateleira")
def ct14(ctx):
    pid = ctx.cria_produto(20, "CT14")
    ctx.api("POST", "/api/storage/shelf/v1/allocation", {
        "productId": pid, "shelfId": ctx.prateleira_a,
        "productQuantity": 4, "productPrice": 40.0,
        "dateEnter": datetime.now().isoformat(),
    })
    ent = entrada_de(pid, ctx.prateleira_a)
    if not R.exige(ent is not None, "pre-condicao falhou: Enter nao existe"):
        return
    antes = saldos(pid)
    vendas = total_vendas()
    marca = ultimo_movimento()
    status, corpo = ctx.api("POST", "/api/storage/sales/v1", {
        "idEnter": ent["id"], "productId": pid, "qntd": 99,
        "dateSale": datetime.now().isoformat(),
    })
    R.exige(status == 400, "venda acima do saldo foi aceita", "HTTP %s" % status)
    confere_linhas(movimentos_depois(marca, pid), [])
    R.exige(saldos(pid) == antes, "saldo mudou numa operacao que devia falhar")
    R.exige(total_vendas() == vendas, "linha em Sale criada numa venda recusada")
    R.nota("mensagem: %s" % corpo)


def _venda_pronta(ctx, sufixo, na_prateleira, quantidade):
    pid = ctx.cria_produto(na_prateleira + 5, "%s" % sufixo)
    ctx.api("POST", "/api/storage/shelf/v1/allocation", {
        "productId": pid, "shelfId": ctx.prateleira_a,
        "productQuantity": na_prateleira, "productPrice": 50.0,
        "dateEnter": datetime.now().isoformat(),
    })
    ent = entrada_de(pid, ctx.prateleira_a)
    if ent is None:
        return None, None, None
    status, _ = ctx.api("POST", "/api/storage/sales/v1", {
        "idEnter": ent["id"], "productId": pid, "qntd": quantidade,
        "dateSale": datetime.now().isoformat(),
    })
    if status != 200:
        return pid, ent, None
    linhas = sql("SELECT MAX(SalId) FROM dbo.Sale WHERE SalEntId=%d" % ent["id"])
    return pid, ent, int(linhas[0][0])


@caso("CT-15", "Editar venda aumentando a quantidade")
def ct15(ctx):
    pid, ent, venda = _venda_pronta(ctx, "CT15", 20, 5)
    if not R.exige(venda is not None, "pre-condicao falhou: venda nao criada"):
        return
    antes = saldos(pid)
    marca = ultimo_movimento()
    status, _ = ctx.api("PUT", "/api/storage/sales/v1/%d" % venda,
                        {"idEnter": ent["id"], "productId": pid, "qntd": 9})
    R.exige(status == 200, "edicao da venda recusada", "HTTP %s" % status)
    movs = movimentos_depois(marca, pid)
    confere_linhas(movs, [(ctx.prateleira_a, VENDA, -4)])
    confere_carimbo(movs)
    confere_autor(ctx, movs)
    confere_invariante(pid, antes, {ctx.prateleira_a: 11}, movs)


@caso("CT-16", "Editar venda reduzindo a quantidade")
def ct16(ctx):
    pid, ent, venda = _venda_pronta(ctx, "CT16", 20, 9)
    if not R.exige(venda is not None, "pre-condicao falhou: venda nao criada"):
        return
    antes = saldos(pid)
    marca = ultimo_movimento()
    status, _ = ctx.api("PUT", "/api/storage/sales/v1/%d" % venda,
                        {"idEnter": ent["id"], "productId": pid, "qntd": 4})
    R.exige(status == 200, "edicao da venda recusada", "HTTP %s" % status)
    movs = movimentos_depois(marca, pid)
    confere_linhas(movs, [(ctx.prateleira_a, VENDA, 5)])
    confere_carimbo(movs)
    confere_autor(ctx, movs)
    confere_invariante(pid, antes, {ctx.prateleira_a: 16}, movs)


@caso("CT-17", "Editar venda com a mesma quantidade")
def ct17(ctx):
    pid, ent, venda = _venda_pronta(ctx, "CT17", 20, 6)
    if not R.exige(venda is not None, "pre-condicao falhou: venda nao criada"):
        return
    antes = saldos(pid)
    marca = ultimo_movimento()
    status, _ = ctx.api("PUT", "/api/storage/sales/v1/%d" % venda,
                        {"idEnter": ent["id"], "productId": pid, "qntd": 6})
    R.exige(status == 200, "edicao sem mudanca recusada", "HTTP %s" % status)
    confere_linhas(movimentos_depois(marca, pid), [])
    R.exige(saldos(pid) == antes, "saldo mudou numa edicao de delta zero")
    R.nota("delta zero nao chega ao repositorio, so SaveChanges")


@caso("CT-18", "Excluir venda")
def ct18(ctx):
    pid, ent, venda = _venda_pronta(ctx, "CT18", 20, 7)
    if not R.exige(venda is not None, "pre-condicao falhou: venda nao criada"):
        return
    antes = saldos(pid)
    vendas = total_vendas()
    marca = ultimo_movimento()
    status, _ = ctx.api("DELETE", "/api/storage/sales/v1/%d" % venda)
    R.exige(status == 200, "exclusao da venda recusada", "HTTP %s" % status)
    movs = movimentos_depois(marca, pid)
    confere_linhas(movs, [(ctx.prateleira_a, VENDA, 7)])
    confere_carimbo(movs)
    confere_autor(ctx, movs)
    confere_invariante(pid, antes, {ctx.prateleira_a: 20}, movs)
    R.exige(total_vendas() == vendas - 1, "linha em Sale nao foi removida")
    R.nota("estorno entra como lancamento novo; o -7 original permanece")


@caso("CT-19", "Excluir produto nao e permitido")
def ct19(ctx):
    pid = ctx.cria_produto(20, "CT19")
    ctx.api("POST", "/api/storage/shelf/v1/allocation", {
        "productId": pid, "shelfId": ctx.prateleira_a,
        "productQuantity": 10, "productPrice": 15.0,
        "dateEnter": datetime.now().isoformat(),
    })
    ent = entrada_de(pid, ctx.prateleira_a)
    if ent:
        ctx.api("POST", "/api/storage/sales/v1", {
            "idEnter": ent["id"], "productId": pid, "qntd": 2,
            "dateSale": datetime.now().isoformat(),
        })
    antes = len(movimentos_depois(0, pid))
    R.exige(antes > 0, "pre-condicao falhou: produto sem movimentacoes")
    status, _ = ctx.api("DELETE", "/api/storage/products/v1/%d" % pid)
    R.exige(status >= 400, "o DELETE do produto foi aceito", "HTTP %s" % status)
    existe = sql("SELECT ProId FROM dbo.Product WHERE ProId=%d" % pid)
    R.exige(bool(existe), "produto sumiu da base depois do DELETE")
    depois = len(movimentos_depois(0, pid))
    R.exige(depois == antes, "movimentacoes do produto mudaram depois do DELETE",
            "%d antes, %d depois" % (antes, depois))
    R.nota("HTTP %s; produto e %d movimentacoes preservados" % (status, depois))


def _aloca(ctx, pid, prateleira, quantidade, preco):
    status, _ = ctx.api("POST", "/api/storage/shelf/v1/allocation", {
        "productId": pid, "shelfId": prateleira,
        "productQuantity": quantidade, "productPrice": preco,
        "dateEnter": datetime.now().isoformat(),
    })
    return status


def _transfere(ctx, entrada, destino):
    return ctx.api("POST", "/api/storage/shelf/v1/allocation/%d/transfer" % entrada, {"shelfId": destino})


@caso("CT-20", "Transferir saldo inteiro para prateleira sem o produto")
def ct20(ctx):
    pid = ctx.cria_produto(20, "CT20")
    R.exige(_aloca(ctx, pid, ctx.prateleira_a, 8, 19.9) == 200, "pre-condicao falhou: alocacao recusada")
    origem = entrada_de(pid, ctx.prateleira_a)
    if not R.exige(origem is not None, "pre-condicao falhou: entrada de origem nao criada"):
        return
    R.exige(entrada_de(pid, ctx.prateleira_b) is None, "pre-condicao falhou: destino ja tinha o produto")
    antes = saldos(pid)
    marca = ultimo_movimento()
    status, _ = _transfere(ctx, origem["id"], ctx.prateleira_b)
    R.exige(status == 200, "transferencia recusada", "HTTP %s" % status)
    movs = movimentos_depois(marca, pid)
    confere_linhas(movs, [(ctx.prateleira_a, TRANSFERENCIA, -8), (ctx.prateleira_b, TRANSFERENCIA, 8)])
    confere_carimbo(movs)
    confere_autor(ctx, movs)
    confere_invariante(pid, antes, {None: 12, ctx.prateleira_a: 0, ctx.prateleira_b: 8}, movs)
    destino = entrada_de(pid, ctx.prateleira_b)
    if R.exige(destino is not None, "Enter do destino nao foi criado"):
        R.exige(abs(destino["preco"] - 19.9) < 0.001,
                "destino novo nao herdou o preco da origem", "gravado %s" % destino["preco"])


def _edita_produto(ctx, pid, sufixo, ajuste):
    nome = "%s %s %s" % (PREFIXO, EXECUCAO, sufixo)
    corpo = {
        "name": nome,
        "descricao": DESCRICAO,
        "employeeId": ctx.funcionario,
        "proImage": None,
        "stockAdjustment": ajuste,
    }
    status, resposta = ctx.api("PUT", "/api/storage/products/v1/%d" % pid, corpo)
    return nome, status, resposta


def _nome_do_produto(pid):
    return sql("SELECT ProName FROM dbo.Product WHERE ProId=%d" % pid)[0][0]


@caso("CT-21", "Editar produto e ajustar estoque no mesmo submit")
def ct21(ctx):
    pid = ctx.cria_produto(10, "CT21")
    antes = saldos(pid)
    marca = ultimo_movimento()
    nome, status, _ = _edita_produto(ctx, pid, "CT21 editado",
                                     {"quantity": 14, "reason": "Recontagem na edicao"})
    R.exige(status == 200, "edicao com ajuste recusada", "HTTP %s" % status)
    movs = movimentos_depois(marca, pid)
    confere_linhas(movs, [(None, AJUSTE, 4)])
    confere_carimbo(movs)
    confere_autor(ctx, movs)
    confere_invariante(pid, antes, {None: 14}, movs)
    R.exige(_nome_do_produto(pid) == nome, "a edicao nao foi gravada junto com o ajuste")
    if movs:
        R.exige(movs[0]["motivo"] == "Recontagem na edicao",
                "motivo nao gravado no ajuste da edicao", "gravado %r" % movs[0]["motivo"])


@caso("CT-22", "Ajuste invalido no submit nao grava a edicao")
def ct22(ctx):
    pid = ctx.cria_produto(10, "CT22")
    nome_antes = _nome_do_produto(pid)
    antes = saldos(pid)
    marca = ultimo_movimento()
    _, status, corpo = _edita_produto(ctx, pid, "CT22 editado",
                                      {"quantity": 10, "reason": "Sem mudanca"})
    R.exige(status == 400, "edicao com ajuste de delta zero foi aceita", "HTTP %s" % status)
    confere_linhas(movimentos_depois(marca, pid), [])
    R.exige(saldos(pid) == antes, "saldo mudou numa operacao que devia falhar")
    R.exige(_nome_do_produto(pid) == nome_antes,
            "o nome foi gravado mesmo com o ajuste recusado",
            "antes %r, depois %r" % (nome_antes, _nome_do_produto(pid)))
    R.nota("mensagem: %s" % corpo)


def _saldos_na_api(vo):
    return (vo.get("qntd"), vo.get("shelvesQntd"), vo.get("totalQntd"))


@caso("CT-23", "Saldo total do produto exposto na API")
def ct23(ctx):
    pid = ctx.cria_produto(10, "CT23")
    status, _ = ctx.api("POST", "/api/storage/shelf/v1/allocation", {
        "productId": pid, "shelfId": ctx.prateleira_a,
        "productQuantity": 4, "productPrice": 12.5,
        "dateEnter": datetime.now().isoformat(),
    })
    R.exige(status == 200, "alocacao recusada", "HTTP %s" % status)
    banco = saldos(pid)
    esperado = (banco[None], sum(q for local, q in banco.items() if local is not None))
    esperado = esperado + (esperado[0] + esperado[1],)
    R.exige(esperado == (6, 4, 10), "saldos do banco diferentes do preparado", "banco %s" % (esperado,))

    status, vo = ctx.api("GET", "/api/storage/products/v1/%d" % pid)
    R.exige(status == 200 and isinstance(vo, dict), "busca do produto recusada", "HTTP %s" % status)
    if isinstance(vo, dict):
        R.exige(_saldos_na_api(vo) == esperado,
                "saldos do produto por id diferentes do banco",
                "api (deposito, prateleiras, total) %s, banco %s" % (_saldos_na_api(vo), esperado))

    status, lista = ctx.api("GET", "/api/storage/products/v1")
    item = next((p for p in lista if p.get("id") == pid), None) if isinstance(lista, list) else None
    R.exige(item is not None, "produto ausente na listagem", "HTTP %s" % status)
    if item:
        R.exige(_saldos_na_api(item) == esperado,
                "saldos do produto na listagem diferentes do banco",
                "api (deposito, prateleiras, total) %s, banco %s" % (_saldos_na_api(item), esperado))


def _devolve(ctx, venda, quantidade):
    return ctx.api("POST", "/api/storage/sales/v1/%d/return" % venda, {"quantity": quantidade})


def _devolvido_no_banco(venda):
    return int(sql("SELECT SalReturnedQntd FROM dbo.Sale WHERE SalId=%d" % venda)[0][0])


def _venda_na_listagem(ctx, venda):
    status, lista = ctx.api("GET", "/api/storage/sales/v1")
    if status != 200 or not isinstance(lista, list):
        raise Erro("listagem de vendas recusada (HTTP %s)" % status)
    return next((v for v in lista if v.get("id") == venda), None)


@caso("CT-24", "Devolucao parcial de venda")
def ct24(ctx):
    pid, ent, venda = _venda_pronta(ctx, "CT24", 20, 7)
    if not R.exige(venda is not None, "pre-condicao falhou: venda nao criada"):
        return
    antes = saldos(pid)
    marca = ultimo_movimento()
    status, _ = _devolve(ctx, venda, 3)
    R.exige(status == 200, "devolucao parcial recusada", "HTTP %s" % status)
    movs = movimentos_depois(marca, pid)
    confere_linhas(movs, [(None, DEVOLUCAO, 3)])
    confere_carimbo(movs)
    confere_autor(ctx, movs)
    confere_invariante(pid, antes, {None: 8, ctx.prateleira_a: 13}, movs)
    if movs:
        R.exige(movs[0]["motivo"] == "Devolução da venda %d" % venda,
                "motivo da devolucao nao aponta para a venda", "gravado %r" % movs[0]["motivo"])
    R.exige(_devolvido_no_banco(venda) == 3, "SalReturnedQntd nao registrou a devolucao",
            "gravado %s" % _devolvido_no_banco(venda))
    item = _venda_na_listagem(ctx, venda)
    R.exige(item is not None, "venda parcialmente devolvida sumiu da listagem")
    if item:
        R.exige((item.get("qntd"), item.get("returnedQntd"), item.get("netQntd")) == (7, 3, 4),
                "quantidades da venda na listagem erradas",
                "api (vendida, devolvida, liquida) %s" % ((item.get("qntd"), item.get("returnedQntd"), item.get("netQntd")),))
        R.exige(abs(float(item.get("saleTotal", 0)) - 200.0) < 0.001,
                "total da venda nao desconta a devolucao", "api %s, esperado 200.00" % item.get("saleTotal"))


@caso("CT-25", "Devolucao total tira a venda da listagem")
def ct25(ctx):
    pid, ent, venda = _venda_pronta(ctx, "CT25", 10, 4)
    if not R.exige(venda is not None, "pre-condicao falhou: venda nao criada"):
        return
    antes = saldos(pid)
    marca = ultimo_movimento()
    status, _ = _devolve(ctx, venda, 4)
    R.exige(status == 200, "devolucao total recusada", "HTTP %s" % status)
    movs = movimentos_depois(marca, pid)
    confere_linhas(movs, [(None, DEVOLUCAO, 4)])
    confere_invariante(pid, antes, {None: 9, ctx.prateleira_a: 6}, movs)
    R.exige(_venda_na_listagem(ctx, venda) is None, "venda totalmente devolvida ainda aparece na listagem")
    R.exige(bool(sql("SELECT SalId FROM dbo.Sale WHERE SalId=%d" % venda)),
            "venda totalmente devolvida foi apagada do banco")
    status, _ = ctx.api("GET", "/api/storage/sales/v1/%d" % venda)
    R.exige(status == 200, "venda totalmente devolvida nao pode mais ser consultada por id", "HTTP %s" % status)


@caso("CT-26", "Devolucao acima do que resta da venda")
def ct26(ctx):
    pid, ent, venda = _venda_pronta(ctx, "CT26", 10, 5)
    if not R.exige(venda is not None, "pre-condicao falhou: venda nao criada"):
        return
    _devolve(ctx, venda, 2)
    antes = saldos(pid)
    marca = ultimo_movimento()
    status, corpo = _devolve(ctx, venda, 4)
    R.exige(status == 400, "devolucao acima do restante foi aceita", "HTTP %s" % status)
    confere_linhas(movimentos_depois(marca, pid), [])
    R.exige(saldos(pid) == antes, "saldo mudou numa operacao que devia falhar")
    R.exige(_devolvido_no_banco(venda) == 2, "SalReturnedQntd mudou numa devolucao recusada")
    R.nota("mensagem: %s" % corpo)


@caso("CT-27", "Venda com devolucao nao pode ser cancelada nem reduzida abaixo do devolvido")
def ct27(ctx):
    pid, ent, venda = _venda_pronta(ctx, "CT27", 10, 6)
    if not R.exige(venda is not None, "pre-condicao falhou: venda nao criada"):
        return
    _devolve(ctx, venda, 3)
    antes = saldos(pid)
    marca = ultimo_movimento()
    status, corpo = ctx.api("DELETE", "/api/storage/sales/v1/%d" % venda)
    R.exige(status == 400, "cancelamento de venda com devolucao foi aceito", "HTTP %s" % status)
    R.exige(bool(sql("SELECT SalId FROM dbo.Sale WHERE SalId=%d" % venda)), "venda com devolucao foi apagada")
    status2, corpo2 = ctx.api("PUT", "/api/storage/sales/v1/%d" % venda, {"qntd": 2})
    R.exige(status2 == 400, "edicao abaixo do devolvido foi aceita", "HTTP %s" % status2)
    confere_linhas(movimentos_depois(marca, pid), [])
    R.exige(saldos(pid) == antes, "saldo mudou numa operacao que devia falhar")
    R.nota("cancelar: %s | editar: %s" % (corpo, corpo2))


@caso("CT-28", "Transferir para prateleira que ja teve o produto")
def ct28(ctx):
    pid = ctx.cria_produto(20, "CT28")
    R.exige(_aloca(ctx, pid, ctx.prateleira_b, 3, 30.0) == 200, "pre-condicao falhou: alocacao recusada")
    anterior = entrada_de(pid, ctx.prateleira_b)
    if not R.exige(anterior is not None, "pre-condicao falhou: entrada nao criada"):
        return
    ctx.api("PUT", "/api/storage/shelf/v1/allocation/%d" % anterior["id"])
    R.exige(_aloca(ctx, pid, ctx.prateleira_a, 5, 10.0) == 200,
            "pre-condicao falhou: alocacao recusada depois de zerar a outra prateleira")
    origem = entrada_de(pid, ctx.prateleira_a)
    if not R.exige(origem is not None and entrada_de(pid, ctx.prateleira_b)["qntd"] == 0,
                   "pre-condicao falhou: destino devia existir com saldo zero"):
        return
    antes = saldos(pid)
    marca = ultimo_movimento()
    status, _ = _transfere(ctx, origem["id"], ctx.prateleira_b)
    R.exige(status == 200, "transferencia recusada", "HTTP %s" % status)
    movs = movimentos_depois(marca, pid)
    confere_linhas(movs, [(ctx.prateleira_a, TRANSFERENCIA, -5), (ctx.prateleira_b, TRANSFERENCIA, 5)])
    confere_carimbo(movs)
    confere_invariante(pid, antes, {ctx.prateleira_a: 0, ctx.prateleira_b: 5}, movs)
    destino = entrada_de(pid, ctx.prateleira_b)
    if destino:
        R.exige(abs(destino["preco"] - 10.0) < 0.001,
                "destino manteve o preco antigo em vez do preco da origem", "gravado %s, esperado 10.00" % destino["preco"])
    enters = int(sql("SELECT COUNT(*) FROM dbo.Enter WHERE EntProId=%d AND EntSheId=%d" % (pid, ctx.prateleira_b))[0][0])
    R.exige(enters == 1, "transferencia criou outro Enter no destino", "%d linhas" % enters)


@caso("CT-29", "Transferencias invalidas nao gravam nada")
def ct29(ctx):
    pid = ctx.cria_produto(20, "CT29")
    _aloca(ctx, pid, ctx.prateleira_a, 6, 10.0)
    origem = entrada_de(pid, ctx.prateleira_a)
    if not R.exige(origem is not None, "pre-condicao falhou: entrada nao criada"):
        return
    antes = saldos(pid)
    marca = ultimo_movimento()
    mesma, m1 = _transfere(ctx, origem["id"], ctx.prateleira_a)
    R.exige(mesma == 400, "transferencia para a mesma prateleira foi aceita", "HTTP %s" % mesma)
    inexistente, m2 = _transfere(ctx, origem["id"], 999999)
    R.exige(inexistente == 400, "transferencia para prateleira inexistente foi aceita", "HTTP %s" % inexistente)
    sem_destino, m3 = _transfere(ctx, origem["id"], 0)
    R.exige(sem_destino == 400, "transferencia sem destino foi aceita", "HTTP %s" % sem_destino)
    confere_linhas(movimentos_depois(marca, pid), [])
    R.exige(saldos(pid) == antes, "saldo mudou numa operacao que devia falhar")
    ctx.api("PUT", "/api/storage/shelf/v1/allocation/%d" % origem["id"])
    zerada = ultimo_movimento()
    vazia, m4 = _transfere(ctx, origem["id"], ctx.prateleira_b)
    R.exige(vazia == 400, "transferencia de prateleira sem saldo foi aceita", "HTTP %s" % vazia)
    confere_linhas(movimentos_depois(zerada, pid), [])
    R.nota("mesma: %s | inexistente: %s | sem saldo: %s" % (m1, m2, m4))


def _preco_no_banco(venda):
    return float(sql("SELECT SalPrice FROM dbo.Sale WHERE SalId=%d" % venda)[0][0])


@caso("CT-30", "Venda guarda o preco do momento e nao muda com o repreco")
def ct30(ctx):
    pid, ent, venda = _venda_pronta(ctx, "CT30", 20, 4)
    if not R.exige(venda is not None, "pre-condicao falhou: venda nao criada"):
        return
    R.exige(abs(_preco_no_banco(venda) - 50.0) < 0.001, "SalPrice nao gravou o preco da prateleira",
            "gravado %.2f, esperado 50.00" % _preco_no_banco(venda))
    R.exige(_aloca(ctx, pid, ctx.prateleira_a, 1, 80.0) == 200, "pre-condicao falhou: repreco recusado")
    R.exige(abs(_preco_no_banco(venda) - 50.0) < 0.001, "repreco da prateleira alterou o SalPrice da venda antiga",
            "gravado %.2f" % _preco_no_banco(venda))
    item = _venda_na_listagem(ctx, venda)
    R.exige(item is not None, "venda sumiu da listagem")
    if item:
        R.exige(abs(float(item.get("salePrice", 0)) - 50.0) < 0.001,
                "preco da venda na listagem seguiu a prateleira", "api %s, esperado 50.00" % item.get("salePrice"))
        R.exige(abs(float(item.get("saleTotal", 0)) - 200.0) < 0.001,
                "total da venda antiga mudou com o repreco", "api %s, esperado 200.00" % item.get("saleTotal"))
    status, _ = ctx.api("POST", "/api/storage/sales/v1", {
        "idEnter": ent["id"], "productId": pid, "qntd": 1,
        "dateSale": datetime.now().isoformat(),
    })
    R.exige(status == 200, "segunda venda recusada", "HTTP %s" % status)
    nova = int(sql("SELECT MAX(SalId) FROM dbo.Sale WHERE SalEntId=%d" % ent["id"])[0][0])
    R.exige(nova != venda and abs(_preco_no_banco(nova) - 80.0) < 0.001,
            "venda nova nao pegou o preco atual da prateleira", "gravado %.2f, esperado 80.00" % _preco_no_banco(nova))


def _pagina_da_listagem(ctx, consulta, recurso="/api/storage/sales/v1"):
    req = urllib.request.Request(GATEWAY + recurso + "?" + consulta)
    req.add_header("Authorization", "Bearer " + ctx.token)
    try:
        with urllib.request.urlopen(req, timeout=60) as r:
            return r.status, json.loads(r.read().decode("utf-8")), r.headers.get("X-Total-Count")
    except urllib.error.HTTPError as e:
        return e.code, e.read().decode("utf-8", "replace"), None


@caso("CT-31", "Listagem de vendas paginada e com pesquisa")
def ct31(ctx):
    pid = ctx.cria_produto(15, "CT31")
    R.exige(_aloca(ctx, pid, ctx.prateleira_a, 12, 7.0) == 200, "pre-condicao falhou: alocacao recusada")
    ent = entrada_de(pid, ctx.prateleira_a)
    if not R.exige(ent is not None, "pre-condicao falhou: entrada nao criada"):
        return
    base = datetime.now()
    for i in range(12):
        ctx.api("POST", "/api/storage/sales/v1", {
            "idEnter": ent["id"], "productId": pid, "qntd": 1,
            "dateSale": (base - timedelta(minutes=i)).isoformat()})
    ids = [int(l[0]) for l in sql("SELECT SalId FROM dbo.Sale WHERE SalEntId=%d "
                                  "ORDER BY SalDateSale DESC, SalId DESC" % ent["id"])]
    R.exige(len(ids) == 12, "pre-condicao falhou: vendas nao criadas", "criadas %d" % len(ids))
    busca = "CT31"
    nome = sql("SELECT ProName FROM dbo.Product WHERE ProId=%d" % pid)[0][0]
    termo = urllib.request.quote(nome)

    status, pagina1, total = _pagina_da_listagem(ctx, "page=1&pageSize=5&search=%s" % termo)
    R.exige(status == 200, "primeira pagina recusada", "HTTP %s" % status)
    R.exige(total == "12", "X-Total-Count nao conta as vendas da pesquisa", "cabecalho %r" % total)
    if isinstance(pagina1, list):
        R.exige([v["id"] for v in pagina1] == ids[:5], "primeira pagina fora da ordem mais recente primeiro",
                "api %s, banco %s" % ([v["id"] for v in pagina1], ids[:5]))
        R.exige(all(v["productName"] == nome for v in pagina1), "pesquisa trouxe venda de outro produto")

    status, pagina3, total = _pagina_da_listagem(ctx, "page=3&pageSize=5&search=%s" % termo)
    R.exige(status == 200 and isinstance(pagina3, list) and [v["id"] for v in pagina3] == ids[10:],
            "ultima pagina nao traz as 2 vendas restantes", "HTTP %s, %r" % (status, pagina3))

    status, nada, total = _pagina_da_listagem(ctx, "page=1&pageSize=5&search=%s" % urllib.request.quote(nome + " inexistente"))
    R.exige(status == 200 and nada == [] and total == "0", "pesquisa sem resultado nao volta vazia",
            "HTTP %s, total %r" % (status, total))

    status, invalida, _ = _pagina_da_listagem(ctx, "page=1&pageSize=0")
    R.exige(status == 400, "tamanho de pagina zero foi aceito", "HTTP %s" % status)
    status, invalida, _ = _pagina_da_listagem(ctx, "page=0&pageSize=5")
    R.exige(status == 400, "pagina zero foi aceita", "HTTP %s" % status)

    todas = _venda_na_listagem(ctx, ids[-1])
    R.exige(todas is not None, "listagem sem page deixou de devolver todas as vendas")
    R.nota("busca por %r: 12 vendas em paginas de 5; %s" % (busca, invalida))


@caso("CT-32", "Listagem de produtos nas prateleiras paginada e com pesquisa")
def ct32(ctx):
    alocacoes = "/api/storage/shelf/v1/allocation"
    um = ctx.cria_produto(20, "CT32 Um")
    dois = ctx.cria_produto(20, "CT32 Dois")
    tres = ctx.cria_produto(20, "CT32 Tres")
    R.exige(_aloca(ctx, um, ctx.prateleira_a, 5, 3.0) == 200, "pre-condicao falhou: alocacao recusada")
    R.exige(_aloca(ctx, tres, ctx.prateleira_b, 5, 3.0) == 200, "pre-condicao falhou: alocacao recusada")
    R.exige(_aloca(ctx, dois, ctx.prateleira_a, 5, 3.0) == 200, "pre-condicao falhou: alocacao recusada")
    zerada = entrada_de(dois, ctx.prateleira_a)
    if not R.exige(zerada is not None, "pre-condicao falhou: entrada nao criada"):
        return
    status, _ = _transfere(ctx, zerada["id"], ctx.prateleira_b)
    R.exige(status == 200 and entrada_de(dois, ctx.prateleira_a)["qntd"] == 0,
            "pre-condicao falhou: entrada de origem nao ficou zerada", "HTTP %s" % status)

    busca = "%s CT32" % EXECUCAO
    termo = urllib.request.quote(busca)
    ids = [int(l[0]) for l in sql(
        "SELECT e.EntId FROM dbo.Enter e JOIN dbo.Product p ON p.ProId = e.EntProId "
        "JOIN dbo.Shelf s ON s.SheId = e.EntSheId WHERE p.ProName LIKE '%%%s%%' AND e.EntQntd > 0 "
        "ORDER BY s.SheName, p.ProName, e.EntId" % busca)]
    R.exige(len(ids) == 3, "pre-condicao falhou: esperadas 3 entradas com saldo", "banco %s" % ids)

    status, pagina1, total = _pagina_da_listagem(ctx, "page=1&pageSize=2&search=%s" % termo, alocacoes)
    R.exige(status == 200, "primeira pagina recusada", "HTTP %s" % status)
    R.exige(total == "3", "X-Total-Count nao conta so as entradas com saldo da pesquisa", "cabecalho %r" % total)
    if isinstance(pagina1, list):
        R.exige([e["id"] for e in pagina1] == ids[:2], "primeira pagina fora da ordem por prateleira e produto",
                "api %s, banco %s" % ([e["id"] for e in pagina1], ids[:2]))
        R.exige(all(busca in e["productName"] for e in pagina1), "pesquisa trouxe entrada de outro produto")

    status, pagina2, _ = _pagina_da_listagem(ctx, "page=2&pageSize=2&search=%s" % termo, alocacoes)
    R.exige(status == 200 and isinstance(pagina2, list) and [e["id"] for e in pagina2] == ids[2:],
            "segunda pagina nao traz a entrada restante", "HTTP %s, %r" % (status, pagina2))
    R.exige(zerada["id"] not in ids, "entrada zerada contou como produto na prateleira")

    status, nada, total = _pagina_da_listagem(ctx, "page=1&pageSize=2&search=%s" % urllib.request.quote(busca + " inexistente"), alocacoes)
    R.exige(status == 200 and nada == [] and total == "0", "pesquisa sem resultado nao volta vazia",
            "HTTP %s, total %r" % (status, total))

    status, _, _ = _pagina_da_listagem(ctx, "page=1&pageSize=101", alocacoes)
    R.exige(status == 400, "tamanho de pagina acima do maximo foi aceito", "HTTP %s" % status)

    status, todas = ctx.api("GET", alocacoes)
    R.exige(status == 200 and isinstance(todas, list) and any(e.get("id") == zerada["id"] for e in todas),
            "listagem sem page deixou de devolver todas as entradas, inclusive as zeradas")
    R.nota("busca por %r: 3 entradas com saldo em paginas de 2; a zerada fica fora" % busca)


@caso("CT-33", "Listagem de produtos paginada e com pesquisa")
def ct33(ctx):
    recurso = "/api/storage/products/v1"
    criados = [ctx.cria_produto(10, "CT33 %s" % letra) for letra in ("Cedro", "Acacia", "Bambu")]
    R.exige(all(criados), "pre-condicao falhou: produtos nao criados", "%s" % criados)
    R.exige(_aloca(ctx, criados[1], ctx.prateleira_a, 4, 2.0) == 200, "pre-condicao falhou: alocacao recusada")

    busca = "%s CT33" % EXECUCAO
    termo = urllib.request.quote(busca)
    ids = [int(l[0]) for l in sql("SELECT ProId FROM dbo.Product WHERE ProName LIKE '%%%s%%' "
                                  "ORDER BY ProName, ProId" % busca)]
    R.exige(len(ids) == 3, "pre-condicao falhou: esperados 3 produtos", "banco %s" % ids)

    status, pagina1, total = _pagina_da_listagem(ctx, "page=1&pageSize=2&search=%s" % termo, recurso)
    R.exige(status == 200, "primeira pagina recusada", "HTTP %s" % status)
    R.exige(total == "3", "X-Total-Count nao conta os produtos da pesquisa", "cabecalho %r" % total)
    if isinstance(pagina1, list):
        R.exige([p["id"] for p in pagina1] == ids[:2], "primeira pagina fora da ordem por nome",
                "api %s, banco %s" % ([p["id"] for p in pagina1], ids[:2]))
        R.exige(all(busca in p["name"] for p in pagina1), "pesquisa trouxe outro produto")
        alocado = next((p for p in pagina1 if p["id"] == criados[1]), None)
        if R.exige(alocado is not None, "produto Acacia devia abrir a primeira pagina"):
            R.exige(_saldos_na_api(alocado) == (6, 4, 10), "saldos do produto na pagina diferentes do banco",
                    "api (deposito, prateleiras, total) %s" % (_saldos_na_api(alocado),))

    status, pagina2, _ = _pagina_da_listagem(ctx, "page=2&pageSize=2&search=%s" % termo, recurso)
    R.exige(status == 200 and isinstance(pagina2, list) and [p["id"] for p in pagina2] == ids[2:],
            "segunda pagina nao traz o produto restante", "HTTP %s, %r" % (status, pagina2))

    status, nada, total = _pagina_da_listagem(ctx, "page=1&pageSize=2&search=%s" % urllib.request.quote(busca + " inexistente"), recurso)
    R.exige(status == 200 and nada == [] and total == "0", "pesquisa sem resultado nao volta vazia",
            "HTTP %s, total %r" % (status, total))

    status, _, _ = _pagina_da_listagem(ctx, "page=-1&pageSize=2", recurso)
    R.exige(status == 400, "pagina negativa foi aceita", "HTTP %s" % status)

    status, todos = ctx.api("GET", recurso)
    R.exige(status == 200 and isinstance(todos, list) and all(any(p.get("id") == i for p in todos) for i in ids),
            "listagem sem page deixou de devolver todos os produtos")
    R.nota("busca por %r: 3 produtos em paginas de 2, por nome" % busca)


def _logs_desde(servico, desde):
    p = subprocess.run(["docker", "compose", "logs", "--no-log-prefix", "--since", desde, servico],
                       cwd=REPO, capture_output=True, text=True, encoding="utf-8", errors="replace")
    if p.returncode != 0:
        raise Erro("docker compose logs falhou: " + (p.stderr or p.stdout).strip())
    return p.stdout


def _vende(ctx, pid, entrada, quantidade):
    status, _ = ctx.api("POST", "/api/storage/sales/v1", {
        "idEnter": entrada, "productId": pid, "qntd": quantidade,
        "dateSale": datetime.now().isoformat()})
    return status


@caso("CT-34", "Alerta de estoque minimo sai uma vez ao cruzar o limite")
def ct34(ctx):
    status, corpo = ctx.api("POST", "/api/storage/products/v1", {
        "name": "%s %s CT34 Negativo" % (PREFIXO, EXECUCAO), "descricao": DESCRICAO,
        "dateRegister": datetime.now().isoformat(), "qntd": 1, "minimumStock": -1,
        "employeeId": ctx.funcionario, "proImage": None})
    R.exige(status == 400, "estoque minimo negativo foi aceito", "HTTP %s" % status)

    desde = datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
    pid = ctx.cria_produto(10, "CT34", minimo=6)
    status, vo = ctx.api("GET", "/api/storage/products/v1/%d" % pid)
    R.exige(status == 200 and isinstance(vo, dict) and vo.get("minimumStock") == 6,
            "estoque minimo nao voltou na API", "HTTP %s, %r" % (status, vo.get("minimumStock") if isinstance(vo, dict) else vo))

    R.exige(_aloca(ctx, pid, ctx.prateleira_a, 8, 5.0) == 200, "pre-condicao falhou: alocacao recusada")
    ent = entrada_de(pid, ctx.prateleira_a)
    if not R.exige(ent is not None, "pre-condicao falhou: entrada nao criada"):
        return
    passos = [(3, 7), (2, 5), (1, 4)]
    for quantidade, total in passos:
        R.exige(_vende(ctx, pid, ent["id"], quantidade) == 200, "venda de %d recusada" % quantidade)
        R.exige(sum(saldos(pid).values()) == total, "saldo total inesperado depois da venda de %d" % quantidade,
                "banco %s, esperado %d" % (saldos(pid), total))

    publicado = "Alerta de estoque mínimo publicado para o produto %d:" % pid
    enviado = "E-mail de estoque mínimo enviado para o produto %d." % pid
    logs_api, logs_email = "", ""
    for _ in range(30):
        logs_api = _logs_desde("smartstorage-api", desde)
        logs_email = _logs_desde("emailapi", desde)
        if enviado in logs_email:
            break
        time.sleep(2)

    alertas = logs_api.count(publicado)
    R.exige(alertas == 1, "alerta devia sair so na venda que cruzou o minimo (7 -> 5)",
            "publicados %d" % alertas)
    linha = next((l for l in logs_api.splitlines() if publicado in l), "")
    R.exige("origem Venda" in linha, "alerta nao registrou a venda como origem")
    empresa = _empresa_gravada("Product", "ProComId", "ProId", pid)
    R.exige("empresa %d." % empresa in linha, "alerta nao levou a empresa do produto",
            "esperado %d, log %r" % (empresa, linha))
    R.exige(enviado in logs_email, "EmailAPI nao registrou o envio do e-mail em 60 s")
    _confere_avisos(pid, empresa)
    R.nota("minimo 6: alocacao e venda para 7 sem aviso, venda para 5 avisa, venda para 4 nao repete")


def _cria_prateleira(ctx, sufixo, volume):
    status, corpo = ctx.api("POST", "/api/storage/shelf/v1", {
        "name": "%s %s %s" % (PREFIXO, EXECUCAO, sufixo),
        "dataRegister": datetime.now().isoformat(), "volume": volume})
    if status != 200 or not isinstance(corpo, dict):
        raise Erro("falhou criar prateleira de teste (HTTP %s): %s" % (status, corpo))
    return corpo["id"]


def _mensagem(corpo):
    return corpo if isinstance(corpo, str) else json.dumps(corpo, ensure_ascii=False)


@caso("CT-35", "Capacidade da prateleira por volume com teto de 90%")
def ct35(ctx):
    sem_volume = ctx.cria_produto(5, "CT35 Sem Volume", volume=None)
    marca = ultimo_movimento()
    status, corpo = ctx.api("POST", "/api/storage/shelf/v1/allocation", {
        "productId": sem_volume, "shelfId": ctx.prateleira_a, "productQuantity": 1,
        "productPrice": 1.0, "dateEnter": datetime.now().isoformat()})
    R.exige(status == 400 and "volume do produto" in _mensagem(corpo),
            "produto sem volume foi alocado", "HTTP %s: %s" % (status, _mensagem(corpo)))

    pid = ctx.cria_produto(20, "CT35", volume=1.5)
    prateleira_sem_volume = _cria_prateleira(ctx, "CT35 Sem Volume", None)
    status, corpo = ctx.api("POST", "/api/storage/shelf/v1/allocation", {
        "productId": pid, "shelfId": prateleira_sem_volume, "productQuantity": 1,
        "productPrice": 1.0, "dateEnter": datetime.now().isoformat()})
    R.exige(status == 400 and "Cadastre o volume da" in _mensagem(corpo),
            "prateleira sem volume aceitou alocacao", "HTTP %s: %s" % (status, _mensagem(corpo)))

    pequena = _cria_prateleira(ctx, "CT35 Dez Litros", 10)
    status, vo = ctx.api("GET", "/api/storage/shelf/v1/%d" % pequena)
    R.exige(status == 200 and isinstance(vo, dict) and abs(vo.get("usableVolume", 0) - 9) < 0.001,
            "volume util da prateleira nao e 90% do volume", "%r" % vo)

    R.exige(_aloca(ctx, pid, pequena, 6, 3.0) == 200, "alocacao que enche o teto (6 x 1,5 = 9 L) foi recusada")
    status, vo = ctx.api("GET", "/api/storage/shelf/v1/%d" % pequena)
    if R.exige(status == 200 and isinstance(vo, dict), "prateleira nao encontrada", "HTTP %s" % status):
        R.exige(abs(vo.get("usedVolume", 0) - 9) < 0.001 and abs(vo.get("occupancy", 0) - 100) < 0.001,
                "ocupacao da prateleira cheia diferente de 9 L / 100%", "%r" % {k: vo.get(k) for k in ("usedVolume", "occupancy")})

    antes = saldos(pid)
    status, corpo = ctx.api("POST", "/api/storage/shelf/v1/allocation", {
        "productId": pid, "shelfId": pequena, "productQuantity": 1,
        "productPrice": 3.0, "dateEnter": datetime.now().isoformat()})
    R.exige(status == 400 and "não comporta" in _mensagem(corpo),
            "prateleira no limite aceitou mais uma unidade", "HTTP %s: %s" % (status, _mensagem(corpo)))
    R.exige(saldos(pid) == antes, "saldo mudou numa alocacao recusada por capacidade")

    outro = ctx.cria_produto(5, "CT35 Transferencia", volume=1.0)
    R.exige(_aloca(ctx, outro, ctx.prateleira_a, 1, 2.0) == 200, "pre-condicao falhou: alocacao recusada")
    origem = entrada_de(outro, ctx.prateleira_a)
    if R.exige(origem is not None, "pre-condicao falhou: entrada nao criada"):
        status, corpo = _transfere(ctx, origem["id"], pequena)
        R.exige(status == 400 and "não comporta" in _mensagem(corpo),
                "transferencia para prateleira cheia foi aceita", "HTTP %s: %s" % (status, _mensagem(corpo)))
        R.exige(entrada_de(outro, pequena) is None, "transferencia recusada criou entrada no destino")

    confere_linhas(movimentos_depois(marca, sem_volume), [])
    R.nota("teto de 9 L em 10 L: 6 x 1,5 L entra, a 7a unidade e a transferencia sao recusadas")


@caso("CT-36", "Produto so pode ficar em uma prateleira")
def ct36(ctx):
    pid = ctx.cria_produto(20, "CT36")
    R.exige(_aloca(ctx, pid, ctx.prateleira_a, 5, 4.0) == 200, "pre-condicao falhou: alocacao recusada")

    antes = saldos(pid)
    marca = ultimo_movimento()
    status, corpo = ctx.api("POST", "/api/storage/shelf/v1/allocation", {
        "productId": pid, "shelfId": ctx.prateleira_b, "productQuantity": 1,
        "productPrice": 4.0, "dateEnter": datetime.now().isoformat()})
    R.exige(status == 400 and "já está alocado" in _mensagem(corpo),
            "produto com saldo numa prateleira foi alocado em outra", "HTTP %s: %s" % (status, _mensagem(corpo)))
    confere_linhas(movimentos_depois(marca, pid), [])
    R.exige(saldos(pid) == antes, "saldo mudou numa alocacao recusada")
    R.exige(entrada_de(pid, ctx.prateleira_b) is None, "alocacao recusada criou entrada na outra prateleira")

    R.exige(_aloca(ctx, pid, ctx.prateleira_a, 2, 4.0) == 200, "complementar a mesma prateleira foi recusado")

    origem = entrada_de(pid, ctx.prateleira_a)
    if R.exige(origem is not None, "entrada da prateleira A sumiu"):
        ctx.api("PUT", "/api/storage/shelf/v1/allocation/%d" % origem["id"])
        R.exige(_aloca(ctx, pid, ctx.prateleira_b, 2, 4.0) == 200,
                "alocacao em outra prateleira recusada com a primeira zerada")
    R.nota(_mensagem(corpo))


def _carrinho(ctx, itens):
    return ctx.api("POST", "/api/storage/sales/v1/batch", {
        "dateSale": datetime.now().isoformat(),
        "items": [{"idEnter": entrada, "qntd": quantidade} for entrada, quantidade in itens]})


@caso("CT-37", "Carrinho registra todas as vendas num unico envio")
def ct37(ctx):
    p1 = ctx.cria_produto(10, "CT37 Um")
    p2 = ctx.cria_produto(10, "CT37 Dois")
    R.exige(_aloca(ctx, p1, ctx.prateleira_a, 6, 12.5) == 200, "pre-condicao falhou: alocacao do primeiro recusada")
    R.exige(_aloca(ctx, p2, ctx.prateleira_b, 5, 3.0) == 200, "pre-condicao falhou: alocacao do segundo recusada")
    e1, e2 = entrada_de(p1, ctx.prateleira_a), entrada_de(p2, ctx.prateleira_b)
    if not R.exige(e1 is not None and e2 is not None, "pre-condicao falhou: entradas nao criadas"):
        return
    antes1, antes2 = saldos(p1), saldos(p2)
    vendas = total_vendas()
    marca = ultimo_movimento()
    status, corpo = _carrinho(ctx, [(e1["id"], 2), (e2["id"], 4)])
    R.exige(status == 200 and isinstance(corpo, list) and len(corpo) == 2,
            "carrinho valido recusado", "HTTP %s: %s" % (status, _mensagem(corpo)))
    R.exige(total_vendas() == vendas + 2, "carrinho nao gravou uma venda por item",
            "antes %d, depois %d" % (vendas, total_vendas()))
    movs1, movs2 = movimentos_depois(marca, p1), movimentos_depois(marca, p2)
    confere_linhas(movs1, [(ctx.prateleira_a, VENDA, -2)])
    confere_linhas(movs2, [(ctx.prateleira_b, VENDA, -4)])
    confere_carimbo(movs1 + movs2)
    confere_autor(ctx, movs1 + movs2)
    confere_invariante(p1, antes1, {ctx.prateleira_a: 4}, movs1)
    confere_invariante(p2, antes2, {ctx.prateleira_b: 1}, movs2)
    if isinstance(corpo, list):
        precos = {v.get("idEnter"): float(v.get("salePrice", 0)) for v in corpo}
        R.exige(precos == {e1["id"]: 12.5, e2["id"]: 3.0},
                "preco das vendas do carrinho diferente do preco da prateleira", str(precos))


@caso("CT-38", "Carrinho com item invalido nao grava nenhuma venda")
def ct38(ctx):
    p1 = ctx.cria_produto(10, "CT38 Um")
    p2 = ctx.cria_produto(10, "CT38 Dois")
    R.exige(_aloca(ctx, p1, ctx.prateleira_a, 5, 7.0) == 200, "pre-condicao falhou: alocacao do primeiro recusada")
    R.exige(_aloca(ctx, p2, ctx.prateleira_b, 2, 7.0) == 200, "pre-condicao falhou: alocacao do segundo recusada")
    e1, e2 = entrada_de(p1, ctx.prateleira_a), entrada_de(p2, ctx.prateleira_b)
    if not R.exige(e1 is not None and e2 is not None, "pre-condicao falhou: entradas nao criadas"):
        return
    antes1, antes2 = saldos(p1), saldos(p2)
    vendas = total_vendas()
    marca = ultimo_movimento()

    status, corpo = _carrinho(ctx, [(e1["id"], 1), (e2["id"], 3)])
    R.exige(status == 400 and "Item 2" in _mensagem(corpo),
            "carrinho com item acima do saldo aceito ou sem apontar o item", "HTTP %s: %s" % (status, _mensagem(corpo)))
    R.nota(_mensagem(corpo))

    status, vazio = _carrinho(ctx, [])
    R.exige(status == 400, "carrinho vazio aceito", "HTTP %s: %s" % (status, _mensagem(vazio)))

    status, inexistente = _carrinho(ctx, [(e1["id"], 1), (2147483000, 1)])
    R.exige(status == 400 and "Item 2" in _mensagem(inexistente),
            "carrinho com entrada inexistente aceito ou sem apontar o item", "HTTP %s: %s" % (status, _mensagem(inexistente)))

    confere_linhas(movimentos_depois(marca), [])
    R.exige(saldos(p1) == antes1 and saldos(p2) == antes2, "saldo mudou num carrinho recusado")
    R.exige(total_vendas() == vendas, "linha em Sale criada num carrinho recusado")


@caso("CT-39", "Carrinho soma itens repetidos da mesma entrada contra o saldo")
def ct39(ctx):
    pid = ctx.cria_produto(10, "CT39")
    R.exige(_aloca(ctx, pid, ctx.prateleira_a, 5, 9.0) == 200, "pre-condicao falhou: alocacao recusada")
    ent = entrada_de(pid, ctx.prateleira_a)
    if not R.exige(ent is not None, "pre-condicao falhou: entrada nao criada"):
        return
    antes = saldos(pid)
    vendas = total_vendas()
    marca = ultimo_movimento()

    status, corpo = _carrinho(ctx, [(ent["id"], 3), (ent["id"], 3)])
    R.exige(status == 400 and "Item 2" in _mensagem(corpo) and "pede 6" in _mensagem(corpo),
            "itens repetidos que somam acima do saldo foram aceitos", "HTTP %s: %s" % (status, _mensagem(corpo)))
    confere_linhas(movimentos_depois(marca, pid), [])
    R.exige(saldos(pid) == antes and total_vendas() == vendas, "carrinho recusado mexeu no saldo ou nas vendas")

    status, corpo = _carrinho(ctx, [(ent["id"], 2), (ent["id"], 3)])
    R.exige(status == 200, "itens repetidos que cabem no saldo foram recusados", "HTTP %s: %s" % (status, _mensagem(corpo)))
    movs = movimentos_depois(marca, pid)
    confere_linhas(movs, [(ctx.prateleira_a, VENDA, -2), (ctx.prateleira_a, VENDA, -3)])
    confere_carimbo(movs)
    confere_autor(ctx, movs)
    confere_invariante(pid, antes, {ctx.prateleira_a: 0}, movs)
    R.exige(total_vendas() == vendas + 2, "itens repetidos nao viraram vendas separadas")


def _lote(ctx, itens):
    return ctx.api("POST", "/api/storage/shelf/v1/allocation/batch", {
        "items": [{"productId": produto, "shelfId": prateleira, "qntd": quantidade, "price": preco}
                  for produto, prateleira, quantidade, preco in itens]})


def _preco_inicial(ctx, pid):
    status, vo = ctx.api("GET", "/api/storage/products/v1/%d" % pid)
    return vo.get("precoInicial") if status == 200 and isinstance(vo, dict) else None


@caso("CT-40", "Lote aloca varios produtos num unico envio")
def ct40(ctx):
    p1 = ctx.cria_produto(10, "CT40 Um", preco_inicial=11.5)
    p2 = ctx.cria_produto(10, "CT40 Dois", preco_inicial=22.0)
    R.exige(_preco_inicial(ctx, p1) == 11.5, "preco inicial nao voltou na API", "%r" % _preco_inicial(ctx, p1))

    antes1, antes2 = saldos(p1), saldos(p2)
    marca = ultimo_movimento()
    status, corpo = _lote(ctx, [(p1, ctx.prateleira_a, 3, 11.5), (p2, ctx.prateleira_b, 4, 25.0)])
    R.exige(status == 200 and isinstance(corpo, list) and len(corpo) == 2,
            "lote valido recusado", "HTTP %s: %s" % (status, _mensagem(corpo)))

    movs1, movs2 = movimentos_depois(marca, p1), movimentos_depois(marca, p2)
    confere_linhas(movs1, [(None, ALOCACAO, -3), (ctx.prateleira_a, ALOCACAO, 3)])
    confere_linhas(movs2, [(None, ALOCACAO, -4), (ctx.prateleira_b, ALOCACAO, 4)])
    confere_carimbo(movs1 + movs2)
    R.exige(len({m["data"] for m in movs1 + movs2}) == 1, "lancamentos do lote com carimbos diferentes",
            str(sorted({m["data"] for m in movs1 + movs2})))
    confere_autor(ctx, movs1 + movs2)
    confere_invariante(p1, antes1, {None: 7, ctx.prateleira_a: 3}, movs1)
    confere_invariante(p2, antes2, {None: 6, ctx.prateleira_b: 4}, movs2)

    e1, e2 = entrada_de(p1, ctx.prateleira_a), entrada_de(p2, ctx.prateleira_b)
    R.exige(e1 is not None and abs(e1["preco"] - 11.5) < 0.001, "preco da prateleira diferente do enviado no lote", "%r" % e1)
    R.exige(e2 is not None and abs(e2["preco"] - 25.0) < 0.001, "preco alterado no lote nao foi gravado", "%r" % e2)
    R.exige(_preco_inicial(ctx, p2) == 22.0, "alocar mudou o preco inicial do produto", "%r" % _preco_inicial(ctx, p2))


@caso("CT-41", "Lote que estoura a capacidade somada nao grava nada")
def ct41(ctx):
    pequena = _cria_prateleira(ctx, "CT41 Dez Litros", 10)
    p1 = ctx.cria_produto(10, "CT41 Um", volume=1.5)
    p2 = ctx.cria_produto(10, "CT41 Dois", volume=1.5)
    antes1, antes2 = saldos(p1), saldos(p2)
    marca = ultimo_movimento()

    status, corpo = _lote(ctx, [(p1, pequena, 4, 5.0), (p2, pequena, 4, 5.0)])
    R.exige(status == 400 and "Item 2" in _mensagem(corpo) and "não comporta" in _mensagem(corpo)
            and "outros itens do lote" in _mensagem(corpo),
            "lote acima do teto somado aceito ou sem apontar o item", "HTTP %s: %s" % (status, _mensagem(corpo)))
    R.nota(_mensagem(corpo))

    confere_linhas(movimentos_depois(marca), [])
    R.exige(saldos(p1) == antes1 and saldos(p2) == antes2, "saldo mudou num lote recusado")
    R.exige(entrada_de(p1, pequena) is None and entrada_de(p2, pequena) is None, "lote recusado criou entrada na prateleira")

    status, corpo = _lote(ctx, [(p1, pequena, 3, 5.0), (p2, pequena, 3, 5.0)])
    R.exige(status == 200, "lote que cabe no teto somado (9 L) foi recusado", "HTTP %s: %s" % (status, _mensagem(corpo)))


@caso("CT-42", "Lote com item invalido nao grava nada")
def ct42(ctx):
    p1 = ctx.cria_produto(10, "CT42 Um")
    p2 = ctx.cria_produto(2, "CT42 Dois")
    p3 = ctx.cria_produto(10, "CT42 Tres")
    R.exige(_aloca(ctx, p3, ctx.prateleira_a, 2, 4.0) == 200, "pre-condicao falhou: alocacao recusada")
    antes = {p: saldos(p) for p in (p1, p2, p3)}
    marca = ultimo_movimento()

    status, sem_saldo = _lote(ctx, [(p1, ctx.prateleira_a, 1, 4.0), (p2, ctx.prateleira_a, 3, 4.0)])
    R.exige(status == 400 and "Item 2" in _mensagem(sem_saldo) and "saldo insuficiente no depósito" in _mensagem(sem_saldo),
            "item sem saldo no deposito aceito ou sem apontar o item", "HTTP %s: %s" % (status, _mensagem(sem_saldo)))
    R.nota(_mensagem(sem_saldo))

    status, repetido = _lote(ctx, [(p1, ctx.prateleira_a, 1, 4.0), (p1, ctx.prateleira_a, 1, 4.0)])
    R.exige(status == 400 and "Item 2" in _mensagem(repetido) and "mais de uma vez" in _mensagem(repetido),
            "produto repetido no lote aceito", "HTTP %s: %s" % (status, _mensagem(repetido)))

    status, outra = _lote(ctx, [(p1, ctx.prateleira_a, 1, 4.0), (p3, ctx.prateleira_b, 1, 4.0)])
    R.exige(status == 400 and "Item 2" in _mensagem(outra) and "já está alocado" in _mensagem(outra),
            "produto com saldo em outra prateleira aceito no lote", "HTTP %s: %s" % (status, _mensagem(outra)))

    status, vazio = _lote(ctx, [])
    R.exige(status == 400, "lote vazio aceito", "HTTP %s: %s" % (status, _mensagem(vazio)))

    confere_linhas(movimentos_depois(marca), [])
    R.exige({p: saldos(p) for p in (p1, p2, p3)} == antes, "saldo mudou num lote recusado")
    R.exige(entrada_de(p1, ctx.prateleira_a) is None, "lote recusado criou entrada do item valido")


def _inventario(ctx, prateleira, itens, motivo="Contagem do roteiro"):
    return ctx.api("POST", "/api/storage/shelf/v1/%d/inventory" % prateleira, {
        "reason": motivo,
        "items": [{"enterId": entrada, "countedQntd": contado} for entrada, contado in itens]})


@caso("CT-43", "Inventario ajusta so os produtos com diferenca na prateleira")
def ct43(ctx):
    nome = "%s %s CT43" % (PREFIXO, EXECUCAO)
    prateleira = _cria_prateleira(ctx, "CT43", 100)
    p1 = ctx.cria_produto(10, "CT43 Sobra")
    p2 = ctx.cria_produto(10, "CT43 Falta")
    p3 = ctx.cria_produto(10, "CT43 Confere")
    for pid in (p1, p2, p3):
        R.exige(_aloca(ctx, pid, prateleira, 5, 4.0) == 200, "pre-condicao falhou: alocacao recusada")
    e1, e2, e3 = (entrada_de(p, prateleira) for p in (p1, p2, p3))
    antes = {p: saldos(p) for p in (p1, p2, p3)}
    marca = ultimo_movimento()

    status, corpo = _inventario(ctx, prateleira, [(e1["id"], 7), (e2["id"], 0), (e3["id"], 5)], "Contagem CT43")
    R.exige(status == 200 and isinstance(corpo, list) and len(corpo) == 2,
            "inventario valido recusado ou devolveu entradas sem diferenca", "HTTP %s: %s" % (status, _mensagem(corpo)))

    movs1, movs2, movs3 = (movimentos_depois(marca, p) for p in (p1, p2, p3))
    confere_linhas(movs1, [(prateleira, AJUSTE, 2)])
    confere_linhas(movs2, [(prateleira, AJUSTE, -5)])
    confere_linhas(movs3, [])
    confere_carimbo(movs1 + movs2)
    R.exige(len({m["data"] for m in movs1 + movs2}) == 1, "lancamentos do inventario com carimbos diferentes",
            str(sorted({m["data"] for m in movs1 + movs2})))
    confere_autor(ctx, movs1 + movs2)
    motivo = "Inventário da %s: Contagem CT43" % nome
    R.exige(all(m["motivo"] == motivo for m in movs1 + movs2), "motivo do inventario diferente do esperado",
            "esperado %r, gravado %r" % (motivo, [m["motivo"] for m in movs1 + movs2]))
    confere_invariante(p1, antes[p1], {None: 5, prateleira: 7}, movs1)
    confere_invariante(p2, antes[p2], {None: 5, prateleira: 0}, movs2)
    R.exige(saldos(p3) == antes[p3], "produto sem diferenca teve o saldo alterado")


@caso("CT-44", "Inventario com item invalido nao grava nada")
def ct44(ctx):
    prateleira = _cria_prateleira(ctx, "CT44", 100)
    p1 = ctx.cria_produto(10, "CT44 Na Prateleira")
    p2 = ctx.cria_produto(10, "CT44 Em Outra")
    R.exige(_aloca(ctx, p1, prateleira, 4, 4.0) == 200, "pre-condicao falhou: alocacao recusada")
    R.exige(_aloca(ctx, p2, ctx.prateleira_a, 2, 4.0) == 200, "pre-condicao falhou: alocacao recusada")
    e1, e2 = entrada_de(p1, prateleira), entrada_de(p2, ctx.prateleira_a)
    antes = {p: saldos(p) for p in (p1, p2)}
    marca = ultimo_movimento()

    status, outra = _inventario(ctx, prateleira, [(e1["id"], 3), (e2["id"], 1)])
    R.exige(status == 400 and "Item 2" in _mensagem(outra) and "não está na" in _mensagem(outra),
            "entrada de outra prateleira aceita no inventario", "HTTP %s: %s" % (status, _mensagem(outra)))
    R.nota(_mensagem(outra))

    status, repetido = _inventario(ctx, prateleira, [(e1["id"], 3), (e1["id"], 2)])
    R.exige(status == 400 and "Item 2" in _mensagem(repetido) and "mais de uma vez" in _mensagem(repetido),
            "entrada repetida aceita no inventario", "HTTP %s: %s" % (status, _mensagem(repetido)))

    status, igual = _inventario(ctx, prateleira, [(e1["id"], 4)])
    R.exige(status == 400 and "Nenhuma quantidade contada difere" in _mensagem(igual),
            "inventario sem diferenca aceito", "HTTP %s: %s" % (status, _mensagem(igual)))

    status, curto = _inventario(ctx, prateleira, [(e1["id"], 3)], "abc")
    R.exige(status == 400, "inventario com motivo curto aceito", "HTTP %s: %s" % (status, _mensagem(curto)))

    status, negativo = _inventario(ctx, prateleira, [(e1["id"], -1)])
    R.exige(status == 400, "quantidade contada negativa aceita", "HTTP %s: %s" % (status, _mensagem(negativo)))

    status, vazio = _inventario(ctx, prateleira, [])
    R.exige(status == 400, "inventario vazio aceito", "HTTP %s: %s" % (status, _mensagem(vazio)))

    confere_linhas(movimentos_depois(marca), [])
    R.exige({p: saldos(p) for p in (p1, p2)} == antes, "saldo mudou num inventario recusado")


EMITENTE = "%s Fornecedor" % PREFIXO
COLABORADOR_PADRAO = "Admin"
_notas_emitidas = [0]
_id_do_padrao = []


def colaborador_padrao():
    """O produto novo da NF-e sem colaborador fica com o Admin, achado por consulta."""
    if not _id_do_padrao:
        linhas = sql("SELECT EmpId FROM dbo.Employee WHERE EmpName = '%s' AND EmpComId = 1" % COLABORADOR_PADRAO)
        if not linhas:
            raise Erro("colaborador %r nao encontrado no banco" % COLABORADOR_PADRAO)
        _id_do_padrao.append(int(linhas[0][0]))
    return _id_do_padrao[0]


def _gtin(sufixo):
    base = "2" + EXECUCAO + "%01d" % sufixo
    soma = sum(int(d) * (3 if i % 2 == 0 else 1) for i, d in enumerate(reversed(base)))
    return base + str((10 - soma % 10) % 10)


def _nota(itens, modelo="55"):
    """itens: lista de (codigo, descricao, unidade, quantidade, valor_total)"""
    _notas_emitidas[0] += 1
    chave = "35260912345678000195550010" + EXECUCAO + "%08d" % _notas_emitidas[0]
    numero = str(_notas_emitidas[0])
    dets = "".join(
        '<det nItem="%d"><prod><cProd>E2E-%d</cProd><cEAN>%s</cEAN><xProd>%s</xProd><uCom>%s</uCom>'
        '<qCom>%s</qCom><vUnCom>%.4f</vUnCom><vProd>%.2f</vProd></prod></det>'
        % (n, n, codigo or "SEM GTIN", descricao, unidade, quantidade, total / float(quantidade), total)
        for n, (codigo, descricao, unidade, quantidade, total) in enumerate(itens, start=1))
    xml = ('<?xml version="1.0" encoding="UTF-8"?>'
           '<nfeProc xmlns="http://www.portalfiscal.inf.br/nfe" versao="4.00"><NFe>'
           '<infNFe Id="NFe%s" versao="4.00"><ide><mod>%s</mod><serie>1</serie><nNF>%s</nNF>'
           '<dhEmi>2026-09-17T09:00:00-03:00</dhEmi></ide>'
           '<emit><CNPJ>12345678000195</CNPJ><xNome>%s</xNome></emit>%s</infNFe></NFe></nfeProc>'
           % (chave, modelo, numero, EMITENTE, dets))
    return xml, chave, numero


def _previa(ctx, xml):
    return ctx.api("POST", "/api/storage/invoices/v1/preview", {"xml": xml})


def _importa(ctx, xml, itens):
    return ctx.api("POST", "/api/storage/invoices/v1", {"xml": xml, "items": itens})


def _item_existente(numero, pid, fator, quantidade):
    return {"numero": numero, "productId": pid, "fatorConversao": fator, "qntdEstoque": quantidade}


def _item_novo(numero, nome, fator, quantidade, colaborador=None):
    return {"numero": numero, "fatorConversao": fator, "qntdEstoque": quantidade, "newProduct": {
        "name": nome, "descricao": DESCRICAO, "employeeId": colaborador, "volume": 0.01,
        "dateRegister": datetime.now().isoformat()}}


def _define_codigo(ctx, pid, codigo, fator=1):
    status, vo = ctx.api("GET", "/api/storage/products/v1/%d" % pid)
    if status != 200 or not isinstance(vo, dict):
        raise Erro("produto %d nao encontrado (HTTP %s)" % (pid, status))
    vo.pop("links", None)
    vo["codigo"], vo["fatorConversao"], vo["stockAdjustment"] = codigo, fator, None
    return ctx.api("PUT", "/api/storage/products/v1/%d" % pid, vo)


def _produto_no_banco(pid):
    linha = sql("SELECT ISNULL(ProCodigo,'NULL'), ProFatorConversao, ISNULL(CAST(ProCusto AS varchar(30)),'NULL'), "
                "ISNULL(CAST(ProEmpId AS varchar(10)),'NULL') FROM dbo.Product WHERE ProId=%d" % pid)[0]
    return {"codigo": None if linha[0] == "NULL" else linha[0], "fator": int(linha[1]),
            "custo": None if linha[2] == "NULL" else float(linha[2]),
            "responsavel": None if linha[3] == "NULL" else int(linha[3])}


def _id_pelo_nome(ctx, nome):
    linhas = sql("SELECT ProId FROM dbo.Product WHERE ProName = '%s'" % nome.replace("'", "''"))
    if not linhas:
        return None
    pid = int(linhas[0][0])
    if pid not in ctx.criados:
        ctx.criados.append(pid)
    return pid


def _nota_no_banco(chave):
    linhas = sql("SELECT InvId, InvUseId, (SELECT COUNT(*) FROM dbo.InvoiceItem WHERE IniInvId = InvId) "
                 "FROM dbo.Invoice WHERE InvChave = '%s'" % chave)
    if not linhas:
        return None
    return {"id": int(linhas[0][0]), "usuario": int(linhas[0][1]), "itens": int(linhas[0][2])}


@caso("CT-45", "NF-e cria produto novo e lanca entrada no produto existente")
def ct45(ctx):
    existente = ctx.cria_produto(10, "CT45 Existente")
    codigo_existente, codigo_novo = _gtin(1), _gtin(2)
    status, corpo = _define_codigo(ctx, existente, codigo_existente, fator=6)
    if not R.exige(status == 200, "pre-condicao falhou: codigo nao gravado no produto", "HTTP %s: %s" % (status, _mensagem(corpo))):
        return

    nome_novo = "%s %s CT45 Novo" % (PREFIXO, EXECUCAO)
    xml, chave, numero = _nota([(codigo_existente, "Caixa CT45", "CX", 2, 120.0), (codigo_novo, "Item novo CT45", "UN", 5, 40.0)])

    status, previa = _previa(ctx, xml)
    if R.exige(status == 200 and isinstance(previa, dict), "previa da nota recusada", "HTTP %s: %s" % (status, _mensagem(previa))):
        itens = previa.get("items", [])
        R.exige(len(itens) == 2 and itens[0].get("productId") == existente and itens[0].get("fatorConversao") == 6
                and itens[0].get("qntdEstoque") == 12, "previa nao ligou o item ao produto pelo codigo com o fator dele", "%r" % itens[:1])
        R.exige(len(itens) == 2 and itens[1].get("productId") is None and itens[1].get("qntdEstoque") == 5,
                "previa ligou o item novo a algum produto", "%r" % itens[1:])
        R.exige(previa.get("importadaEm") is None, "nota nova aparece como importada")

    antes = saldos(existente)
    marca = ultimo_movimento()
    status, corpo = _importa(ctx, xml, [_item_existente(1, existente, 6, 12), _item_novo(2, nome_novo, 1, 5)])
    novo = _id_pelo_nome(ctx, nome_novo)
    if not R.exige(status == 200 and isinstance(corpo, dict) and corpo.get("createdProducts") == 1 and corpo.get("itemsCount") == 2,
                   "importacao valida recusada", "HTTP %s: %s" % (status, _mensagem(corpo))):
        return
    if not R.exige(novo is not None, "produto novo da nota nao foi criado"):
        return

    movs_existente, movs_novo = movimentos_depois(marca, existente), movimentos_depois(marca, novo)
    confere_linhas(movs_existente, [(None, ENTRADA, 12)])
    confere_linhas(movs_novo, [(None, ENTRADA, 5)])
    confere_carimbo(movs_existente + movs_novo)
    R.exige(len({m["data"] for m in movs_existente + movs_novo}) == 1, "lancamentos da nota com carimbos diferentes")
    confere_autor(ctx, movs_existente + movs_novo)
    motivo = "NF-e %s/1 de %s" % (numero, EMITENTE)
    R.exige(all(m["motivo"] == motivo for m in movs_existente + movs_novo), "motivo da entrada diferente do esperado",
            "esperado %r, gravado %r" % (motivo, [m["motivo"] for m in movs_existente + movs_novo]))
    confere_invariante(existente, antes, {None: 22}, movs_existente)

    dados_existente, dados_novo = _produto_no_banco(existente), _produto_no_banco(novo)
    R.exige(dados_existente["fator"] == 6 and dados_existente["custo"] == 10.0, "custo ou fator do produto existente errado", "%r" % dados_existente)
    R.exige(dados_novo == {"codigo": codigo_novo, "fator": 1, "custo": 8.0, "responsavel": colaborador_padrao()},
            "produto novo sem codigo, custo ou colaborador padrao", "%r" % dados_novo)
    nota = _nota_no_banco(chave)
    R.exige(nota is not None and nota["itens"] == 2 and nota["usuario"] == ctx.usuario, "nota nao gravada com os itens e o usuario", "%r" % nota)


@caso("CT-46", "Custo medio ponderado entre duas notas")
def ct46(ctx):
    pid = ctx.cria_produto(0, "CT46")
    codigo = _gtin(3)
    status, corpo = _define_codigo(ctx, pid, codigo)
    if not R.exige(status == 200, "pre-condicao falhou: codigo nao gravado", "HTTP %s: %s" % (status, _mensagem(corpo))):
        return

    xml1, _, _ = _nota([(codigo, "Item CT46", "UN", 10, 100.0)])
    status, corpo = _importa(ctx, xml1, [_item_existente(1, pid, 1, 10)])
    R.exige(status == 200, "primeira nota recusada", "HTTP %s: %s" % (status, _mensagem(corpo)))
    R.exige(_produto_no_banco(pid)["custo"] == 10.0, "custo da primeira nota diferente de 10,00", "%r" % _produto_no_banco(pid))

    xml2, _, _ = _nota([(codigo, "Item CT46", "UN", 10, 70.0)])
    status, corpo = _importa(ctx, xml2, [_item_existente(1, pid, 1, 10)])
    R.exige(status == 200, "segunda nota recusada", "HTTP %s: %s" % (status, _mensagem(corpo)))
    R.exige(_produto_no_banco(pid)["custo"] == 8.5, "custo medio depois das duas notas diferente de 8,50", "%r" % _produto_no_banco(pid))
    R.exige(saldos(pid)[None] == 20, "saldo do deposito diferente de 20 depois das duas notas", "%r" % saldos(pid))


@caso("CT-47", "NF-e reimportada ou com item invalido nao grava nada")
def ct47(ctx):
    pid = ctx.cria_produto(5, "CT47")
    outro = ctx.cria_produto(5, "CT47 Outro")
    codigo = _gtin(4)
    status, corpo = _define_codigo(ctx, pid, codigo)
    if not R.exige(status == 200, "pre-condicao falhou: codigo nao gravado", "HTTP %s: %s" % (status, _mensagem(corpo))):
        return

    status, corpo = _define_codigo(ctx, outro, codigo)
    R.exige(status == 400 and "já pertence" in _mensagem(corpo), "codigo repetido aceito no cadastro", "HTTP %s: %s" % (status, _mensagem(corpo)))
    status, corpo = _define_codigo(ctx, outro, "7891000100104")
    R.exige(status == 400 and "GTIN" in _mensagem(corpo), "codigo com digito verificador errado aceito", "HTTP %s: %s" % (status, _mensagem(corpo)))

    xml, chave, _ = _nota([(codigo, "Item CT47", "UN", 3, 30.0)])
    R.exige(_importa(ctx, xml, [_item_existente(1, pid, 1, 3)])[0] == 200, "pre-condicao falhou: primeira importacao recusada")

    antes = {p: saldos(p) for p in (pid, outro)}
    marca = ultimo_movimento()
    status, corpo = _importa(ctx, xml, [_item_existente(1, pid, 1, 3)])
    R.exige(status == 400 and "já foi importada" in _mensagem(corpo), "nota reimportada aceita", "HTTP %s: %s" % (status, _mensagem(corpo)))
    status, previa = _previa(ctx, xml)
    R.exige(status == 200 and isinstance(previa, dict) and previa.get("importadaEm"), "previa nao avisa a nota ja importada", "%r" % previa)

    nome_duplicado = "%s %s CT47" % (PREFIXO, EXECUCAO)
    nome_novo = "%s %s CT47 Nao Deve Existir" % (PREFIXO, EXECUCAO)
    xml2, chave2, _ = _nota([(codigo, "Item CT47", "UN", 1, 10.0), (None, "Item sem codigo CT47", "UN", 1, 5.0)])
    tentativas = [
        ("item sem resolucao", [_item_existente(1, pid, 1, 1)], "Item 2"),
        ("codigo de outro produto", [_item_existente(1, outro, 1, 1), _item_novo(2, nome_novo, 1, 1)], "já pertence"),
        ("nome repetido", [_item_existente(1, pid, 1, 1), _item_novo(2, nome_duplicado, 1, 1)], "já existe um produto"),
        ("existente e novo no mesmo item", [_item_existente(1, pid, 1, 1), dict(_item_novo(2, nome_novo, 1, 1), productId=outro)], "não os dois"),
    ]
    for descricao, itens, trecho in tentativas:
        status, corpo = _importa(ctx, xml2, itens)
        R.exige(status == 400 and trecho in _mensagem(corpo), "importacao com %s aceita" % descricao, "HTTP %s: %s" % (status, _mensagem(corpo)))
    R.nota(_mensagem(_importa(ctx, xml2, [_item_existente(1, pid, 1, 1)])[1]))

    xml3, _, _ = _nota([(codigo, "Item CT47", "UN", 1, 10.0)], modelo="65")
    status, corpo = _previa(ctx, xml3)
    R.exige(status == 400 and "modelo 55" in _mensagem(corpo), "NFC-e aceita na previa", "HTTP %s: %s" % (status, _mensagem(corpo)))
    status, corpo = _previa(ctx, "isto nao e xml")
    R.exige(status == 400 and "XML válido" in _mensagem(corpo), "arquivo que nao e XML aceito", "HTTP %s: %s" % (status, _mensagem(corpo)))

    confere_linhas(movimentos_depois(marca), [])
    R.exige({p: saldos(p) for p in (pid, outro)} == antes, "saldo mudou numa importacao recusada")
    R.exige(_nota_no_banco(chave2) is None, "nota recusada ficou gravada")
    R.exige(_id_pelo_nome(ctx, nome_novo) is None, "produto de importacao recusada foi criado")


@caso("CT-48", "Alocacao define o responsavel do produto")
def ct48(ctx):
    pid = ctx.cria_produto(10, "CT48")
    outro = ctx.cria_produto(10, "CT48 Lote")
    R.exige(_produto_no_banco(pid)["responsavel"] == ctx.funcionario, "pre-condicao falhou: responsavel inicial diferente")

    status, corpo = ctx.api("POST", "/api/storage/shelf/v1/allocation", {
        "productId": pid, "shelfId": ctx.prateleira_a, "productQuantity": 1, "productPrice": 4.0,
        "employeeId": 999999, "dateEnter": datetime.now().isoformat()})
    R.exige(status == 400 and "Colaborador não encontrado" in _mensagem(corpo), "alocacao com colaborador inexistente aceita",
            "HTTP %s: %s" % (status, _mensagem(corpo)))
    R.exige(entrada_de(pid, ctx.prateleira_a) is None and _produto_no_banco(pid)["responsavel"] == ctx.funcionario,
            "alocacao recusada gravou entrada ou trocou o responsavel")

    status, corpo = ctx.api("POST", "/api/storage/shelf/v1/allocation", {
        "productId": pid, "shelfId": ctx.prateleira_a, "productQuantity": 1, "productPrice": 4.0,
        "employeeId": colaborador_padrao(), "dateEnter": datetime.now().isoformat()})
    R.exige(status == 200, "alocacao com responsavel recusada", "HTTP %s: %s" % (status, _mensagem(corpo)))
    R.exige(_produto_no_banco(pid)["responsavel"] == colaborador_padrao(), "alocacao individual nao trocou o responsavel", "%r" % _produto_no_banco(pid))

    status, corpo = ctx.api("POST", "/api/storage/shelf/v1/allocation/batch", {"items": [
        {"productId": outro, "shelfId": ctx.prateleira_b, "qntd": 1, "price": 4.0, "employeeId": colaborador_padrao()}]})
    R.exige(status == 200, "lote com responsavel recusado", "HTTP %s: %s" % (status, _mensagem(corpo)))
    R.exige(_produto_no_banco(outro)["responsavel"] == colaborador_padrao(), "lote nao trocou o responsavel", "%r" % _produto_no_banco(outro))

    status, corpo = ctx.api("POST", "/api/storage/shelf/v1/allocation", {
        "productId": pid, "shelfId": ctx.prateleira_a, "productQuantity": 1, "productPrice": 4.0,
        "dateEnter": datetime.now().isoformat()})
    R.exige(status == 200 and _produto_no_banco(pid)["responsavel"] == colaborador_padrao(),
            "alocacao sem responsavel apagou o responsavel atual", "%r" % _produto_no_banco(pid))


@caso("CT-49", "Transferir de volta leva o preco atual da origem")
def ct49(ctx):
    pid = ctx.cria_produto(20, "CT49")
    R.exige(_aloca(ctx, pid, ctx.prateleira_a, 5, 10.0) == 200, "pre-condicao falhou: alocacao recusada")
    primeira = entrada_de(pid, ctx.prateleira_a)
    if not R.exige(primeira is not None, "pre-condicao falhou: entrada nao criada"):
        return
    status, _ = _transfere(ctx, primeira["id"], ctx.prateleira_b)
    R.exige(status == 200, "pre-condicao falhou: transferencia de ida recusada", "HTTP %s" % status)
    R.exige(_aloca(ctx, pid, ctx.prateleira_b, 1, 15.0) == 200, "pre-condicao falhou: repreco do destino recusado")
    origem = entrada_de(pid, ctx.prateleira_b)
    if not R.exige(origem is not None and origem["qntd"] == 6 and abs(origem["preco"] - 15.0) < 0.001,
                   "pre-condicao falhou: destino devia ter 6 a 15.00", "%r" % origem):
        return
    R.exige(entrada_de(pid, ctx.prateleira_a)["qntd"] == 0, "pre-condicao falhou: a primeira prateleira devia estar zerada")
    antes = saldos(pid)
    marca = ultimo_movimento()
    status, corpo = _transfere(ctx, origem["id"], ctx.prateleira_a)
    R.exige(status == 200, "transferencia de volta recusada", "HTTP %s: %s" % (status, _mensagem(corpo)))
    movs = movimentos_depois(marca, pid)
    confere_linhas(movs, [(ctx.prateleira_b, TRANSFERENCIA, -6), (ctx.prateleira_a, TRANSFERENCIA, 6)])
    confere_carimbo(movs)
    confere_autor(ctx, movs)
    confere_invariante(pid, antes, {None: 14, ctx.prateleira_a: 6, ctx.prateleira_b: 0}, movs)
    volta = entrada_de(pid, ctx.prateleira_a)
    R.exige(abs(volta["preco"] - 15.0) < 0.001,
            "prateleira de volta manteve o preco antigo em vez do preco da origem", "gravado %s, esperado 15.00" % volta["preco"])
    enters = int(sql("SELECT COUNT(*) FROM dbo.Enter WHERE EntProId=%d AND EntSheId=%d" % (pid, ctx.prateleira_a))[0][0])
    R.exige(enters == 1, "transferencia criou outro Enter na prateleira de volta", "%d linhas" % enters)


@caso("CT-50", "Ajuste do deposito avisa o estoque minimo uma vez ao cruzar o limite")
def ct50(ctx):
    desde = datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
    pid = ctx.cria_produto(10, "CT50", minimo=6)

    def ajusta(quantidade):
        status, _ = ctx.api("POST", "/api/storage/products/v1/%d/adjust-stock" % pid,
                            {"quantity": quantidade, "reason": "Perda no roteiro"})
        return status

    R.exige(ajusta(8) == 200, "ajuste para 8 recusado")
    R.exige(ajusta(5) == 200, "ajuste para 5 recusado")
    R.exige(ajusta(5) == 400, "ajuste igual ao saldo foi aceito")
    R.exige(ajusta(3) == 200, "ajuste para 3 recusado")
    R.exige(ajusta(10) == 200, "ajuste de volta para 10 recusado")
    status, corpo = ctx.api("PUT", "/api/storage/products/v1/%d" % pid, {
        "name": "%s %s CT50 editado" % (PREFIXO, EXECUCAO), "descricao": DESCRICAO,
        "employeeId": ctx.funcionario, "proImage": None, "minimumStock": 6, "volume": 0.01,
        "stockAdjustment": {"quantity": 4, "reason": "Perda na edicao"}})
    R.exige(status == 200, "edicao com ajuste para 4 recusada", "HTTP %s: %s" % (status, _mensagem(corpo)))
    R.exige(saldos(pid) == {None: 4}, "saldo inesperado depois dos ajustes", "banco %s" % saldos(pid))

    publicado = "Alerta de estoque mínimo publicado para o produto %d:" % pid
    enviado = "E-mail de estoque mínimo enviado para o produto %d." % pid
    logs_api, logs_email = "", ""
    for _ in range(30):
        logs_api = _logs_desde("smartstorage-api", desde)
        logs_email = _logs_desde("emailapi", desde)
        if logs_email.count(enviado) >= 2:
            break
        time.sleep(2)

    linhas = [l for l in logs_api.splitlines() if publicado in l]
    R.exige(len(linhas) == 2, "alerta devia sair so nos ajustes que cruzaram o minimo (8 -> 5 e 10 -> 4)",
            "publicados %d" % len(linhas))
    R.exige(all("origem Ajuste" in l for l in linhas), "alerta nao registrou o ajuste como origem",
            "\n".join(linhas))
    R.exige(logs_email.count(enviado) == 2, "EmailAPI nao registrou os dois envios em 60 s",
            "enviados %d" % logs_email.count(enviado))
    R.nota("minimo 6: ajuste para 8 sem aviso, para 5 avisa, igual recusado, para 3 nao repete, "
           "edicao de 10 para 4 avisa de novo")


_IMAGEM_PNG = base64.b64encode(b"\x89PNG\r\n\x1a\n" + bytes(16)).decode("ascii")
_IMAGEM_JPEG = base64.b64encode(b"\xff\xd8\xff\xe0" + bytes(16)).decode("ascii")
_IMAGEM_GIF = base64.b64encode(b"GIF89a" + bytes(16)).decode("ascii")
_INICIO_PNG, _INICIO_JPEG = "89504E", "FFD8FF"


def _inicio_da_imagem(pid):
    return sql("SELECT ISNULL(CONVERT(varchar(20), SUBSTRING(ProImage,1,3), 2),'NULL') "
               "FROM dbo.Product WHERE ProId=%d" % pid)[0][0]


def _cadastra_com_imagem(ctx, nome, imagem):
    return ctx.api("POST", "/api/storage/products/v1", {
        "name": nome, "descricao": DESCRICAO, "dateRegister": datetime.now().isoformat(), "qntd": 0,
        "minimumStock": 0, "volume": 0.01, "employeeId": ctx.funcionario, "proImage": imagem})


def _edita_imagem(ctx, pid, imagem):
    status, vo = ctx.api("GET", "/api/storage/products/v1/%d" % pid)
    if status != 200 or not isinstance(vo, dict):
        raise Erro("produto %d nao encontrado (HTTP %s)" % (pid, status))
    vo.pop("links", None)
    vo["proImage"], vo["stockAdjustment"] = imagem, None
    return ctx.api("PUT", "/api/storage/products/v1/%d" % pid, vo)


def _item_novo_com_imagem(numero, nome, quantidade, imagem):
    item = _item_novo(numero, nome, 1, quantidade)
    item["newProduct"]["proImage"] = imagem
    return item


@caso("CT-51", "Imagem que nao e PNG nem JPEG e recusada no cadastro, na edicao e na NF-e")
def ct51(ctx):
    marca = ultimo_movimento()
    nome_gif = "%s %s CT51 Gif" % (PREFIXO, EXECUCAO)
    status, corpo = _cadastra_com_imagem(ctx, nome_gif, _IMAGEM_GIF)
    R.exige(status == 400 and "PNG ou JPEG" in _mensagem(corpo), "cadastro com GIF aceito", "HTTP %s: %s" % (status, _mensagem(corpo)))
    R.exige(_id_pelo_nome(ctx, nome_gif) is None, "produto recusado ficou gravado")

    nome_png = "%s %s CT51 Png" % (PREFIXO, EXECUCAO)
    status, corpo = _cadastra_com_imagem(ctx, nome_png, _IMAGEM_PNG)
    pid = _id_pelo_nome(ctx, nome_png)
    if not R.exige(status == 200 and pid is not None, "cadastro com PNG recusado", "HTTP %s: %s" % (status, _mensagem(corpo))):
        return
    R.exige(_inicio_da_imagem(pid) == _INICIO_PNG, "imagem PNG nao gravada", _inicio_da_imagem(pid))

    status, corpo = _edita_imagem(ctx, pid, _IMAGEM_GIF)
    R.exige(status == 400 and "PNG ou JPEG" in _mensagem(corpo), "edicao com GIF aceita", "HTTP %s: %s" % (status, _mensagem(corpo)))
    R.exige(_inicio_da_imagem(pid) == _INICIO_PNG, "edicao recusada trocou a imagem", _inicio_da_imagem(pid))

    status, corpo = _edita_imagem(ctx, pid, _IMAGEM_JPEG)
    R.exige(status == 200, "edicao com JPEG recusada", "HTTP %s: %s" % (status, _mensagem(corpo)))
    R.exige(_inicio_da_imagem(pid) == _INICIO_JPEG, "imagem JPEG nao gravada", _inicio_da_imagem(pid))
    confere_linhas(movimentos_depois(marca), [])

    nome_1 = "%s %s CT51 Nota 1" % (PREFIXO, EXECUCAO)
    nome_2 = "%s %s CT51 Nota 2" % (PREFIXO, EXECUCAO)
    xml, chave, _ = _nota([(None, "Item um CT51", "UN", 3, 30.0), (None, "Item dois CT51", "UN", 2, 20.0)])

    status, corpo = _importa(ctx, xml, [_item_novo_com_imagem(1, nome_1, 3, _IMAGEM_PNG), _item_novo_com_imagem(2, nome_2, 2, _IMAGEM_GIF)])
    R.exige(status == 400 and "Item 2 (" in _mensagem(corpo) and "PNG ou JPEG" in _mensagem(corpo),
            "nota com GIF no produto novo aceita", "HTTP %s: %s" % (status, _mensagem(corpo)))
    R.nota(_mensagem(corpo))
    R.exige(_nota_no_banco(chave) is None, "nota recusada ficou gravada")
    R.exige(_id_pelo_nome(ctx, nome_1) is None and _id_pelo_nome(ctx, nome_2) is None, "produto de nota recusada foi criado")
    confere_linhas(movimentos_depois(marca), [])

    status, corpo = _importa(ctx, xml, [_item_novo_com_imagem(1, nome_1, 3, _IMAGEM_PNG), _item_novo_com_imagem(2, nome_2, 2, _IMAGEM_PNG)])
    novo, outro = _id_pelo_nome(ctx, nome_1), _id_pelo_nome(ctx, nome_2)
    if not R.exige(status == 200 and novo is not None and outro is not None, "nota com PNG recusada", "HTTP %s: %s" % (status, _mensagem(corpo))):
        return
    R.exige(_inicio_da_imagem(novo) == _INICIO_PNG, "imagem PNG do produto novo nao gravada", _inicio_da_imagem(novo))
    R.exige(_nota_no_banco(chave) is not None, "nota com PNG nao gravada")


def _confere_recusa_de_preco(ctx, pid, preco_gravado):
    for preco in (0, -5.0):
        antes = saldos(pid)
        marca = ultimo_movimento()
        status, corpo = ctx.api("POST", "/api/storage/shelf/v1/allocation", {
            "productId": pid, "shelfId": ctx.prateleira_a,
            "productQuantity": 1, "productPrice": preco,
            "dateEnter": datetime.now().isoformat(),
        })
        R.exige(status == 400 and "O preço deve ser maior que zero." in _mensagem(corpo),
                "alocacao com preco %s nao foi recusada como o lote" % preco, "HTTP %s: %s" % (status, _mensagem(corpo)))
        confere_linhas(movimentos_depois(marca, pid), [])
        R.exige(saldos(pid) == antes, "saldo mudou numa alocacao recusada")
        entrada = entrada_de(pid, ctx.prateleira_a)
        gravado = entrada["preco"] if entrada else None
        R.exige(gravado == preco_gravado, "alocacao recusada mexeu no preco da prateleira", "esperado %s, gravado %s" % (preco_gravado, gravado))


@caso("CT-52", "Alocacao individual recusa preco zero ou negativo")
def ct52(ctx):
    pid = ctx.cria_produto(10, "CT52")
    _confere_recusa_de_preco(ctx, pid, None)

    antes = saldos(pid)
    marca = ultimo_movimento()
    status = _aloca(ctx, pid, ctx.prateleira_a, 4, 12.5)
    if not R.exige(status == 200, "alocacao com preco positivo recusada", "HTTP %s" % status):
        return
    movs = movimentos_depois(marca, pid)
    confere_linhas(movs, [(None, ALOCACAO, -4), (ctx.prateleira_a, ALOCACAO, 4)])
    confere_invariante(pid, antes, {None: 6, ctx.prateleira_a: 4}, movs)

    _confere_recusa_de_preco(ctx, pid, 12.5)


def _custo_da_venda(venda):
    custo = sql("SELECT ISNULL(CAST(SalCusto AS varchar(30)),'NULL') FROM dbo.Sale WHERE SalId=%d" % venda)[0][0]
    return None if custo == "NULL" else float(custo)


def _vende_e_carrinho(ctx, pid, entrada):
    status, individual = ctx.api("POST", "/api/storage/sales/v1", {
        "idEnter": entrada, "productId": pid, "qntd": 1, "dateSale": datetime.now().isoformat()})
    status_carrinho, carrinho = _carrinho(ctx, [(entrada, 1)])
    if not R.exige(status == 200 and isinstance(individual, dict) and status_carrinho == 200 and isinstance(carrinho, list) and len(carrinho) == 1,
                   "venda individual ou pelo carrinho recusada", "HTTP %s: %s; HTTP %s: %s" % (status, _mensagem(individual), status_carrinho, _mensagem(carrinho))):
        return None
    return [individual["id"], carrinho[0]["id"]]


def _confere_custo(ctx, vendas, esperado):
    for venda in vendas:
        gravado = _custo_da_venda(venda)
        status, vo = ctx.api("GET", "/api/storage/sales/v1/%d" % venda)
        exposto = vo.get("saleCost") if status == 200 and isinstance(vo, dict) else "HTTP %s" % status
        R.exige(gravado == esperado and exposto == esperado, "custo da venda %d diferente do esperado" % venda,
                "esperado %s, banco %s, API %s" % (esperado, gravado, exposto))


@caso("CT-53", "Venda guarda o custo do momento e a nota seguinte nao o muda")
def ct53(ctx):
    pid = ctx.cria_produto(0, "CT53")
    codigo = _gtin(5)
    status, corpo = _define_codigo(ctx, pid, codigo)
    if not R.exige(status == 200, "pre-condicao falhou: codigo nao gravado", "HTTP %s: %s" % (status, _mensagem(corpo))):
        return
    xml, _, _ = _nota([(codigo, "Item CT53", "UN", 10, 100.0)])
    status, corpo = _importa(ctx, xml, [_item_existente(1, pid, 1, 10)])
    if not R.exige(status == 200, "primeira nota recusada", "HTTP %s: %s" % (status, _mensagem(corpo))):
        return
    if not R.exige(_aloca(ctx, pid, ctx.prateleira_a, 8, 25.0) == 200, "pre-condicao falhou: alocacao recusada"):
        return
    entrada = entrada_de(pid, ctx.prateleira_a)
    if not R.exige(entrada is not None, "pre-condicao falhou: entrada nao criada"):
        return

    vendas = _vende_e_carrinho(ctx, pid, entrada["id"])
    if vendas is None:
        return
    _confere_custo(ctx, vendas, 10.0)

    xml, _, _ = _nota([(codigo, "Item CT53", "UN", 10, 200.0)])
    status, corpo = _importa(ctx, xml, [_item_existente(1, pid, 1, 10)])
    if not R.exige(status == 200, "segunda nota recusada", "HTTP %s: %s" % (status, _mensagem(corpo))):
        return
    custo_novo = _produto_no_banco(pid)["custo"]
    R.exige(custo_novo not in (None, 10.0), "a segunda nota nao mudou o custo do produto", "%r" % custo_novo)
    _confere_custo(ctx, vendas, 10.0)

    novas = _vende_e_carrinho(ctx, pid, entrada["id"])
    if novas is not None:
        _confere_custo(ctx, novas, custo_novo)

    sem_custo = ctx.cria_produto(5, "CT53 Sem Custo")
    if not R.exige(_aloca(ctx, sem_custo, ctx.prateleira_a, 4, 9.0) == 200, "pre-condicao falhou: alocacao do produto sem custo recusada"):
        return
    entrada = entrada_de(sem_custo, ctx.prateleira_a)
    if not R.exige(entrada is not None, "pre-condicao falhou: entrada do produto sem custo nao criada"):
        return
    vendas = _vende_e_carrinho(ctx, sem_custo, entrada["id"])
    if vendas is not None:
        _confere_custo(ctx, vendas, None)


_PREFIXO_USUARIO = "zz_ensaio_ct54_"

_SENHAS_FORA_DA_REGRA = [
    ("7 caracteres", "Ab1@xyz"),
    ("so letras", "abcdefgh"),
    ("so numeros", "12345678"),
    ("sem especial", "admin123"),
    ("espaco como unico especial", "abcd 1234"),
]


def _email_de(username):
    """O e-mail e obrigatorio no cadastro desde a #29 e unico no sistema; derivado do username,
    que ja e unico por execucao. O dominio example.com nao recebe e-mail de verdade."""
    return "%s@example.com" % username.lower()


def _confirma_email(username):
    """O login recusa e-mail pendente (RN-37): confirmado no banco, como o seed, para o caso entrar
    com o usuario que acabou de cadastrar. So o CT-68 confirma pelo link, porque o limite de cinco
    tentativas por minuto nos endpoints anonimos atrasaria os demais."""
    sql("UPDATE dbo.[User] SET UseEmailConfirmed=1, UseEmailConfirmedAt=GETDATE() WHERE UseUsername = '%s'"
        % username.replace("'", "''"))


def _apaga_usuarios_de_teste():
    """So existe usuario do CT-54 no banco se a regra regredir; ele nunca movimenta
    estoque, entao a FK do ledger nao impede apaga-lo."""
    sql("DELETE FROM dbo.[User] WHERE UseUsername LIKE '%s%%'" % _PREFIXO_USUARIO)


@caso("CT-54", "Cadastro de usuario recusa senha fora da regra e nao grava o usuario")
def ct54(ctx):
    _apaga_usuarios_de_teste()
    try:
        for indice, (descricao, senha) in enumerate(_SENHAS_FORA_DA_REGRA, 1):
            username = "%s%s_%d" % (_PREFIXO_USUARIO, EXECUCAO, indice)
            status, corpo = ctx.api("POST", "/api/auth/v1/create", {
                "username": username, "password": senha, "email": _email_de(username),
                "fullname": "%s %s CT54" % (PREFIXO, EXECUCAO), "type": 0,
            })
            R.exige(status == 400 and "A senha precisa ter ao menos 8 caracteres" in _mensagem(corpo),
                    "senha %s aceita no cadastro" % descricao, "HTTP %s: %s" % (status, _mensagem(corpo)))
            gravados = sql("SELECT COUNT(*) FROM dbo.[User] WHERE UseUsername = '%s'" % username)
            R.exige(int(gravados[0][0]) == 0, "usuario com senha %s ficou gravado" % descricao)
    finally:
        _apaga_usuarios_de_teste()


def _apaga_colaboradores_de_teste():
    """O colaborador do CT-55 nunca e responsavel por produto, entao sai direto do banco."""
    sql("DELETE FROM dbo.Employee WHERE EmpName LIKE '%s%%' "
        "AND NOT EXISTS (SELECT 1 FROM dbo.Product p WHERE p.ProEmpId = EmpId)"
        % PREFIXO.replace("'", "''"))


def _retrato(tabela):
    """Contagem e checksum da tabela inteira: qualquer insercao, alteracao ou exclusao muda o par."""
    linha = sql("SELECT COUNT(*), ISNULL(CHECKSUM_AGG(BINARY_CHECKSUM(*)), 0) FROM dbo.%s" % tabela)[0]
    return int(linha[0]), int(linha[1])


@caso("CT-55", "Usuario comum nao cadastra, nao altera nem exclui prateleira e colaborador")
def ct55(ctx):
    _apaga_colaboradores_de_teste()
    nome = "%s %s CT55" % (PREFIXO, EXECUCAO)
    agora = datetime.now().isoformat()
    try:
        # Alvos descartaveis, criados pelo administrador: se a trava regredir, o PUT e o
        # DELETE do usuario comum mexem neles, e nao no seed.
        prateleira = _cria_prateleira(ctx, "CT55", 10)
        status, corpo = ctx.api("POST", "/api/storage/employees/v1", {
            "name": nome, "rg": "CT55" + EXECUCAO, "cpf": EXECUCAO + "5", "dateRegister": agora})
        if status != 200 or not isinstance(corpo, dict):
            raise Erro("administrador nao cadastrou o colaborador de teste (HTTP %s): %s"
                       % (status, _mensagem(corpo)))
        colaborador = corpo["id"]

        comum = entrar(USUARIO_COMUM, SENHA_COMUM)
        antes = {t: _retrato(t) for t in ("Shelf", "Employee")}
        chamadas = [
            ("POST", "/api/storage/shelf/v1",
             {"name": nome + " Nova", "dataRegister": agora, "volume": 10}),
            ("PUT", "/api/storage/shelf/v1/%d" % prateleira,
             {"name": nome + " Alterada", "dataRegister": agora, "volume": 20}),
            ("DELETE", "/api/storage/shelf/v1/%d" % prateleira, None),
            ("POST", "/api/storage/employees/v1",
             {"name": nome + " Novo", "rg": "CT55N" + EXECUCAO, "cpf": EXECUCAO + "6", "dateRegister": agora}),
            ("PUT", "/api/storage/employees/v1/%d" % colaborador,
             {"name": nome + " Alterado", "rg": "CT55A" + EXECUCAO, "cpf": EXECUCAO + "7"}),
            ("DELETE", "/api/storage/employees/v1/%d" % colaborador, None),
        ]
        for metodo, caminho, corpo in chamadas:
            status, resposta = http(metodo, caminho, corpo, comum)
            R.exige(status == 403, "%s %s nao respondeu 403 ao usuario comum" % (metodo, caminho),
                    "HTTP %s: %s" % (status, _mensagem(resposta)))
        for tabela, retrato in antes.items():
            R.exige(_retrato(tabela) == retrato, "o usuario comum mudou a tabela %s" % tabela,
                    "antes %s, depois %s" % (retrato, _retrato(tabela)))
        R.nota("%s cadastrou a prateleira %d e o colaborador %d; %s tentou as seis escritas"
               % (USUARIO, prateleira, colaborador, USUARIO_COMUM))
    finally:
        _apaga_colaboradores_de_teste()


def _volume_gravado(prateleira):
    valor = sql("SELECT SheVolume FROM dbo.Shelf WHERE SheId=%d" % prateleira)[0][0]
    return None if valor in ("NULL", "") else float(valor)


@caso("CT-56", "Volume da prateleira nao pode ficar abaixo do ja ocupado")
def ct56(ctx):
    prateleira = _cria_prateleira(ctx, "CT56", 10)
    nome = "%s %s CT56" % (PREFIXO, EXECUCAO)
    pid = ctx.cria_produto(6, "CT56", volume=1.0)
    R.exige(_aloca(ctx, pid, prateleira, 5, 2.0) == 200, "pre-condicao falhou: alocacao de 5 L recusada")

    def edita(volume):
        return ctx.api("PUT", "/api/storage/shelf/v1/%d" % prateleira, {
            "name": nome, "dataRegister": datetime.now().isoformat(), "volume": volume})

    for volume, descricao in ((4, "4 L"), (None, "sem volume")):
        status, corpo = edita(volume)
        R.exige(status == 400 and "não pode ser menor que os 5 L já ocupados" in _mensagem(corpo),
                "volume %s abaixo dos 5 L ocupados foi aceito" % descricao,
                "HTTP %s: %s" % (status, _mensagem(corpo)))
        R.exige(_volume_gravado(prateleira) == 10, "volume mudou numa edicao recusada (%s)" % descricao,
                "gravado %s" % _volume_gravado(prateleira))

    # 5,5 L fica entre o ocupado (5 L) e o ocupado / 0,9 (5,56 L): aceito, mas acima do teto de 90%.
    status, corpo = edita(5.5)
    R.exige(status == 200 and _volume_gravado(prateleira) == 5.5,
            "volume entre o ocupado e o teto foi recusado", "HTTP %s: %s" % (status, _mensagem(corpo)))

    marca = ultimo_movimento()
    antes = saldos(pid)
    status, corpo = ctx.api("POST", "/api/storage/shelf/v1/allocation", {
        "productId": pid, "shelfId": prateleira, "productQuantity": 1,
        "productPrice": 2.0, "dateEnter": datetime.now().isoformat()})
    R.exige(status == 400 and "não comporta" in _mensagem(corpo),
            "prateleira acima do teto aceitou nova alocacao", "HTTP %s: %s" % (status, _mensagem(corpo)))
    R.exige(ultimo_movimento() == marca and saldos(pid) == antes,
            "alocacao recusada por capacidade gravou no ledger")
    R.nota("prateleira %d com 5 L ocupados: editada para 4 L, sem volume e 5,5 L, e depois alocada"
           % prateleira)


_PREFIXO_USUARIO_CT57 = "zz_ensaio_ct57_"
_SENHA_CT57 = "Ensaio@123"


def _apaga_usuarios_do_ct57():
    """O usuario do CT-57 nunca movimenta estoque, entao a FK do ledger nao impede apaga-lo."""
    sql("DELETE FROM dbo.[User] WHERE UseUsername LIKE '%s%%'" % _PREFIXO_USUARIO_CT57)


def _sessao_do_usuario(usuario_id):
    linha = sql("SELECT UseActive, UseSessionStamp, ISNULL(UseRefreshToken, '') FROM dbo.[User] WHERE id=%d"
                % usuario_id)
    return (linha[0][0] == "1", linha[0][1], linha[0][2]) if linha else None


def _entra_com_refresh(username):
    status, corpo = http("POST", "/api/auth/v1/signin", {"userName": username, "password": _SENHA_CT57})
    if status != 200 or not isinstance(corpo, dict):
        return status, None, None
    return status, corpo["accessToken"], corpo["refreshToken"]


def _acessos(token):
    """Uma rota da AuthenticationAPI e uma da API core: a checagem da sessao vale nos dois servicos."""
    return (http("GET", "/api/auth/v1/my-account", token=token)[0],
            http("GET", "/api/storage/shelf/v1", token=token)[0])


@caso("CT-57", "Desativar ou excluir o usuario derruba a sessao dele na hora")
def ct57(ctx):
    _apaga_usuarios_do_ct57()
    username = _PREFIXO_USUARIO_CT57 + EXECUCAO
    try:
        status, corpo = ctx.api("POST", "/api/auth/v1/create", {
            "username": username, "password": _SENHA_CT57, "email": _email_de(username),
            "fullname": "%s %s CT57" % (PREFIXO, EXECUCAO), "type": 0})
        if status != 200:
            raise Erro("administrador nao cadastrou o usuario de teste (HTTP %s): %s"
                       % (status, _mensagem(corpo)))
        usuario = id_do_usuario(username)
        _confirma_email(username)

        status, token, refresh = _entra_com_refresh(username)
        if status != 200:
            raise Erro("usuario de teste nao entrou (HTTP %s)" % status)
        R.exige(_acessos(token) == (200, 200), "token novo do usuario ativo foi recusado",
                "my-account e shelf: %s" % (_acessos(token),))
        _, carimbo, _ = _sessao_do_usuario(usuario)

        # Desativado: o token ainda no prazo cai na requisicao seguinte, o refresh e o login sao recusados.
        status, corpo = ctx.api("PATCH", "/api/auth/v1/%d/active" % usuario, {"active": False})
        R.exige(status == 200, "desativar respondeu HTTP %s" % status, _mensagem(corpo))
        ativo, carimbo_depois, refresh_no_banco = _sessao_do_usuario(usuario)
        R.exige(not ativo and carimbo_depois != carimbo and refresh_no_banco == "",
                "desativar nao gravou inativo, carimbo novo e refresh zerado",
                "ativo %s, carimbo trocado %s, refresh %r" % (ativo, carimbo_depois != carimbo, refresh_no_banco))
        R.exige(_acessos(token) == (401, 401), "token do usuario desativado ainda foi aceito",
                "my-account e shelf: %s" % (_acessos(token),))
        status, _ = http("POST", "/api/auth/v1/refresh", {"accessToken": token, "refreshToken": refresh})
        R.exige(status == 401, "refresh do usuario desativado respondeu HTTP %s" % status)
        R.exige(_entra_com_refresh(username)[0] == 401, "usuario desativado entrou de novo")

        # Reativado: entra de novo e o token novo vale.
        status, corpo = ctx.api("PATCH", "/api/auth/v1/%d/active" % usuario, {"active": True})
        R.exige(status == 200, "reativar respondeu HTTP %s" % status, _mensagem(corpo))
        status, token, _ = _entra_com_refresh(username)
        R.exige(status == 200, "usuario reativado nao entrou (HTTP %s)" % status)
        if token:
            R.exige(_acessos(token) == (200, 200), "token do usuario reativado foi recusado",
                    "my-account e shelf: %s" % (_acessos(token),))

            # Excluido: a linha some, e a checagem recusa o usuario ausente.
            status, corpo = ctx.api("DELETE", "/api/auth/v1/%d" % usuario)
            R.exige(status == 200, "excluir o usuario respondeu HTTP %s" % status, _mensagem(corpo))
            R.exige(_sessao_do_usuario(usuario) is None, "usuario excluido continua no banco")
            R.exige(_acessos(token) == (401, 401), "token do usuario excluido ainda foi aceito",
                    "my-account e shelf: %s" % (_acessos(token),))
        R.nota("usuario %d: desativado, reativado e excluido, conferido na AuthenticationAPI e na API core"
               % usuario)
    finally:
        _apaga_usuarios_do_ct57()


@caso("CT-58", "Data da venda so no mes corrente, e no dia 1o tambem o dia anterior")
def ct58(ctx):
    pid = ctx.cria_produto(12, "CT58")
    R.exige(_aloca(ctx, pid, ctx.prateleira_a, 10, 8.0) == 200, "pre-condicao falhou: alocacao recusada")
    ent = entrada_de(pid, ctx.prateleira_a)
    if not R.exige(ent is not None, "pre-condicao falhou: entrada nao criada"):
        return

    # Pelo relogio do servidor, como a API: o do roteiro pode estar em outro dia na virada.
    hoje = hora_servidor().date()
    amanha = hoje + timedelta(days=1)
    ontem = hoje - timedelta(days=1)
    # No dia 1o o dia anterior e aceito, entao a primeira data recusada recua um dia.
    antes_do_limite = hoje - timedelta(days=2) if hoje.day == 1 else hoje.replace(day=1) - timedelta(days=1)

    def meio_dia(dia):
        return datetime(dia.year, dia.month, dia.day, 12, 0).isoformat()

    recusas = [
        ("venda", amanha, "A data da venda não pode ser futura."),
        ("venda", antes_do_limite, "A data da venda não pode ser de um mês anterior ao corrente."),
        ("carrinho", amanha, "A data da venda não pode ser futura."),
        ("carrinho", antes_do_limite, "A data da venda não pode ser de um mês anterior ao corrente."),
    ]
    for via, dia, esperado in recusas:
        antes = saldos(pid)
        vendas = total_vendas()
        marca = ultimo_movimento()
        if via == "venda":
            status, corpo = ctx.api("POST", "/api/storage/sales/v1", {
                "idEnter": ent["id"], "productId": pid, "qntd": 1, "dateSale": meio_dia(dia)})
        else:
            status, corpo = ctx.api("POST", "/api/storage/sales/v1/batch", {
                "dateSale": meio_dia(dia), "items": [{"idEnter": ent["id"], "qntd": 1}]})
        R.exige(status == 400 and _mensagem(corpo) == esperado,
                "%s com data %s nao foi recusada como esperado" % (via, dia),
                "HTTP %s: %s" % (status, _mensagem(corpo)))
        confere_linhas(movimentos_depois(marca, pid), [])
        R.exige(saldos(pid) == antes, "saldo mudou na %s recusada com data %s" % (via, dia))
        R.exige(total_vendas() == vendas, "linha em Sale criada na %s recusada com data %s" % (via, dia))

    aceitas = [("venda", ontem, 2), ("carrinho", hoje, 3)]
    for via, dia, quantidade in aceitas:
        antes = saldos(pid)
        marca = ultimo_movimento()
        if via == "venda":
            status, corpo = ctx.api("POST", "/api/storage/sales/v1", {
                "idEnter": ent["id"], "productId": pid, "qntd": quantidade, "dateSale": meio_dia(dia)})
        else:
            status, corpo = ctx.api("POST", "/api/storage/sales/v1/batch", {
                "dateSale": meio_dia(dia), "items": [{"idEnter": ent["id"], "qntd": quantidade}]})
        if not R.exige(status == 200, "%s com data %s foi recusada" % (via, dia),
                       "HTTP %s: %s" % (status, _mensagem(corpo))):
            continue
        movs = movimentos_depois(marca, pid)
        confere_linhas(movs, [(ctx.prateleira_a, VENDA, -quantidade)])
        confere_carimbo(movs)
        confere_autor(ctx, movs)
        confere_invariante(pid, antes, {ctx.prateleira_a: antes[ctx.prateleira_a] - quantidade}, movs)
        gravada = sql("SELECT CONVERT(varchar(10), MAX(SalDateSale), 23) FROM dbo.Sale "
                      "WHERE SalEntId=%d AND SalQntd=%d" % (ent["id"], quantidade))[0][0]
        R.exige(gravada == dia.isoformat(), "%s gravou a data %s, e nao %s" % (via, gravada, dia))

    R.nota("hoje %s: recusadas %s e %s, na venda e no carrinho; aceitas %s e %s"
           % (hoje, amanha, antes_do_limite, ontem, hoje))


_PREFIXO_USUARIO_EMPRESA = "zz_ensaio_emp_"
_SENHA_EMPRESA = "Ensaio@123"
# CNPJs de exemplo com os digitos verificadores certos, diferentes do da empresa padrao.
_CNPJ_CT59 = "12131415000183"
_CNPJ_CT60 = "22233344000183"
_CNPJ_CT61 = "33344455000183"
_CNPJ_CT62 = "44455566000183"
_CNPJ_CT63 = "55566677000183"
_CNPJ_CT64 = "66677788000183"
_CNPJ_CT65 = "77788899000183"
_CNPJ_CT66 = "88899911000143"
_CNPJ_CT67 = "99911122000105"
_CNPJ_CT70 = "13141516000106"
_CNPJ_CT71 = "14151617000112"
_CNPJ_CT72 = "15161718000137"


def _desfaz_empresas_de_teste(admin):
    """Volta para a empresa padrao o que do CT-59 ao CT-67 e do CT-70 ao CT-72 foi posto nas empresas de teste, e so
    entao apaga os usuarios e as empresas: produto e prateleira saem depois pela limpeza de
    sempre. O que os usuarios de teste movimentaram ou importaram passa ao administrador do
    roteiro, porque o ledger e a nota nao deixam apagar o autor. O que e unico por empresa nao volta:
    o codigo do produto e a nota colidiriam com os da padrao, e um segundo Admin la confundiria a
    importacao de NF-e."""
    alvo = "SELECT ComId FROM dbo.Company WHERE ComName LIKE '%s%%'" % PREFIXO.replace("'", "''")
    sql("SET XACT_ABORT ON; BEGIN TRAN; "
        "UPDATE dbo.ProductStockMovement SET PsmUseId = %(admin)d WHERE PsmUseId IN "
        "(SELECT id FROM dbo.[User] WHERE UseUsername LIKE '%(usuario)s%%'); "
        "UPDATE dbo.Invoice SET InvUseId = %(admin)d WHERE InvUseId IN "
        "(SELECT id FROM dbo.[User] WHERE UseUsername LIKE '%(usuario)s%%'); "
        "DELETE FROM dbo.[User] WHERE UseUsername LIKE '%(usuario)s%%'; "
        "UPDATE dbo.[User] SET UseComId = 1 WHERE UseComId IN (%(alvo)s); "
        "DELETE n FROM dbo.InvoiceItem n JOIN dbo.Invoice i ON i.InvId = n.IniInvId WHERE i.InvComId IN (%(alvo)s); "
        "DELETE FROM dbo.Invoice WHERE InvComId IN (%(alvo)s); "
        "UPDATE dbo.Product SET ProCodigo = NULL, ProComId = 1 WHERE ProComId IN (%(alvo)s); "
        "UPDATE dbo.Shelf SET SheComId = 1 WHERE SheComId IN (%(alvo)s); "
        "UPDATE dbo.Employee SET EmpName = '%(prefixo)s ' + EmpName WHERE EmpName = '%(padrao)s' AND EmpComId IN (%(alvo)s); "
        "UPDATE dbo.Employee SET EmpComId = 1 WHERE EmpComId IN (%(alvo)s); "
        "DELETE FROM dbo.Company WHERE ComId IN (%(alvo)s); "
        "COMMIT" % {"alvo": alvo, "usuario": _PREFIXO_USUARIO_EMPRESA, "admin": admin,
                    "prefixo": PREFIXO.replace("'", "''"), "padrao": COLABORADOR_PADRAO})


def _abre_outra_empresa(ctx, codigo, cnpj):
    """Cria uma empresa no banco com um administrador e um colaborador proprios. Devolve o id dela
    e o mesmo contexto logado nela; a lista de criados e a mesma, entao os produtos dela saem na
    limpeza de sempre."""
    _desfaz_empresas_de_teste(ctx.usuario)
    nome = "%s %s %s" % (PREFIXO, EXECUCAO, codigo)
    username = _PREFIXO_USUARIO_EMPRESA + codigo + "_" + EXECUCAO
    empresa = int(sql("INSERT INTO dbo.Company (ComName, ComCnpj, ComDateRegister, ComActive) "
                      "OUTPUT INSERTED.ComId VALUES ('%s', '%s', GETDATE(), 1)"
                      % (nome.replace("'", "''"), cnpj))[0][0])
    status, corpo = ctx.api("POST", "/api/auth/v1/create", {
        "username": username, "password": _SENHA_EMPRESA, "email": _email_de(username), "fullname": nome, "type": 1})
    if status != 200:
        raise Erro("administrador nao cadastrou o usuario de teste (HTTP %s): %s" % (status, _mensagem(corpo)))
    usuario = id_do_usuario(username)
    sql("UPDATE dbo.[User] SET UseComId=%d WHERE id=%d" % (empresa, usuario))
    _confirma_email(username)

    outra = copy.copy(ctx)
    outra.token, outra.usuario = entrar(username, _SENHA_EMPRESA), usuario
    outra.funcionario = _cadastra_colaborador(outra, nome, codigo, "1")
    return empresa, outra


def _cadastra_colaborador(ctx, nome, codigo, digito):
    status, corpo = ctx.api("POST", "/api/storage/employees/v1", {
        "name": nome, "rg": codigo + digito + EXECUCAO, "cpf": EXECUCAO + digito,
        "dateRegister": datetime.now().isoformat()})
    if status != 200 or not isinstance(corpo, dict):
        raise Erro("colaborador %r nao cadastrado (HTTP %s): %s" % (nome, status, _mensagem(corpo)))
    return corpo["id"]


def _fecha_outra_empresa(ctx):
    _desfaz_empresas_de_teste(ctx.usuario)
    # Os produtos saem so na limpeza do fim; ate la, voltam ao colaborador do roteiro para os de
    # teste poderem sair agora.
    sql("UPDATE dbo.Product SET ProEmpId=%s WHERE ProEmpId IN (SELECT EmpId FROM dbo.Employee WHERE EmpName LIKE '%s%%')"
        % ("NULL" if ctx.funcionario is None else int(ctx.funcionario), PREFIXO.replace("'", "''")))
    _apaga_colaboradores_de_teste()


def _ids(token, caminho):
    status, corpo = http("GET", caminho, token=token)
    if status != 200 or not isinstance(corpo, list):
        raise Erro("listagem %s respondeu HTTP %s: %s" % (caminho, status, _mensagem(corpo)))
    return {item["id"] for item in corpo}


@caso("CT-59", "Cada empresa so enxerga os proprios dados pelo gateway")
def ct59(ctx):
    _desfaz_empresas_de_teste(ctx.usuario)
    nome = "%s %s CT59" % (PREFIXO, EXECUCAO)
    username = _PREFIXO_USUARIO_EMPRESA + "59_" + EXECUCAO
    colaborador = None
    try:
        empresa = int(sql("INSERT INTO dbo.Company (ComName, ComCnpj, ComDateRegister, ComActive) "
                          "OUTPUT INSERTED.ComId VALUES ('%s', '%s', GETDATE(), 1)"
                          % (nome.replace("'", "''"), _CNPJ_CT59))[0][0])

        # Montado pelo administrador da empresa padrao e movido para a de teste no banco, porque a
        # gravacao ainda nao tira a empresa do token: um de cada entidade que o gateway lista.
        prateleira = _cria_prateleira(ctx, "CT59", 10)
        status, corpo = ctx.api("POST", "/api/storage/employees/v1", {
            "name": nome, "rg": "CT59" + EXECUCAO, "cpf": EXECUCAO + "9",
            "dateRegister": datetime.now().isoformat()})
        if status != 200 or not isinstance(corpo, dict):
            raise Erro("administrador nao cadastrou o colaborador de teste (HTTP %s): %s"
                       % (status, _mensagem(corpo)))
        colaborador = corpo["id"]
        pid = ctx.cria_produto(5, "CT59")
        if _aloca(ctx, pid, prateleira, 3, 9.0) != 200:
            raise Erro("pre-condicao falhou: alocacao recusada")
        entrada = entrada_de(pid, prateleira)["id"]
        if _vende(ctx, pid, entrada, 1) != 200:
            raise Erro("pre-condicao falhou: venda recusada")
        venda = int(sql("SELECT MAX(SalId) FROM dbo.Sale WHERE SalEntId=%d" % entrada)[0][0])
        status, corpo = ctx.api("POST", "/api/auth/v1/create", {
            "username": username, "password": _SENHA_EMPRESA, "email": _email_de(username), "fullname": nome, "type": 1})
        if status != 200:
            raise Erro("administrador nao cadastrou o usuario de teste (HTTP %s): %s"
                       % (status, _mensagem(corpo)))
        usuario = id_do_usuario(username)
        sql("SET XACT_ABORT ON; BEGIN TRAN; "
            "UPDATE dbo.Product SET ProComId=%(e)d, ProEmpId=%(c)d WHERE ProId=%(p)d; "
            "UPDATE dbo.Shelf SET SheComId=%(e)d WHERE SheId=%(s)d; "
            "UPDATE dbo.Employee SET EmpComId=%(e)d WHERE EmpId=%(c)d; "
            "UPDATE dbo.[User] SET UseComId=%(e)d WHERE id=%(u)d; "
            "COMMIT" % {"e": empresa, "c": colaborador, "p": pid, "s": prateleira, "u": usuario})

        da_outra = {
            "produtos": ("/api/storage/products/v1", "/api/storage/products/v1/%d", pid),
            "prateleiras": ("/api/storage/shelf/v1", "/api/storage/shelf/v1/%d", prateleira),
            "colaboradores": ("/api/storage/employees/v1", "/api/storage/employees/v1/%d", colaborador),
            "entradas": ("/api/storage/shelf/v1/allocation", "/api/storage/shelf/v1/allocation/%d", entrada),
            "vendas": ("/api/storage/sales/v1", "/api/storage/sales/v1/%d", venda),
            "usuarios": ("/api/auth/v1", "/api/auth/v1/%d", usuario),
        }
        _confirma_email(username)
        token_outra = entrar(username, _SENHA_EMPRESA)
        for entidade, (lista, detalhe, alvo) in da_outra.items():
            # A empresa padrao nao ve o da outra, nem na lista nem pelo id.
            padrao = _ids(ctx.token, lista)
            R.exige(alvo not in padrao, "a empresa padrao ve %s %d da outra na lista" % (entidade, alvo))
            status, _ = ctx.api("GET", detalhe % alvo)
            R.exige(status != 200, "a empresa padrao abre %s %d da outra pelo id" % (entidade, alvo),
                    "HTTP %s" % status)

            # A outra ve so o que e dela, e nada da empresa padrao pelo id.
            outra = _ids(token_outra, lista)
            R.exige(outra == {alvo}, "a outra empresa nao ve so os proprios %s" % entidade,
                    "esperado {%d}, veio %s" % (alvo, sorted(outra)))
            status, _ = http("GET", detalhe % alvo, token=token_outra)
            R.exige(status == 200, "a outra empresa nao abre %s %d pelo id" % (entidade, alvo),
                    "HTTP %s" % status)
            if padrao:
                do_padrao = min(padrao)
                status, _ = http("GET", detalhe % do_padrao, token=token_outra)
                R.exige(status != 200, "a outra empresa abre %s %d da padrao pelo id" % (entidade, do_padrao),
                        "HTTP %s" % status)
        R.nota("empresa %d: produto %d, prateleira %d, colaborador %d, entrada %d, venda %d e usuario %d"
               % (empresa, pid, prateleira, colaborador, entrada, venda, usuario))
    finally:
        _desfaz_empresas_de_teste(ctx.usuario)
        if colaborador is not None:
            # O produto sai so na limpeza do fim; ate la, volta ao colaborador do roteiro para o
            # de teste poder sair agora.
            sql("UPDATE dbo.Product SET ProEmpId=%s WHERE ProEmpId=%d"
                % ("NULL" if ctx.funcionario is None else int(ctx.funcionario), colaborador))
            _apaga_colaboradores_de_teste()


def _empresa_gravada(tabela, coluna, chave, valor):
    linhas = sql("SELECT %s FROM dbo.%s WHERE %s = %s" % (coluna, tabela, chave, valor))
    return int(linhas[0][0]) if linhas else None


@caso("CT-60", "O que cada empresa cria fica nela, mesmo com outra empresa no corpo")
def ct60(ctx):
    _desfaz_empresas_de_teste(ctx.usuario)
    nome = "%s %s CT60" % (PREFIXO, EXECUCAO)
    username = _PREFIXO_USUARIO_EMPRESA + "60_" + EXECUCAO
    colaborador = None
    try:
        empresa = int(sql("INSERT INTO dbo.Company (ComName, ComCnpj, ComDateRegister, ComActive) "
                          "OUTPUT INSERTED.ComId VALUES ('%s', '%s', GETDATE(), 1)"
                          % (nome.replace("'", "''"), _CNPJ_CT60))[0][0])
        # O usuario e o unico que muda de empresa no banco: nao ha rota que escolha a empresa.
        status, corpo = ctx.api("POST", "/api/auth/v1/create", {
            "username": username, "password": _SENHA_EMPRESA, "email": _email_de(username), "fullname": nome, "type": 1})
        if status != 200:
            raise Erro("administrador nao cadastrou o usuario de teste (HTTP %s): %s"
                       % (status, _mensagem(corpo)))
        sql("UPDATE dbo.[User] SET UseComId=%d WHERE id=%d" % (empresa, id_do_usuario(username)))
        _confirma_email(username)
        token = entrar(username, _SENHA_EMPRESA)

        def cria(caminho, corpo):
            status, resposta = http("POST", caminho, corpo, token)
            if status != 200:
                raise Erro("a outra empresa nao criou em %s (HTTP %s): %s" % (caminho, status, _mensagem(resposta)))
            return resposta

        # Cada corpo diz que o registro e da empresa padrao, pelos nomes que a coluna poderia ter.
        da_padrao = {"comId": 1, "companyId": 1}
        agora = datetime.now().isoformat()
        colaborador = cria("/api/storage/employees/v1", dict(da_padrao, empComId=1, name=nome,
                           rg="CT60" + EXECUCAO, cpf=EXECUCAO + "0", dateRegister=agora))["id"]
        prateleira = cria("/api/storage/shelf/v1", dict(da_padrao, sheComId=1, name=nome,
                          dataRegister=agora, volume=10))["id"]
        # O POST de produto devolve id 0; o id sai do banco, como no cria_produto.
        cria("/api/storage/products/v1", dict(da_padrao, proComId=1, name=nome, descricao=DESCRICAO,
             dateRegister=agora, qntd=0, minimumStock=0, volume=0.01, employeeId=colaborador, proImage=None))
        produto = _id_pelo_nome(ctx, nome)
        usuario_novo = _PREFIXO_USUARIO_EMPRESA + "60b_" + EXECUCAO
        cria("/api/auth/v1/create", dict(da_padrao, useComId=1, username=usuario_novo,
             password=_SENHA_EMPRESA, email=_email_de(usuario_novo), fullname=nome, type=0))
        xml, chave, _ = _nota([(None, "Item CT60", "UN", 2, 10.0)])
        cria("/api/storage/invoices/v1", dict(da_padrao, invComId=1, xml=xml,
             items=[_item_existente(1, produto, 1, 2)]))

        # E o caminho inverso: a empresa padrao mandando a outra no corpo.
        status, corpo = ctx.api("POST", "/api/storage/products/v1", {
            "comId": empresa, "companyId": empresa, "proComId": empresa, "name": nome + " da padrao",
            "descricao": DESCRICAO, "dateRegister": agora, "qntd": 0, "minimumStock": 0,
            "volume": 0.01, "employeeId": ctx.funcionario, "proImage": None})
        if status != 200:
            raise Erro("a empresa padrao nao criou o produto (HTTP %s): %s" % (status, _mensagem(corpo)))
        do_padrao = _id_pelo_nome(ctx, nome + " da padrao")

        gravadas = {
            "colaborador": _empresa_gravada("Employee", "EmpComId", "EmpId", colaborador),
            "prateleira": _empresa_gravada("Shelf", "SheComId", "SheId", prateleira),
            "produto": _empresa_gravada("Product", "ProComId", "ProId", produto),
            "usuario": _empresa_gravada("[User]", "UseComId", "UseUsername", "'%s'" % usuario_novo),
            "nota": _empresa_gravada("Invoice", "InvComId", "InvChave", "'%s'" % chave),
        }
        for entidade, gravada in gravadas.items():
            R.exige(gravada == empresa, "%s criado pela outra empresa foi gravado na empresa %s" % (entidade, gravada),
                    "esperado %d" % empresa)
        gravada = _empresa_gravada("Product", "ProComId", "ProId", do_padrao)
        R.exige(gravada == 1, "produto criado pela empresa padrao foi gravado na empresa %s" % gravada)

        # Sem padrao no banco, um ComId esquecido falharia na FK em vez de cair na empresa 1.
        padroes = sql("SELECT COUNT(*) FROM sys.default_constraints d JOIN sys.columns c "
                      "ON c.object_id = d.parent_object_id AND c.column_id = d.parent_column_id "
                      "WHERE c.name IN ('UseComId','ProComId','SheComId','EmpComId','InvComId')")
        R.exige(int(padroes[0][0]) == 0, "coluna de empresa ainda tem padrao no banco", "%s padroes" % padroes[0][0])
        R.nota("empresa %d: colaborador %d, prateleira %d, produto %d, usuario %s e nota %s nela; produto %d na padrao"
               % (empresa, colaborador, prateleira, produto, usuario_novo, chave[-8:], do_padrao))
    finally:
        _desfaz_empresas_de_teste(ctx.usuario)
        if colaborador is not None:
            sql("UPDATE dbo.Product SET ProEmpId=%s WHERE ProEmpId=%d"
                % ("NULL" if ctx.funcionario is None else int(ctx.funcionario), colaborador))
            _apaga_colaboradores_de_teste()


# Nenhuma linha chega a este id: serve de comparacao para o id que existe, mas em outra empresa.
_ID_INEXISTENTE = 2147480000


def _referencias_a_outra_empresa(nome, meu, alheio):
    """Toda operacao que recebe o id de produto, prateleira, entrada ou colaborador: uma chamada
    valida em tudo, menos no id que vem de `alheio`. Devolve (descricao, metodo, caminho, corpo)."""
    agora = datetime.now().isoformat()
    produtos, alocacoes = "/api/storage/products/v1", "/api/storage/shelf/v1/allocation"
    vendas, inventario = "/api/storage/sales/v1", "/api/storage/shelf/v1/%d/inventory"
    notas = "/api/storage/invoices/v1"

    def aloca(produto, prateleira, colaborador=None):
        return {"productId": produto, "shelfId": prateleira, "productQuantity": 1, "productPrice": 5.0,
                "employeeId": colaborador, "dateEnter": agora}

    def lote(produto, prateleira, colaborador=None):
        # O primeiro item e valido: a recusa do segundo nao pode deixa-lo gravado.
        return {"items": [
            {"productId": meu["produto"], "shelfId": meu["prateleira"], "qntd": 1, "price": 5.0},
            {"productId": produto, "shelfId": prateleira, "qntd": 1, "price": 5.0, "employeeId": colaborador}]}

    def cadastro(sufixo):
        return {"name": nome + sufixo, "descricao": DESCRICAO, "dateRegister": agora, "qntd": 1,
                "minimumStock": 0, "volume": 0.01, "employeeId": alheio["colaborador"], "proImage": None}

    def nota(item):
        return {"xml": _nota([(None, "Item CT61", "UN", 2, 10.0)])[0], "items": [item]}

    return [
        ("alocar em prateleira alheia", "POST", alocacoes, aloca(meu["produto"], alheio["prateleira"])),
        ("alocar produto alheio", "POST", alocacoes, aloca(alheio["produto"], meu["prateleira"])),
        ("alocar com colaborador alheio", "POST", alocacoes,
         aloca(meu["produto"], meu["prateleira"], alheio["colaborador"])),
        ("lote em prateleira alheia", "POST", alocacoes + "/batch", lote(meu["outro"], alheio["prateleira"])),
        ("lote com produto alheio", "POST", alocacoes + "/batch", lote(alheio["produto"], meu["prateleira"])),
        ("lote com colaborador alheio", "POST", alocacoes + "/batch",
         lote(meu["outro"], meu["prateleira"], alheio["colaborador"])),
        ("transferir para prateleira alheia", "POST", alocacoes + "/%d/transfer" % meu["entrada"],
         {"shelfId": alheio["prateleira"]}),
        ("transferir entrada alheia", "POST", alocacoes + "/%d/transfer" % alheio["entrada"],
         {"shelfId": meu["prateleira"]}),
        ("desfazer entrada alheia", "PUT", alocacoes + "/%d" % alheio["entrada"], None),
        ("contar prateleira alheia", "POST", inventario % alheio["prateleira"],
         {"reason": "Contagem do roteiro", "items": [{"enterId": alheio["entrada"], "countedQntd": 1}]}),
        ("contar entrada alheia", "POST", inventario % meu["prateleira"],
         {"reason": "Contagem do roteiro", "items": [{"enterId": meu["entrada"], "countedQntd": 1},
                                                     {"enterId": alheio["entrada"], "countedQntd": 1}]}),
        ("vender entrada alheia", "POST", vendas,
         {"idEnter": alheio["entrada"], "productId": alheio["alocado"], "qntd": 1, "dateSale": agora}),
        ("carrinho com entrada alheia", "POST", vendas + "/batch",
         {"dateSale": agora, "items": [{"idEnter": meu["entrada"], "qntd": 1},
                                       {"idEnter": alheio["entrada"], "qntd": 1}]}),
        ("cadastrar produto com colaborador alheio", "POST", produtos, cadastro(" Novo")),
        ("editar produto com colaborador alheio", "PUT", produtos + "/%d" % meu["produto"], cadastro(" Editado")),
        ("editar produto alheio", "PUT", produtos + "/%d" % alheio["produto"],
         dict(cadastro(" Alheio"), employeeId=meu["colaborador"])),
        ("ajustar produto alheio", "POST", produtos + "/%d/adjust-stock" % alheio["produto"],
         {"quantity": 1, "reason": "Perda no roteiro"}),
        ("nota com produto alheio", "POST", notas, nota(_item_existente(1, alheio["produto"], 1, 2))),
        ("nota com colaborador alheio", "POST", notas, nota(_item_novo(1, nome + " Nota", 1, 2, alheio["colaborador"]))),
    ]


def _exige_como_inexistente(lado, quem, alheio, chamadas):
    """Faz cada chamada de chamadas(ids) com os ids da outra empresa e de novo com um que nunca existiu.
    A resposta tem de ser a mesma: so ser recusada nao basta, porque um motivo diferente ja contaria
    que o id existe na outra empresa. Devolve quantas chamadas conferiu."""
    ids = re.compile(r"\b(%s)\b" % "|".join(str(i) for i in (_ID_INEXISTENTE, *alheio.values())))
    pares = list(zip(chamadas(alheio), chamadas(dict.fromkeys(alheio, _ID_INEXISTENTE))))
    for (descricao, metodo, caminho, corpo), (_, _, caminho_nada, corpo_nada) in pares:
        status, resposta = lado.api(metodo, caminho, corpo)
        status_nada, resposta_nada = lado.api(metodo, caminho_nada, corpo_nada)
        motivo, motivo_nada = (ids.sub("ID", _mensagem(r)) for r in (resposta, resposta_nada))
        R.exige(status == 400 and "não encontrad" in motivo,
                "%s nao foi recusada como inexistente: %s" % (quem, descricao),
                "HTTP %s: %s" % (status, motivo[:200]))
        R.exige((status, motivo) == (status_nada, motivo_nada),
                "%s distingue o id da outra de um inexistente: %s" % (quem, descricao),
                "HTTP %s: %s | HTTP %s: %s" % (status, motivo[:200], status_nada, motivo_nada[:200]))
    return len(pares)


@caso("CT-61", "Referencia a outra empresa e recusada como inexistente, sem movimentacao")
def ct61(ctx):
    nome = "%s %s CT61" % (PREFIXO, EXECUCAO)
    try:
        empresa, outra = _abre_outra_empresa(ctx, "CT61", _CNPJ_CT61)

        def monta(lado, sufixo):
            tem = {"prateleira": _cria_prateleira(lado, "CT61 " + sufixo, 10),
                   "colaborador": lado.funcionario}
            for papel in ("produto", "outro", "alocado"):
                tem[papel] = lado.cria_produto(5, "CT61 %s %s" % (sufixo, papel))
            # O caminho feliz: com tudo da mesma empresa, a alocacao e a venda passam.
            antes, marca = saldos(tem["alocado"]), ultimo_movimento()
            if _aloca(lado, tem["alocado"], tem["prateleira"], 3, 9.0) != 200:
                raise Erro("pre-condicao falhou: alocacao da empresa %s recusada" % sufixo)
            tem["entrada"] = entrada_de(tem["alocado"], tem["prateleira"])["id"]
            R.exige(_vende(lado, tem["alocado"], tem["entrada"], 1) == 200,
                    "venda da propria entrada recusada na empresa %s" % sufixo)
            movs = movimentos_depois(marca, tem["alocado"])
            confere_linhas(movs, [(None, ALOCACAO, -3), (tem["prateleira"], ALOCACAO, 3),
                                  (tem["prateleira"], VENDA, -1)])
            confere_carimbo(movs)
            confere_autor(lado, movs)
            confere_invariante(tem["alocado"], antes, {None: 2, tem["prateleira"]: 2}, movs)
            return tem

        da_padrao, da_outra = monta(ctx, "Padrao"), monta(outra, "Outra")
        tabelas = ("ProductStockMovement", "Product", "Enter", "Sale", "Shelf", "Employee", "Invoice")
        antes = {t: _retrato(t) for t in tabelas}

        tentativas = 0
        for lado, meu, alheio in ((ctx, da_padrao, da_outra), (outra, da_outra, da_padrao)):
            quem = "a empresa padrao" if lado is ctx else "a outra empresa"
            tentativas += _exige_como_inexistente(
                lado, quem, alheio, lambda ids: _referencias_a_outra_empresa(nome, meu, ids))

        for tabela, retrato in antes.items():
            R.exige(_retrato(tabela) == retrato, "as tentativas recusadas mudaram a tabela %s" % tabela,
                    "antes %s, depois %s" % (retrato, _retrato(tabela)))
        R.nota("%d referencias cruzadas entre a empresa padrao e a %d, cada uma comparada a um id inexistente"
               % (tentativas, empresa))
    finally:
        _fecha_outra_empresa(ctx)


@caso("CT-62", "Codigo de produto, chave de NF-e e colaborador padrao valem por empresa")
def ct62(ctx):
    try:
        empresa, outra = _abre_outra_empresa(ctx, "CT62", _CNPJ_CT62)
        lados = (("padrao", ctx), ("outra", outra))
        codigo = _gtin(0)

        def nome(sufixo):
            return "%s %s CT62 %s" % (PREFIXO, EXECUCAO, sufixo)

        # O mesmo codigo entra nas duas empresas e, dentro de cada uma, so num produto.
        dono, segundo = {}, {}
        for lado, quem in lados:
            dono[lado] = quem.cria_produto(0, "CT62 %s dono" % lado)
            segundo[lado] = quem.cria_produto(0, "CT62 %s segundo" % lado)
        for lado, quem in lados:
            status, corpo = _define_codigo(quem, dono[lado], codigo)
            R.exige(status == 200, "codigo recusado na empresa %s" % lado, "HTTP %s: %s" % (status, _mensagem(corpo)))
        for lado, quem in lados:
            status, corpo = _define_codigo(quem, segundo[lado], codigo)
            R.exige(status == 400 and nome("%s dono" % lado) in _mensagem(corpo),
                    "codigo repetido na empresa %s nao foi recusado pelo produto dela" % lado,
                    "HTTP %s: %s" % (status, _mensagem(corpo)))

        # A mesma nota entra nas duas e, dentro de cada uma, so uma vez. A previa de cada empresa liga
        # o item ao produto dela e nao conta que a outra ja importou.
        xml, chave, _ = _nota([(codigo, "Item CT62", "UN", 2, 10.0)])
        for lado, quem in lados:
            status, previa = _previa(quem, xml)
            R.exige(status == 200 and previa["items"][0].get("productId") == dono[lado],
                    "previa na empresa %s nao ligou o item ao produto dela" % lado, "HTTP %s: %s" % (status, _mensagem(previa)))
            R.exige(status == 200 and previa.get("importadaEm") is None,
                    "previa na empresa %s da por importada a nota da outra" % lado, _mensagem(previa))
            antes, marca = saldos(dono[lado]), ultimo_movimento()
            status, corpo = _importa(quem, xml, [_item_existente(1, dono[lado], 1, 2)])
            R.exige(status == 200, "nota recusada na empresa %s" % lado, "HTTP %s: %s" % (status, _mensagem(corpo)))
            movs = movimentos_depois(marca)
            R.exige({m["produto"] for m in movs} == {dono[lado]}, "a nota da empresa %s movimentou outro produto" % lado,
                    "%s" % movs)
            confere_linhas(movs, [(None, ENTRADA, 2)])
            confere_carimbo(movs)
            confere_autor(quem, movs)
            confere_invariante(dono[lado], antes, {None: 2}, movs)
        marca = ultimo_movimento()
        for lado, quem in lados:
            status, corpo = _importa(quem, xml, [_item_existente(1, dono[lado], 1, 2)])
            R.exige(status == 400 and "já foi importada" in _mensagem(corpo), "nota reimportada na empresa %s" % lado,
                    "HTTP %s: %s" % (status, _mensagem(corpo)))
        confere_linhas(movimentos_depois(marca), [])
        notas = sorted(int(l[0]) for l in sql("SELECT InvComId FROM dbo.Invoice WHERE InvChave = '%s'" % chave))
        R.exige(notas == [1, empresa], "a nota nao ficou uma vez em cada empresa", "gravada em %s" % notas)

        # Sem Admin na empresa, o da padrao nao serve: o item e recusado.
        xml, chave_nova, _ = _nota([(None, "Item novo CT62", "UN", 1, 5.0)])
        itens = [_item_novo(1, nome("outra novo"), 1, 1)]
        status, corpo = _importa(outra, xml, itens)
        R.exige(status == 400 and "nenhum colaborador chamado %s" % COLABORADOR_PADRAO in _mensagem(corpo),
                "produto novo sem responsavel aceito em empresa sem %s" % COLABORADOR_PADRAO,
                "HTTP %s: %s" % (status, _mensagem(corpo)))
        R.exige(_id_pelo_nome(ctx, nome("outra novo")) is None, "a nota recusada criou o produto")

        # Com um Admin em cada empresa, o produto novo fica com o da sua.
        padrao = {"padrao": colaborador_padrao(),
                  "outra": _cadastra_colaborador(outra, COLABORADOR_PADRAO, "CT62", "2")}
        for lado, quem in lados:
            status, corpo = _importa(quem, xml, [_item_novo(1, nome("%s novo" % lado), 1, 1)])
            R.exige(status == 200, "nota com produto novo recusada na empresa %s" % lado,
                    "HTTP %s: %s" % (status, _mensagem(corpo)))
            novo = _id_pelo_nome(ctx, nome("%s novo" % lado))
            if R.exige(novo is not None, "produto novo nao foi criado na empresa %s" % lado):
                responsavel = _produto_no_banco(novo)["responsavel"]
                R.exige(responsavel == padrao[lado], "produto novo da empresa %s com o responsavel errado" % lado,
                        "esperado %s, gravado %s" % (padrao[lado], responsavel))

        # Por baixo da checagem da API, e o indice do banco que segura a repeticao na mesma empresa.
        for indice, comando in (
                ("UQ_Product_codigo", "UPDATE dbo.Product SET ProCodigo='%s' WHERE ProId=%d" % (codigo, segundo["outra"])),
                ("UQ_Invoice_chave", "UPDATE dbo.Invoice SET InvChave='%s' WHERE InvChave='%s' AND InvComId=%d"
                                     % (chave, chave_nova, empresa))):
            try:
                sql(comando)
                R.exige(False, "o banco aceitou a repeticao que o %s devia recusar" % indice)
            except Erro as e:
                R.exige(indice in str(e), "o banco recusou a repeticao por outro motivo", str(e)[:200])
        R.nota("codigo %s e nota %s na padrao e na empresa %d; Admin %s e %s"
               % (codigo, chave[-8:], empresa, padrao["padrao"], padrao["outra"]))
    finally:
        _fecha_outra_empresa(ctx)


# Ano sem nenhuma venda de verdade, para o mes do caso so ter as vendas que ele pos la.
_ANO_CT63 = 1990


def _baixa(token, caminho):
    """Como o http(), mas com o corpo em bytes: o Excel e o PDF nao sao texto."""
    req = urllib.request.Request(GATEWAY + caminho, method="GET")
    req.add_header("Authorization", "Bearer " + token)
    try:
        with urllib.request.urlopen(req, timeout=120) as r:
            return r.status, r.read()
    except urllib.error.HTTPError as e:
        return e.code, e.read()


def _conteudo_do_excel(arquivo):
    """Os textos da planilha e quantas linhas ela tem, com o cabecalho."""
    with zipfile.ZipFile(io.BytesIO(arquivo)) as z:
        textos = "".join(z.read(n).decode("utf-8") for n in z.namelist()
                         if n.endswith("sharedStrings.xml") or "/worksheets/sheet" in n)
        linhas = sum(len(re.findall(r"<(?:\w+:)?row\b", z.read(n).decode("utf-8")))
                     for n in z.namelist() if "/worksheets/sheet" in n)
    return textos, linhas


@caso("CT-63", "Relatorio e dashboard de uma empresa nao tem dados da outra")
def ct63(ctx):
    relatorios = "/api/storage/reports/v1/"
    pergunta = "/api/storage/ai/v1/analyse-sales"
    try:
        empresa, outra = _abre_outra_empresa(ctx, "CT63", _CNPJ_CT63)

        def monta(lado, sufixo, preco, quantidade, mes_so_dela):
            tem = {"quem": lado, "nome": "%s %s CT63 %s" % (PREFIXO, EXECUCAO, sufixo),
                   "produto": lado.cria_produto(20, "CT63 " + sufixo),
                   "prateleira": _cria_prateleira(lado, "CT63 " + sufixo, 10),
                   "total": preco * quantidade, "unidades": quantidade, "mes": mes_so_dela}
            if _aloca(lado, tem["produto"], tem["prateleira"], 3 * quantidade, preco) != 200:
                raise Erro("pre-condicao falhou: alocacao da empresa %s recusada" % sufixo)
            entrada = entrada_de(tem["produto"], tem["prateleira"])["id"]
            for _ in range(3):
                if _vende(lado, tem["produto"], entrada, quantidade) != 200:
                    raise Erro("pre-condicao falhou: venda da empresa %s recusada" % sufixo)
            vendas = [int(l[0]) for l in sql("SELECT SalId FROM dbo.Sale WHERE SalEntId=%d ORDER BY SalId" % entrada)]
            # Uma venda fica hoje, para a cobertura do estoque; as outras vao, no banco, para um mes
            # em que so esta empresa vendeu e para marco, em que as duas venderam.
            for venda, mes in zip(vendas, (mes_so_dela, 3)):
                sql("UPDATE dbo.Sale SET SalDateSale='%d%02d15' WHERE SalId=%d" % (_ANO_CT63, mes, venda))
            return tem

        padrao = monta(ctx, "Padrao", 10.0, 1, 1)
        da_outra = monta(outra, "Outra", 7.0, 2, 2)

        for lado, dela, alheia in (("padrao", padrao, da_outra), ("outra", da_outra, padrao)):
            token = dela["quem"].token

            def periodo(mes):
                return "?month=%d&year=%d" % (mes, _ANO_CT63)

            # No mes em que so a outra vendeu nao ha o que exportar; no seu, ha.
            for arquivo, assinatura in (("export-excel", b"PK"), ("export-pdf", b"%PDF")):
                status, corpo = _baixa(token, relatorios + arquivo + periodo(dela["mes"]))
                R.exige(status == 200 and corpo.startswith(assinatura),
                        "%s recusado na empresa %s" % (arquivo, lado), "HTTP %s: %r" % (status, corpo[:200]))
                status, corpo = _baixa(token, relatorios + arquivo + periodo(alheia["mes"]))
                R.exige(status == 400 and "Não há vendas" in corpo.decode("utf-8", "replace"),
                        "%s da empresa %s tem as vendas da outra" % (arquivo, lado), "HTTP %s: %r" % (status, corpo[:200]))

            # No mes em que as duas venderam, a planilha so traz a propria venda.
            status, corpo = _baixa(token, relatorios + "export-excel" + periodo(3))
            if R.exige(status == 200, "planilha de marco recusada na empresa %s" % lado, "HTTP %s: %r" % (status, corpo[:200])):
                textos, linhas = _conteudo_do_excel(corpo)
                R.exige(dela["nome"] in textos, "planilha da empresa %s sem a propria venda" % lado)
                R.exige(alheia["nome"] not in textos, "planilha da empresa %s com a venda da outra" % lado)
                R.exige(linhas == 2, "planilha da empresa %s com vendas a mais" % lado, "%d linhas com o cabecalho" % linhas)

            status, painel = http("GET", relatorios + "dashboard" + periodo(3), token=token)
            if not R.exige(status == 200 and isinstance(painel, dict), "dashboard recusado na empresa %s" % lado,
                           "HTTP %s: %s" % (status, _mensagem(painel))):
                continue
            R.exige((painel["revenue"], painel["units"], painel["salesCount"]) == (dela["total"], dela["unidades"], 1),
                    "dashboard da empresa %s soma vendas da outra" % lado,
                    "faturamento %s, unidades %s, vendas %s" % (painel["revenue"], painel["units"], painel["salesCount"]))
            R.exige([i["product"] for i in painel["topProductsByUnits"]] == [dela["nome"]],
                    "mais vendidos da empresa %s com produto da outra" % lado, "%s" % painel["topProductsByUnits"])
            meses = {m["month"]: m["revenue"] for m in painel["monthlySales"] if m["revenue"]}
            R.exige(meses == {dela["mes"]: dela["total"], 3: dela["total"]},
                    "vendas do ano da empresa %s com as da outra" % lado, "%s" % meses)
            R.exige(alheia["nome"] not in _mensagem(painel), "dashboard da empresa %s cita a outra" % lado)
            if lado == "outra":
                # A empresa nova so tem o que o caso criou, entao o estoque dela e conhecido por inteiro.
                R.exige([i["shelf"] for i in painel["shelfOccupancy"]] == [dela["nome"]],
                        "ocupacao da outra empresa com prateleira alheia", "%s" % painel["shelfOccupancy"])
                R.exige([i["product"] for i in painel["coverage"]] == [dela["nome"]],
                        "cobertura da outra empresa com produto alheio", "%s" % painel["coverage"])
                R.exige((painel["productsWithoutCost"], painel["stockValue"], painel["idleCapital"]) == (1, 0, []),
                        "valor do estoque da outra empresa com produto alheio", _mensagem(painel)[:300])

            # A pergunta vazia e recusada antes de chegar ao provedor da IA: o 400, e nao 401, mostra
            # que o token passou pelo gateway, sem gastar a cota a cada execucao do roteiro.
            status, corpo = http("POST", pergunta, {"aiQuestion": " "}, token)
            R.exige(status == 400, "o token da empresa %s nao chegou a AIAPI" % lado, "HTTP %s: %s" % (status, _mensagem(corpo)))

        for metodo, caminho in [("GET", relatorios + r) for r in ("export-excel", "export-pdf", "dashboard")] + [("POST", pergunta)]:
            status, _ = http(metodo, caminho, {"aiQuestion": " "} if metodo == "POST" else None)
            R.exige(status == 401, "%s respondeu sem token" % caminho, "HTTP %s" % status)
        R.nota("empresa %d: %s por mes; padrao: %s" % (empresa, da_outra["total"], padrao["total"]))
    finally:
        _fecha_outra_empresa(ctx)


def _rotas_por_id(nome, alheio):
    """As rotas que levam o id no caminho e que o CT-61 nao cobre: abrir, editar, excluir e devolver."""
    agora = datetime.now().isoformat()
    produto, prateleira = "/api/storage/products/v1/%(produto)d" % alheio, "/api/storage/shelf/v1/%(prateleira)d" % alheio
    entrada = "/api/storage/shelf/v1/allocation/%(entrada)d" % alheio
    colaborador, venda = "/api/storage/employees/v1/%(colaborador)d" % alheio, "/api/storage/sales/v1/%(venda)d" % alheio
    return [
        ("abrir produto", "GET", produto, None),
        ("abrir prateleira", "GET", prateleira, None),
        ("abrir entrada", "GET", entrada, None),
        ("abrir colaborador", "GET", colaborador, None),
        ("abrir venda", "GET", venda, None),
        ("editar venda", "PUT", venda, {"idEnter": alheio["entrada"], "productId": alheio["produto"], "qntd": 1}),
        ("devolver venda", "POST", venda + "/return", {"quantity": 1}),
        ("cancelar venda", "DELETE", venda, None),
        ("editar prateleira", "PUT", prateleira, {"name": nome + " Alheia", "dataRegister": agora, "volume": 20}),
        ("excluir prateleira", "DELETE", prateleira, None),
        ("editar colaborador", "PUT", colaborador,
         {"name": nome + " Alheio", "rg": "CT64X" + EXECUCAO, "cpf": EXECUCAO + "9", "dateRegister": agora}),
        ("excluir colaborador", "DELETE", colaborador, None),
    ]


@caso("CT-64", "Duas empresas operam lado a lado sem uma ver nem mexer na outra")
def ct64(ctx):
    nome = "%s %s CT64" % (PREFIXO, EXECUCAO)
    painel, planilha = "/api/storage/reports/v1/dashboard", "/api/storage/reports/v1/export-excel"
    try:
        empresa, outra = _abre_outra_empresa(ctx, "CT64", _CNPJ_CT64)

        def monta(lado, sufixo, colaborador, vezes, preco):
            # Quantidades e precos diferentes em cada empresa, para uma troca entre elas aparecer.
            return {"lado": lado, "quem": "a empresa %s" % sufixo, "nome": "%s %s" % (nome, sufixo), "sufixo": sufixo,
                    "colaborador": colaborador, "preco": preco, "prateleira": _cria_prateleira(lado, "CT64 " + sufixo, 10),
                    "entra": 10 * vezes, "aloca": 6 * vezes, "vende": 4 * vezes, "devolve": vezes, "nota": 5 * vezes}

        # O colaborador da padrao tambem e descartavel: se a trava regredir, a outra exclui este, e nao o do seed.
        padrao = monta(ctx, "Padrao", _cadastra_colaborador(ctx, nome, "CT64", "3"), 1, 10.0)
        da_outra = monta(outra, "Outra", outra.funcionario, 2, 7.0)
        lados = ((padrao, da_outra), (da_outra, padrao))

        def le_painel(dela):
            status, corpo = dela["lado"].api("GET", painel)
            if status != 200 or not isinstance(corpo, dict):
                raise Erro("dashboard recusado para %s (HTTP %s): %s" % (dela["quem"], status, _mensagem(corpo)))
            return corpo

        antes_do_caso = {dela["sufixo"]: le_painel(dela) for dela, _ in lados}

        def confere_passo(dela, antes, movs, linhas):
            # Sem filtrar por produto: o que uma empresa faz so pode gerar lancamento no produto dela.
            R.exige({m["produto"] for m in movs} == {dela["produto"]},
                    "a operacao de %s movimentou outro produto" % dela["quem"], "%s" % movs)
            confere_linhas(movs, linhas)
            confere_carimbo(movs)
            confere_autor(dela["lado"], movs)
            confere_invariante(dela["produto"], antes, {}, movs)

        for dela, _ in lados:
            marca = ultimo_movimento()
            dela["produto"] = dela["lado"].cria_produto(dela["entra"], "CT64 " + dela["sufixo"])
            confere_passo(dela, {}, movimentos_depois(marca), [(None, ENTRADA, dela["entra"])])

        def passo(descricao, faz, linhas):
            # Cada passo corre nas duas empresas antes do seguinte, para as operacoes se intercalarem.
            for dela, alheia in lados:
                antes, antes_alheia, marca = saldos(dela["produto"]), saldos(alheia["produto"]), ultimo_movimento()
                status = faz(dela)
                if status != 200:
                    raise Erro("%s recusada para %s (HTTP %s)" % (descricao, dela["quem"], status))
                confere_passo(dela, antes, movimentos_depois(marca), linhas(dela))
                R.exige(saldos(alheia["produto"]) == antes_alheia,
                        "%s de %s mudou o saldo da outra" % (descricao, dela["quem"]))

        passo("alocacao", lambda d: _aloca(d["lado"], d["produto"], d["prateleira"], d["aloca"], d["preco"]),
              lambda d: [(None, ALOCACAO, -d["aloca"]), (d["prateleira"], ALOCACAO, d["aloca"])])
        for dela, _ in lados:
            dela["entrada"] = entrada_de(dela["produto"], dela["prateleira"])["id"]
        passo("venda", lambda d: _vende(d["lado"], d["produto"], d["entrada"], d["vende"]),
              lambda d: [(d["prateleira"], VENDA, -d["vende"])])
        for dela, _ in lados:
            dela["venda"] = int(sql("SELECT MAX(SalId) FROM dbo.Sale WHERE SalEntId=%d" % dela["entrada"])[0][0])
        passo("devolucao", lambda d: _devolve(d["lado"], d["venda"], d["devolve"])[0],
              lambda d: [(None, DEVOLUCAO, d["devolve"])])
        passo("nota", lambda d: _importa(d["lado"], _nota([(None, "Item CT64", "UN", d["nota"], 50.0)])[0],
                                         [_item_existente(1, d["produto"], 1, d["nota"])])[0],
              lambda d: [(None, ENTRADA, d["nota"])])

        for dela, alheia in lados:
            lado, quem = dela["lado"], dela["quem"]
            so_dela = dela is da_outra  # a empresa nova so tem o que o caso criou

            # Saldo: o proprio confere com as operacoes, e o da outra nao aparece.
            deposito = dela["entra"] - dela["aloca"] + dela["devolve"] + dela["nota"]
            na_prateleira = dela["aloca"] - dela["vende"]
            status, vo = lado.api("GET", "/api/storage/products/v1/%d" % dela["produto"])
            R.exige(status == 200 and _saldos_na_api(vo) == (deposito, na_prateleira, deposito + na_prateleira),
                    "saldo de %s diferente do que ela movimentou" % quem, "HTTP %s: %s" % (status, _mensagem(vo)[:200]))
            for recurso, chave in (("/api/storage/products/v1", "produto"), ("/api/storage/shelf/v1/allocation", "entrada"),
                                   ("/api/storage/sales/v1", "venda")):
                vistos = _ids(lado.token, recurso)
                R.exige(dela[chave] in vistos and alheia[chave] not in vistos,
                        "lista de %s de %s sem o proprio ou com o da outra" % (chave, quem))
                R.exige(not so_dela or vistos == {dela[chave]}, "lista de %s de %s com itens a mais" % (chave, quem),
                        "%s" % sorted(vistos))

            # Venda: liquida da devolucao, e sozinha na pagina de uma busca que casaria com as das duas.
            liquido, total = dela["vende"] - dela["devolve"], (dela["vende"] - dela["devolve"]) * dela["preco"]
            status, pagina, quantas = _pagina_da_listagem(
                lado, "page=1&pageSize=100&search=" + urllib.parse.quote("%s CT64" % EXECUCAO))
            R.exige(status == 200 and [(v["id"], v["netQntd"], v["saleTotal"]) for v in pagina] == [(dela["venda"], liquido, total)]
                    and quantas == "1", "busca de vendas de %s nao trouxe so a propria" % quem,
                    "HTTP %s, total %s: %s" % (status, quantas, _mensagem(pagina)[:300]))

            # Relatorio: o mes cresceu exatamente o que a propria empresa vendeu.
            agora, antes = le_painel(dela), antes_do_caso[dela["sufixo"]]
            cresceu = tuple(round(agora[c] - antes[c], 2) for c in ("revenue", "units", "salesCount"))
            R.exige(cresceu == (total, liquido, 1), "dashboard de %s nao cresceu so com a venda dela" % quem,
                    "faturamento, unidades e vendas: esperado %s, veio %s" % ((total, liquido, 1), cresceu))
            R.exige(not so_dela or agora["revenue"] == total, "dashboard de %s com faturamento alheio" % quem,
                    "%s" % agora["revenue"])
            R.exige(alheia["nome"] not in _mensagem(agora), "dashboard de %s cita a outra" % quem)
            status, corpo = _baixa(lado.token, planilha)
            if R.exige(status == 200, "planilha recusada para %s" % quem, "HTTP %s: %r" % (status, corpo[:200])):
                textos, linhas = _conteudo_do_excel(corpo)
                R.exige(dela["nome"] in textos and alheia["nome"] not in textos,
                        "planilha de %s sem a propria venda ou com a da outra" % quem)
                R.exige(not so_dela or linhas == 2, "planilha de %s com vendas a mais" % quem, "%d linhas" % linhas)

        # Por id, o que e da outra nao existe, nem para ler nem para mudar.
        tabelas = ("ProductStockMovement", "Product", "Enter", "Sale", "Shelf", "Employee", "Invoice")
        antes = {t: _retrato(t) for t in tabelas}
        tentativas = 0
        for dela, alheia in lados:
            ids = {c: alheia[c] for c in ("produto", "prateleira", "colaborador", "entrada", "venda")}
            tentativas += _exige_como_inexistente(dela["lado"], dela["quem"], ids, lambda i: _rotas_por_id(nome, i))
        for tabela, retrato in antes.items():
            R.exige(_retrato(tabela) == retrato, "as tentativas recusadas mudaram a tabela %s" % tabela,
                    "antes %s, depois %s" % (retrato, _retrato(tabela)))
        R.nota("empresas 1 e %d: entrada, alocacao, venda, devolucao e nota nas duas; %d tentativas por id recusadas"
               % (empresa, tentativas))
    finally:
        _fecha_outra_empresa(ctx)


@caso("CT-65", "Desativar a empresa derruba as sessoes dela na hora")
def ct65(ctx):
    username = _PREFIXO_USUARIO_EMPRESA + "CT65_" + EXECUCAO

    def entra(senha=_SENHA_EMPRESA):
        return http("POST", "/api/auth/v1/signin", {"userName": username, "password": senha})

    def renova(sessao):
        return http("POST", "/api/auth/v1/refresh",
                    {"accessToken": sessao["accessToken"], "refreshToken": sessao["refreshToken"]})[0]

    def muda_situacao(ativa):
        status, corpo = http("PATCH", "/api/companies/v1/%d/active" % empresa, {"active": ativa}, geral)
        R.exige(status == 200 and corpo["active"] == ativa, "a situacao da empresa nao mudou",
                "HTTP %s: %s" % (status, _mensagem(corpo)))

    try:
        geral = entrar(USUARIO_GERAL, SENHA_GERAL)
        empresa, _ = _abre_outra_empresa(ctx, "CT65", _CNPJ_CT65)
        status, sessao = entra()
        if status != 200:
            raise Erro("usuario de teste nao entrou (HTTP %s): %s" % (status, _mensagem(sessao)))
        token = sessao["accessToken"]
        R.exige(_acessos(token) == (200, 200), "token da empresa ativa foi recusado",
                "my-account e shelf: %s" % (_acessos(token),))

        muda_situacao(False)
        R.exige(_acessos(token) == (401, 401), "token da empresa desativada ainda foi aceito",
                "my-account e shelf: %s" % (_acessos(token),))
        R.exige(renova(sessao) == 401, "refresh da empresa desativada nao respondeu 401")
        status, corpo = entra()
        R.exige(status == 400 and _mensagem(corpo) == "Empresa inativa.",
                "login da empresa desativada nao avisou", "HTTP %s: %s" % (status, _mensagem(corpo)))
        status, corpo = entra("senha-errada")
        R.exige(status == 401 and "inativa" not in _mensagem(corpo),
                "login com a senha errada revelou a empresa desativada", "HTTP %s: %s" % (status, _mensagem(corpo)))
        R.exige(_acessos(ctx.token) == (200, 200), "a empresa padrao caiu junto com a desativada",
                "my-account e shelf: %s" % (_acessos(ctx.token),))

        muda_situacao(True)
        status, sessao = entra()
        if R.exige(status == 200, "empresa reativada nao entrou (HTTP %s)" % status, _mensagem(sessao)):
            R.exige(_acessos(sessao["accessToken"]) == (200, 200), "token da empresa reativada foi recusado")
        R.nota("empresa %d: desativada e reativada, conferido na AuthenticationAPI e na API core" % empresa)
    finally:
        _fecha_outra_empresa(ctx)


@caso("CT-66", "O administrador geral cadastra a empresa com administrador e colaborador proprios")
def ct66(ctx):
    rota = "/api/companies/v1"
    nome = "%s %s CT66" % (PREFIXO, EXECUCAO)
    username = _PREFIXO_USUARIO_EMPRESA + "CT66_" + EXECUCAO
    tabelas = ("Company", "[User]", "Employee")

    def corpo_de(cnpj=_CNPJ_CT66, usuario=username, senha=_SENHA_EMPRESA):
        return {"name": nome, "cnpj": cnpj,
                "admin": {"username": usuario, "fullName": nome, "password": senha, "email": _email_de(usuario)}}

    try:
        _desfaz_empresas_de_teste(ctx.usuario)
        geral = entrar(USUARIO_GERAL, SENHA_GERAL)

        # Tudo ou nada: nenhuma recusa deixa empresa, usuario ou colaborador pela metade.
        antes = {t: _retrato(t) for t in tabelas}
        do_seed = sql("SELECT ComCnpj FROM dbo.Company WHERE ComId = 1")[0][0]
        for motivo, corpo, mensagem in (
                ("CNPJ invalido", corpo_de(cnpj="11444777000162"), "CNPJ inválido."),
                ("CNPJ repetido", corpo_de(cnpj=do_seed), "Já existe uma empresa com esse CNPJ."),
                ("usuario repetido", corpo_de(usuario=USUARIO), "Já existe um usuário com esse nome."),
                ("senha fraca", corpo_de(senha="fraca"), "A senha precisa ter ao menos 8 caracteres")):
            status, resposta = http("POST", rota, corpo, geral)
            R.exige(status == 400 and mensagem in _mensagem(resposta), "cadastro com %s nao foi recusado" % motivo,
                    "HTTP %s: %s" % (status, _mensagem(resposta)))
        status, _ = ctx.api("POST", rota, corpo_de())
        R.exige(status == 403, "administrador de empresa cadastrou empresa (HTTP %s)" % status)
        for tabela, retrato in antes.items():
            R.exige(_retrato(tabela) == retrato, "as recusas mudaram a tabela %s" % tabela)

        status, empresa = http("POST", rota, corpo_de(), geral)
        if not R.exige(status == 200 and isinstance(empresa, dict), "cadastro valido recusado",
                       "HTTP %s: %s" % (status, _mensagem(empresa))):
            return
        usuarios = sql("SELECT UseUsername, UseType FROM dbo.[User] WHERE UseComId = %d" % empresa["id"])
        R.exige([tuple(str(v) for v in u) for u in usuarios] == [(username, "1")],
                "a empresa nao nasceu so com o administrador dela", str(usuarios))

        # O administrador novo entra e so ve o que e da empresa dele.
        _confirma_email(username)
        token = entrar(username, _SENHA_EMPRESA)
        _, colaboradores = http("GET", "/api/storage/employees/v1", token=token)
        R.exige([c["name"] for c in colaboradores] == [COLABORADOR_PADRAO],
                "a empresa nao nasceu so com o colaborador padrao", _mensagem(colaboradores))
        R.exige(_ids(token, "/api/storage/products/v1") == set(), "empresa nova enxerga produtos")

        status, editada = http("PUT", "%s/%d" % (rota, empresa["id"]),
                               {"name": nome + " Renomeada", "cnpj": _CNPJ_CT66}, geral)
        R.exige(status == 200 and editada["name"] == nome + " Renomeada", "edicao com o proprio CNPJ recusada",
                "HTTP %s: %s" % (status, _mensagem(editada)))
        R.exige({1, empresa["id"]} <= _ids(geral, rota), "a lista nao traz as duas empresas")

        status, corpo = http("PATCH", rota + "/1/active", {"active": False}, geral)
        R.exige(status == 400 and "não pode ser desativada" in _mensagem(corpo),
                "a empresa do administrador geral foi desativada", "HTTP %s: %s" % (status, _mensagem(corpo)))
        R.exige(_acessos(ctx.token) == (200, 200), "a empresa padrao perdeu o acesso")
        R.nota("empresa %d cadastrada pelo gateway; 5 cadastros recusados sem gravar nada" % empresa["id"])
    finally:
        # Antes de tudo, para uma regressao na trava nao deixar o banco sem ninguem que entre.
        sql("UPDATE dbo.Company SET ComActive = 1 WHERE ComId = 1")
        _fecha_outra_empresa(ctx)


def _rotas_de_usuario(nome, alheio):
    usuario = "/api/auth/v1/%(usuario)d" % alheio
    return [
        ("abrir usuario", "GET", usuario, None),
        ("editar usuario", "POST", "/api/auth/v1/update-credentials/%(usuario)d" % alheio,
         {"fullName": nome + " Alheio", "type": 1}),
        ("trocar a senha do usuario", "PUT", usuario + "/password", {"newPassword": "Alheia@123"}),
        ("desativar usuario", "PATCH", usuario + "/active", {"active": False}),
    ]


@caso("CT-67", "Administrador nao lista, edita, desativa nem exclui usuario de outra empresa")
def ct67(ctx):
    nome = "%s %s CT67" % (PREFIXO, EXECUCAO)
    try:
        empresa, outra = _abre_outra_empresa(ctx, "CT67", _CNPJ_CT67)

        # Alvos descartaveis, um em cada empresa: se a separacao regredir, e um deles que o
        # administrador da outra edita, desativa ou apaga.
        alvos = {}
        for lado, sufixo in ((ctx, "A"), (outra, "B")):
            username = "%sCT67%s_%s" % (_PREFIXO_USUARIO_EMPRESA, sufixo, EXECUCAO)
            status, corpo = lado.api("POST", "/api/auth/v1/create", {
                "username": username, "password": _SENHA_EMPRESA, "email": _email_de(username), "fullname": nome, "type": 0})
            if status != 200:
                raise Erro("usuario de teste %s nao cadastrado (HTTP %s): %s" % (sufixo, status, _mensagem(corpo)))
            alvos[sufixo] = id_do_usuario(username)
        if _empresa_gravada("[User]", "UseComId", "id", alvos["B"]) != empresa:
            raise Erro("pre-condicao falhou: o usuario cadastrado pela outra empresa nao ficou nela")

        # O caminho feliz: cada administrador lista e edita o usuario da propria empresa.
        for lado, sufixo in ((ctx, "A"), (outra, "B")):
            R.exige(alvos[sufixo] in _ids(lado.token, "/api/auth/v1"),
                    "o administrador nao ve o usuario %s da propria empresa" % sufixo)
            status, corpo = lado.api("POST", "/api/auth/v1/update-credentials/%d" % alvos[sufixo],
                                     {"fullName": nome + " " + sufixo, "type": 0})
            R.exige(status == 200, "o administrador nao edita o usuario %s da propria empresa" % sufixo,
                    "HTTP %s: %s" % (status, _mensagem(corpo)))

        antes = _retrato("[User]")
        tentativas = 0
        for lado, quem, alheio in ((ctx, "a empresa padrao", alvos["B"]), (outra, "a outra empresa", alvos["A"])):
            R.exige(alheio not in _ids(lado.token, "/api/auth/v1"),
                    "%s ve o usuario %d da outra na lista" % (quem, alheio))
            tentativas += _exige_como_inexistente(lado, quem, {"usuario": alheio},
                                                  lambda i: _rotas_de_usuario(nome, i))

            # Excluir um id que nao existe nao e recusado: o da outra empresa responde igual e fica no banco.
            status, resposta = lado.api("DELETE", "/api/auth/v1/%d" % alheio)
            status_nada, resposta_nada = lado.api("DELETE", "/api/auth/v1/%d" % _ID_INEXISTENTE)
            R.exige((status, _mensagem(resposta)) == (status_nada, _mensagem(resposta_nada)),
                    "%s distingue o usuario da outra de um inexistente ao excluir" % quem,
                    "HTTP %s: %s | HTTP %s: %s" % (status, _mensagem(resposta)[:200],
                                                   status_nada, _mensagem(resposta_nada)[:200]))
            R.exige(_empresa_gravada("[User]", "UseComId", "id", alheio) is not None,
                    "%s excluiu o usuario %d da outra" % (quem, alheio))
            tentativas += 1
        R.exige(_retrato("[User]") == antes, "as tentativas sobre usuarios da outra empresa mudaram a tabela [User]",
                "antes %s, depois %s" % (antes, _retrato("[User]")))
        R.nota("empresas 1 e %d: usuarios %d e %d; %d tentativas por id tratadas como inexistentes"
               % (empresa, alvos["A"], alvos["B"], tentativas))
    finally:
        _fecha_outra_empresa(ctx)


_PREFIXO_USUARIO_EMAIL = "zz_ensaio_email_"
_SENHA_EMAIL = "Ensaio@123"
_LINK_INVALIDO = "Link inválido ou vencido."


def _apaga_usuarios_de_email():
    """Os links saem junto, pela FK do UserToken; eles nunca movimentam estoque."""
    sql("DELETE FROM dbo.[User] WHERE UseUsername LIKE '%s%%'" % _PREFIXO_USUARIO_EMAIL)


def _cadastra_usuario_de_email(ctx, codigo):
    username = "%s%s_%s" % (_PREFIXO_USUARIO_EMAIL, codigo, EXECUCAO)
    status, corpo = ctx.api("POST", "/api/auth/v1/create", {
        "username": username, "password": _SENHA_EMAIL, "email": _email_de(username),
        "fullname": "%s %s %s" % (PREFIXO, EXECUCAO, codigo), "type": 0})
    if status != 200:
        raise Erro("administrador nao cadastrou o usuario de teste (HTTP %s): %s" % (status, _mensagem(corpo)))
    return username


def _entra_com_senha(username, senha):
    return http("POST", "/api/auth/v1/signin", {"userName": username, "password": senha})


def _renova(sessao):
    return http("POST", "/api/auth/v1/refresh",
                {"accessToken": sessao["accessToken"], "refreshToken": sessao["refreshToken"]})


def _anonimo(rota, corpo):
    """Os endpoints anonimos aceitam cinco tentativas por minuto por IP, somadas (D-39). O 429 sai
    antes de a API tratar o pedido, entao esperar a janela virar e repetir nao gasta o link."""
    limite = time.time() + 70
    while True:
        status, resposta = http("POST", "/api/auth/v1/" + rota, corpo)
        if status != 429 or time.time() > limite:
            return status, resposta
        time.sleep(5)


def _mailpit(caminho):
    try:
        with urllib.request.urlopen(MAILPIT + caminho, timeout=15) as r:
            return json.loads(r.read().decode("utf-8"))
    except urllib.error.URLError as e:
        raise Erro("Mailpit inacessivel em %s: %s" % (MAILPIT, e))


def _espera_email(endereco, assunto):
    """O envio passa pela fila, entao o e-mail chega depois da resposta da API."""
    busca = "/api/v1/search?query=" + urllib.parse.quote('to:"%s"' % endereco)
    limite = time.time() + 30
    while time.time() < limite:
        for resumo in _mailpit(busca)["messages"]:
            if resumo["Subject"] == assunto:
                return _mailpit("/api/v1/message/" + resumo["ID"])
        time.sleep(1)
    raise Erro("e-mail %r para %s nao chegou ao Mailpit em 30 s; com EMAIL_PROVEDOR no .env ele vai "
               "para o SMTP real" % (assunto, endereco))


def _administradores_que_recebem(empresa):
    return sorted(l[0] for l in sql(
        "SELECT UseEmail FROM dbo.[User] WHERE UseComId = %d AND UseType = 1 AND UseActive = 1 "
        "AND UseEmailConfirmed = 1 AND UseEmail <> ''" % empresa))


def _avisos_do_produto(nome):
    """(assunto, destinatarios) de cada e-mail que cita o produto, para quem quer que tenha ido."""
    busca = "/api/v1/search?query=" + urllib.parse.quote('"%s"' % nome)
    return sorted((m["Subject"], sorted(d["Address"] for d in m["To"])) for m in _mailpit(busca)["messages"])


def _confere_avisos(pid, empresa):
    """O aviso de produto novo e o de estoque baixo do produto, um de cada, e so para os
    administradores da empresa dele."""
    nome = sql("SELECT ProName FROM dbo.Product WHERE ProId = %d" % pid)[0][0]
    quem = _administradores_que_recebem(empresa)
    esperados = sorted([("Novo Produto Cadastrado", quem), ("Estoque abaixo do mínimo: " + nome, quem)])
    limite = time.time() + 30
    avisos = _avisos_do_produto(nome)
    while len(avisos) < len(esperados) and time.time() < limite:
        time.sleep(1)
        avisos = _avisos_do_produto(nome)
    R.exige(avisos == esperados, "avisos do produto %d nao foram so para os administradores da empresa %d" % (pid, empresa),
            "esperado %s, no Mailpit %s; com EMAIL_PROVEDOR no .env eles vao para o SMTP real" % (esperados, avisos))


def _token_do_link(email, pagina):
    """O token como a tela o recebe: pela query string do link que esta no e-mail."""
    achado = re.search(r"https?://\S+/%s\?token=([\w%%-]+)" % re.escape(pagina), email["Text"])
    if not achado:
        raise Erro("o e-mail %r nao traz o link de %s" % (email["Subject"], pagina))
    return urllib.parse.unquote(achado.group(1))


@caso("CT-68", "Cadastro envia o link de confirmacao, e o usuario so entra depois de abri-lo")
def ct68(ctx):
    _apaga_usuarios_de_email()
    try:
        username = _cadastra_usuario_de_email(ctx, "CT68")
        status, corpo = _entra_com_senha(username, _SENHA_EMAIL)
        R.exige(status == 400 and _mensagem(corpo) == "E-mail não confirmado.",
                "login com o e-mail pendente nao foi recusado", "HTTP %s" % status)

        email = _espera_email(_email_de(username), "Confirme o seu e-mail")
        token = _token_do_link(email, "user/confirm-email")
        status, corpo = _anonimo("confirm-email", {"token": token})
        R.exige(status == 204, "confirmacao pelo link respondeu HTTP %s" % status, _mensagem(corpo))

        status, sessao = _entra_com_senha(username, _SENHA_EMAIL)
        if R.exige(status == 200, "usuario confirmado nao entrou (HTTP %s)" % status):
            R.exige(_acessos(sessao["accessToken"]) == (200, 200), "token do usuario confirmado foi recusado")

        status, corpo = _anonimo("confirm-email", {"token": token})
        R.exige(status == 400 and _mensagem(corpo) == _LINK_INVALIDO, "o link de confirmacao valeu duas vezes",
                "HTTP %s: %s" % (status, _mensagem(corpo)))
        R.nota("cadastro, e-mail no Mailpit, confirmacao pelo link e login")
    finally:
        _apaga_usuarios_de_email()


@caso("CT-69", "Esqueci a senha troca a senha pelo link e derruba a sessao aberta")
def ct69(ctx):
    senha_nova = "Trocada@456"
    _apaga_usuarios_de_email()
    try:
        username = _cadastra_usuario_de_email(ctx, "CT69")
        _confirma_email(username)
        status, sessao = _entra_com_senha(username, _SENHA_EMAIL)
        if status != 200:
            raise Erro("usuario de teste nao entrou (HTTP %s)" % status)
        # Renovada antes da troca: prova que o refresh valia, e o 401 de depois vem da redefinicao.
        status, sessao = _renova(sessao)
        if status != 200:
            raise Erro("a sessao nao renovou antes da troca de senha (HTTP %s)" % status)
        R.exige(_acessos(sessao["accessToken"]) == (200, 200), "token da sessao aberta foi recusado")

        status, corpo = _anonimo("forgot-password", {"login": username})
        R.exige(status == 204, "forgot-password respondeu HTTP %s" % status, _mensagem(corpo))
        email = _espera_email(_email_de(username), "Redefinição de senha")
        token = _token_do_link(email, "user/reset-password")
        status, corpo = _anonimo("reset-password", {"token": token, "newPassword": senha_nova})
        if not R.exige(status == 204, "reset-password respondeu HTTP %s" % status, _mensagem(corpo)):
            return

        R.exige(_renova(sessao)[0] == 401, "refresh de antes da troca de senha foi aceito")
        R.exige(_acessos(sessao["accessToken"]) == (401, 401), "token de antes da troca de senha ainda foi aceito")
        R.exige(_entra_com_senha(username, _SENHA_EMAIL)[0] == 401, "a senha antiga ainda entra")
        status, sessao = _entra_com_senha(username, senha_nova)
        if R.exige(status == 200, "a senha nova nao entrou (HTTP %s)" % status):
            R.exige(_acessos(sessao["accessToken"]) == (200, 200), "token da senha nova foi recusado")

        status, corpo = _anonimo("reset-password", {"token": token, "newPassword": "Outra@789"})
        R.exige(status == 400 and _mensagem(corpo) == _LINK_INVALIDO, "o link de redefinicao valeu duas vezes",
                "HTTP %s: %s" % (status, _mensagem(corpo)))
        _espera_email(_email_de(username), "Sua senha foi alterada")
        R.nota("link do Mailpit, senha nova, sessao antiga derrubada e aviso de senha alterada")
    finally:
        _apaga_usuarios_de_email()


@caso("CT-70", "O aviso de uma empresa so chega aos administradores dela")
def ct70(ctx):
    try:
        empresa, outra = _abre_outra_empresa(ctx, "CT70", _CNPJ_CT70)
        padrao = _empresa_gravada("[User]", "UseComId", "id", ctx.usuario)
        da_padrao, da_outra = _administradores_que_recebem(padrao), _administradores_que_recebem(empresa)
        if not da_padrao or not da_outra or set(da_padrao) & set(da_outra):
            raise Erro("pre-condicao falhou: administradores %s e %s" % (da_padrao, da_outra))

        produtos = []
        for lado, sufixo, dona in ((ctx, "Padrao", padrao), (outra, "Outra", empresa)):
            pid = lado.cria_produto(10, "CT70 " + sufixo, minimo=6)
            prateleira = _cria_prateleira(lado, "CT70 " + sufixo, 10)
            if _aloca(lado, pid, prateleira, 8, 5.0) != 200:
                raise Erro("alocacao recusada para a empresa %d" % dona)
            R.exige(_vende(lado, pid, entrada_de(pid, prateleira)["id"], 5) == 200,
                    "venda que cruza o minimo recusada na empresa %d" % dona)
            produtos.append((pid, dona))

        # So depois de as duas moverem o estoque, para um aviso trocado ja ter chegado.
        for pid, dona in produtos:
            _confere_avisos(pid, dona)
        R.nota("empresas %d e %d: produto novo e estoque baixo, cada um so para os administradores da propria"
               % (padrao, empresa))
    finally:
        _fecha_outra_empresa(ctx)


@caso("CT-71", "O administrador geral gerencia os administradores das empresas sem ver os dados delas")
def ct71(ctx):
    nome = "%s %s CT71" % (PREFIXO, EXECUCAO)
    empresas = "/api/companies/v1"

    def corpo_de(username):
        return {"username": username, "fullName": nome, "password": _SENHA_EMPRESA, "email": _email_de(username)}

    try:
        empresa, outra = _abre_outra_empresa(ctx, "CT71", _CNPJ_CT71)
        admins = "%s/%d/admins" % (empresas, empresa)
        geral = copy.copy(ctx)
        geral.token = entrar(USUARIO_GERAL, SENHA_GERAL)

        # Um de cada dado da outra empresa, montado pelo administrador dela.
        alheio = {"produto": outra.cria_produto(5, "CT71"), "prateleira": _cria_prateleira(outra, "CT71", 10),
                  "colaborador": outra.funcionario}
        if _aloca(outra, alheio["produto"], alheio["prateleira"], 3, 9.0) != 200:
            raise Erro("pre-condicao falhou: alocacao recusada")
        alheio["entrada"] = entrada_de(alheio["produto"], alheio["prateleira"])["id"]
        if _vende(outra, alheio["produto"], alheio["entrada"], 1) != 200:
            raise Erro("pre-condicao falhou: venda recusada")
        alheio["venda"] = int(sql("SELECT MAX(SalId) FROM dbo.Sale WHERE SalEntId=%d" % alheio["entrada"])[0][0])
        comum = _PREFIXO_USUARIO_EMPRESA + "CT71C_" + EXECUCAO
        status, corpo = outra.api("POST", "/api/auth/v1/create", {
            "username": comum, "password": _SENHA_EMPRESA, "email": _email_de(comum), "fullname": nome, "type": 0})
        if status != 200:
            raise Erro("usuario comum nao cadastrado (HTTP %s): %s" % (status, _mensagem(corpo)))
        id_comum = id_do_usuario(comum)

        # As rotas do geral sao fechadas ate para o administrador da propria empresa pedida.
        segundo = _PREFIXO_USUARIO_EMPRESA + "CT71B_" + EXECUCAO
        antes = {t: _retrato(t) for t in ("Company", "[User]")}
        do_geral = [
            ("GET", empresas, None), ("GET", "%s/%d" % (empresas, empresa), None),
            ("POST", empresas, {"name": nome, "cnpj": _CNPJ_CT66, "admin": corpo_de(segundo)}),
            ("PUT", "%s/%d" % (empresas, empresa), {"name": nome + " Alheia", "cnpj": _CNPJ_CT71}),
            ("PATCH", "%s/%d/active" % (empresas, empresa), {"active": False}),
            ("GET", admins, None), ("POST", admins, corpo_de(segundo))]
        for lado, quem in ((ctx, "administrador da empresa padrao"), (outra, "administrador da outra empresa")):
            for metodo, caminho, corpo in do_geral:
                status, _ = lado.api(metodo, caminho, corpo)
                R.exige(status == 403, "%s nao recebeu 403 em %s %s" % (quem, metodo, caminho), "HTTP %s" % status)
        for tabela, retrato in antes.items():
            R.exige(_retrato(tabela) == retrato, "as chamadas com 403 mudaram a tabela %s" % tabela)

        # O caminho feliz: cadastra na empresa pedida, e a lista traz so os administradores dela.
        status, corpo = geral.api("POST", admins, corpo_de(segundo))
        if not R.exige(status == 200 and isinstance(corpo, dict), "cadastro de administrador recusado ao geral",
                       "HTTP %s: %s" % (status, _mensagem(corpo))):
            return
        id_segundo = corpo["id"]
        R.exige(_empresa_gravada("[User]", "UseComId", "id", id_segundo) == empresa,
                "o administrador novo nao ficou na empresa pedida")
        lista = _ids(geral.token, admins)
        R.exige(lista == {outra.usuario, id_segundo}, "a lista nao traz so os administradores da empresa",
                "esperado %s, veio %s; o usuario comum e o %d" % (sorted({outra.usuario, id_segundo}), sorted(lista), id_comum))

        # Desativar e trocar a senha derrubam a sessao dele na hora, e reativar devolve o acesso.
        _confirma_email(segundo)
        token = entrar(segundo, _SENHA_EMPRESA)
        conta = "/api/auth/v1/%d" % id_segundo
        status, corpo = geral.api("PATCH", conta + "/active", {"active": False})
        R.exige(status == 200, "o geral nao desativou o administrador", "HTTP %s: %s" % (status, _mensagem(corpo)))
        R.exige(_acessos(token) == (401, 401), "o administrador desativado continuou com a sessao")
        status, corpo = geral.api("PATCH", conta + "/active", {"active": True})
        R.exige(status == 200, "o geral nao reativou o administrador", "HTTP %s: %s" % (status, _mensagem(corpo)))
        token = entrar(segundo, _SENHA_EMPRESA)
        status, corpo = geral.api("PUT", conta + "/password", {"newPassword": "Trocada@123"})
        R.exige(status == 200, "o geral nao trocou a senha do administrador", "HTTP %s: %s" % (status, _mensagem(corpo)))
        R.exige(_acessos(token) == (401, 401), "a sessao sobreviveu a troca de senha")
        R.exige(_acessos(entrar(segundo, "Trocada@123")) == (200, 200), "a senha nova nao da acesso")

        # O que o geral nao ve: os dados da outra empresa, na lista e pelo id, e os usuarios comuns dela.
        antes = _retrato("[User]")
        for entidade, caminho in (("produto", "/api/storage/products/v1"), ("prateleira", "/api/storage/shelf/v1"),
                                  ("entrada", "/api/storage/shelf/v1/allocation"), ("venda", "/api/storage/sales/v1"),
                                  ("colaborador", "/api/storage/employees/v1")):
            R.exige(alheio[entidade] in _ids(outra.token, caminho), "a outra empresa nao ve %s dela" % entidade)
            R.exige(alheio[entidade] not in _ids(geral.token, caminho),
                    "o geral ve %s %d da outra na lista" % (entidade, alheio[entidade]))
        por_id = _exige_como_inexistente(geral, "o administrador geral", alheio,
                                         lambda i: [r for r in _rotas_por_id(nome, i) if r[1] == "GET"])
        por_id += _exige_como_inexistente(geral, "o administrador geral", {"usuario": id_comum},
                                          lambda i: [r for r in _rotas_de_usuario(nome, i) if r[1] in ("PUT", "PATCH")])
        for caminho in ("/api/auth/v1", "/api/auth/v1/%d" % id_comum):
            status, _ = geral.api("GET", caminho)
            R.exige(status == 403, "o geral le usuarios em %s" % caminho, "HTTP %s" % status)
        R.exige(_retrato("[User]") == antes, "as tentativas do geral mudaram a tabela [User]")
        R.nota("empresa %d: administradores %d e %d, usuario comum %d escondido; %d ids alheios tratados como inexistentes"
               % (empresa, outra.usuario, id_segundo, id_comum, por_id))
    finally:
        _fecha_outra_empresa(ctx)


@caso("CT-72", "Busca de produto pelo codigo de barras")
def ct72(ctx):
    def busca(lado, codigo):
        return lado.api("GET", "/api/storage/products/v1/by-code/%s" % codigo)

    def exige_nao_encontrado(lado, codigo, descricao):
        status, corpo = busca(lado, codigo)
        R.exige(status == 400 and _mensagem(corpo) == "Produto não encontrado com o código informado.",
                "%s nao foi recusado como nao encontrado" % descricao, "HTTP %s: %s" % (status, _mensagem(corpo)))

    try:
        _, outra = _abre_outra_empresa(ctx, "CT72", _CNPJ_CT72)
        codigo, desconhecido = _gtin(6), _gtin(7)
        pid = ctx.cria_produto(10, "CT72")
        if _define_codigo(ctx, pid, codigo)[0] != 200:
            raise Erro("pre-condicao falhou: codigo recusado")
        if _aloca(ctx, pid, ctx.prateleira_a, 4, 2.0) != 200:
            raise Erro("pre-condicao falhou: alocacao recusada")

        status, produto = busca(ctx, codigo)
        if R.exige(status == 200 and isinstance(produto, dict) and produto["id"] == pid,
                   "o codigo nao devolveu o produto dele", "HTTP %s: %s" % (status, _mensagem(produto))):
            R.exige(produto["codigo"] == codigo, "o produto veio com outro codigo", "%r" % produto["codigo"])
            R.exige(_saldos_na_api(produto) == (6, 4, 10), "saldos do produto buscado diferentes do banco",
                    "api (deposito, prateleiras, total) %s" % (_saldos_na_api(produto),))

        exige_nao_encontrado(ctx, desconhecido, "codigo desconhecido")
        exige_nao_encontrado(ctx, codigo[:-1], "codigo incompleto")
        # O id nao serve de codigo: a rota da busca por id nao pode responder no lugar desta.
        exige_nao_encontrado(ctx, pid, "id do produto no lugar do codigo")

        # O codigo so e unico dentro da empresa: cada uma acha o proprio produto, e nunca o da outra.
        exige_nao_encontrado(outra, codigo, "codigo do produto da outra empresa")
        alheio = outra.cria_produto(0, "CT72 outra")
        if _define_codigo(outra, alheio, codigo)[0] != 200:
            raise Erro("pre-condicao falhou: codigo recusado na outra empresa")
        for lado, esperado in ((ctx, pid), (outra, alheio)):
            status, produto = busca(lado, codigo)
            R.exige(status == 200 and produto["id"] == esperado,
                    "com o codigo nas duas empresas, veio o produto errado",
                    "esperado %d, HTTP %s: %s" % (esperado, status, _mensagem(produto)))
        R.nota("codigo %s: produto %d na padrao e %d na outra empresa" % (codigo, pid, alheio))
    finally:
        _fecha_outra_empresa(ctx)


# --------------------------------------------------------------------------- #
# conferencia final de toda a base
# --------------------------------------------------------------------------- #

def confere_base_inteira():
    R.abre("BASE", "Saldo de todo produto bate com o ledger mais o saldo de abertura")
    linhas = sql("""
        WITH Atual AS (
          SELECT p.ProId, CAST(NULL AS int) AS SheId, p.ProQntd AS Qntd FROM dbo.Product p
          UNION ALL
          SELECT e.EntProId, e.EntSheId, e.EntQntd FROM dbo.Enter e
        ),
        Ledger AS (
          SELECT PsmProId AS ProId, PsmSheId AS SheId, SUM(PsmQntd) AS Soma
          FROM dbo.ProductStockMovement GROUP BY PsmProId, PsmSheId
        )
        SELECT a.ProId, ISNULL(CAST(a.SheId AS varchar(10)),'DEP'), a.Qntd, ISNULL(g.Soma,0)
        FROM Atual a
        LEFT JOIN Ledger g ON g.ProId=a.ProId AND ISNULL(g.SheId,-1)=ISNULL(a.SheId,-1)
        ORDER BY a.ProId, ISNULL(a.SheId,0)
    """)
    negativos = sql("SELECT ProId, ProQntd FROM dbo.Product WHERE ProQntd < 0")
    R.exige(not negativos, "produto com saldo negativo no deposito",
            str(negativos))
    negativos = sql("SELECT EntId, EntQntd FROM dbo.Enter WHERE EntQntd < 0")
    R.exige(not negativos, "entrada com saldo negativo na prateleira",
            str(negativos))
    orfas = sql("""SELECT COUNT(*) FROM dbo.ProductStockMovement m
                   WHERE NOT EXISTS (SELECT 1 FROM dbo.Product p WHERE p.ProId=m.PsmProId)""")
    R.exige(int(orfas[0][0]) == 0, "movimentacao apontando para produto inexistente",
            "%s linhas" % orfas[0][0])
    vendas_orfas = sql("""SELECT COUNT(*) FROM dbo.Sale s
                          WHERE NOT EXISTS (SELECT 1 FROM dbo.Enter e WHERE e.EntId=s.SalEntId)""")
    R.exige(int(vendas_orfas[0][0]) == 0, "venda apontando para entrada inexistente",
            "%s linhas" % vendas_orfas[0][0])
    R.nota("%d combinacoes produto/local conferidas" % len(linhas))


def remove_sobras(ctx):
    """Produtos de execucoes anteriores que a limpeza nao alcancou."""
    linhas = sql("SELECT ProId FROM dbo.Product WHERE ProName LIKE '%s%%'"
                 % PREFIXO.replace("'", "''"))
    antigos = [int(l[0]) for l in linhas if l[0] not in ("NULL", "")]
    antigos = [p for p in antigos if p not in ctx.criados]
    apaga_produtos_de_teste(antigos)
    apaga_prateleiras_de_teste()
    return antigos


def confere_saude():
    R.abre("SAUDE", "Gateway e servicos respondendo")
    for nome, caminho in [("gateway", "/health")]:
        status, _ = http("GET", caminho)
        R.exige(status == 200, "%s nao respondeu 200" % nome, "HTTP %s" % status)
    status, _ = http("GET", "/api/storage/sales/v1")
    R.exige(status == 401, "rota de vendas respondeu sem token",
            "esperado 401, veio %s" % status)
    R.nota("sem token a API recusa, com token responde: autorizacao ativa")


# --------------------------------------------------------------------------- #
# principal
# --------------------------------------------------------------------------- #

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--caso", action="append",
                    help="roda apenas o(s) caso(s) informado(s), ex.: --caso CT-08")
    ap.add_argument("--manter", action="store_true",
                    help="nao remove os produtos criados pelo roteiro")
    args = ap.parse_args()

    print("SmartStorage | roteiro de ensaio do ledger")
    print("gateway: %s" % GATEWAY)
    print("inicio:  %s" % datetime.now().strftime("%Y-%m-%d %H:%M:%S"))

    try:
        confere_saude()
        token = entrar()
        ctx = Contexto(token)
        print("usuario: %s (id %s) | funcionario: %s | prateleiras de teste: %s e %s"
              % (USUARIO, ctx.usuario, ctx.funcionario, ctx.prateleira_a, ctx.prateleira_b))
        print("execucao: %s" % EXECUCAO)
        sobras = remove_sobras(ctx)
        if sobras:
            print("sobras de execucoes anteriores removidas: %s" % sobras)
    except Erro as e:
        print("\nABORTADO: %s" % e)
        return 2

    selecionados = [c for c in CASOS if not args.caso or c[0] in args.caso]
    for codigo, titulo, fn in selecionados:
        R.abre(codigo, titulo)
        try:
            fn(ctx)
        except Erro as e:
            R.erro("erro de infraestrutura: %s" % e)
        except Exception as e:
            R.erro("excecao inesperada: %s: %s" % (type(e).__name__, e))

    try:
        confere_base_inteira()
    except Erro as e:
        R.erro("conferencia final falhou: %s" % e)

    if args.manter:
        print("\n--manter: produtos de teste preservados: %s" % ctx.criados)
    else:
        try:
            removidos = ctx.limpa()
            print("\nlimpeza: %d produto(s) de teste removido(s) direto do banco" % len(removidos))
        except Erro as e:
            print("\nlimpeza falhou: %s" % e)

    falhas = R.imprime()
    print("fim:     %s" % datetime.now().strftime("%Y-%m-%d %H:%M:%S"))
    return 1 if falhas else 0


if __name__ == "__main__":
    sys.exit(main())
