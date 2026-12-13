# ADR-0008: Dapper + Npgsql + DbUp em vez de EF Core

**Status:** Aceito. **Data:** 2026-12-12; implementado nas etapas 2 e 4.

## Contexto

O guia de direcionamento previa EF Core. As duas operações que sustentam as garantias do sistema são SQL puro e específico do PostgreSQL: o claim da Outbox com `UPDATE ... FROM (SELECT ... FOR UPDATE SKIP LOCKED) RETURNING` (ADR-0004) e o par inbox + UPSERT da consolidação, `INSERT ... ON CONFLICT DO NOTHING` seguido de `INSERT ... ON CONFLICT (entry_date) DO UPDATE SET total = total + EXCLUDED.total` (ADR-0010). Em EF Core, ambos sairiam como `ExecuteSqlRaw` dentro de um `DbContext` que, no resto, mapearia quatro tabelas simples.

## Decisão

Acesso a dados com **Dapper** sobre **Npgsql**, SQL escrito à mão em classes `*Sql` ao lado de cada repositório, e migrações em arquivos `.sql` embutidos aplicadas por **DbUp** na subida de cada host, serializadas por `pg_advisory_lock` para que réplicas simultâneas não colidam. O mecanismo de migração e o health check do PostgreSQL ficam em `CashFlow.BuildingBlocks.Persistence.Postgres` (ADR-0012); os scripts e o SQL de negócio ficam na `Infrastructure` de cada contexto.

## Alternativas

- **EF Core com SQL bruto nos pontos críticos:** dois modelos de acesso no mesmo repositório, e o change tracker não acrescenta nada a entidades imutáveis (lançamento) ou a linhas que só recebem incremento (saldo diário).
- **EF Core puro, com leitura-modificação-escrita e concorrência otimista no saldo:** correto, mas transforma o UPSERT atômico em retry de aplicação sob contenção, exatamente onde o sistema é mais concorrente (vários Workers somando no mesmo dia).
- **ADO.NET puro:** o mesmo controle, com mais código de mapeamento. Dapper remove esse código sem esconder o SQL.

## Consequências

- O SQL que vai ao banco é o que está no repositório; a revisão de código revisa a consulta real.
- Não há abstração de provedor: a solução é PostgreSQL. Trocar o banco é reescrever as classes `*Sql`, aceitável para o escopo.
- O mapeamento de tipos fica explícito e em um só lugar por tabela (`date` chega como `DateOnly`, `timestamptz` como `DateTime` UTC); os registros `*Row` documentam isso.
- As migrações são só para frente; não há `Down`. Corrigir é um novo script.
