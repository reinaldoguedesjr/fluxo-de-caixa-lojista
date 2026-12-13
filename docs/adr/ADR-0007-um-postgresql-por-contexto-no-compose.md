# ADR-0007: Um container PostgreSQL por contexto no Docker Compose

**Status:** Aceito. **Data:** 2026-12-13.

## Contexto

O ADR-0002 fixa dois sistemas independentes com bancos separados. Para o ambiente de avaliação, subido com `docker compose up --build --wait`, há duas formas de honrar isso: um único container PostgreSQL com dois bancos (`cashflow_management` e `cashflow_consolidation`) ou um container por contexto.

O ambiente também serve às demonstrações de falha do harness (`demo-consolidation-db-down`): parar o banco da consolidação e mostrar que a gestão continua aceitando lançamentos e que o Worker pausa e retoma sozinho.

## Decisão

Dois serviços no Compose, `postgres-management` e `postgres-consolidation`, cada um com volume, credenciais e health check próprios, e cada host conhecendo só o seu. Nenhuma porta dos bancos é publicada no host: só os hosts da aplicação e o broker expõem portas.

O mesmo desenho vale para os testes: cada teste de integração cria dois bancos, um por contexto, no container compartilhado da suíte. Lá o que importa é o isolamento lógico; no Compose, o que importa é o isolamento de processo, para que uma falha seja de um lado só.

## Alternativas

- **Um container, dois bancos.** Menos memória e um serviço a menos. Rejeitada: `docker compose stop` do banco derrubaria os dois contextos ao mesmo tempo, e a demonstração central do enunciado (gestão viva com consolidação fora) ficaria impossível de reproduzir sem ferramentas dentro do container.
- **Um banco, dois esquemas.** Viola o ADR-0002 na prática: uma única instância, um único ponto de falha e credenciais compartilhadas.
- **Banco gerenciado fora do Compose.** Fora de escopo para um ambiente que precisa subir com um comando em qualquer máquina com Docker.

## Consequências

- Seis serviços no Compose: dois PostgreSQL, RabbitMQ e os três hosts. O `--wait` só retorna com todos saudáveis.
- Mais memória em desenvolvimento (dois processos PostgreSQL), aceitável para a avaliação.
- As demonstrações `demo-consolidation-db-down` e `demo-management-down` ficam triviais: `docker compose stop <serviço>` e `start`.
