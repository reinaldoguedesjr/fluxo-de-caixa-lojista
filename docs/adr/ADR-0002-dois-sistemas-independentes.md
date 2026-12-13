# ADR-0002: Dois sistemas independentes com bancos separados

**Status:** Aceito. **Data:** 2026-12-12.

## Contexto

Requisitos de negócio: "uma aplicação focada na gestão dos lançamentos" e "uma aplicação responsável por fornecer o saldo diário consolidado". Requisito não funcional: "a aplicação de gestão de lançamentos precisa continuar operante mesmo em caso de falha no sistema de consolidação diária".

## Decisão

`Management` e `Consolidation` são sistemas separados, com processos, bancos de dados (`cashflow_management` e `cashflow_consolidation`) e ciclos de vida próprios. Nenhum deles referencia o outro em código. A única ligação é um evento de integração publicado pela gestão e consumido pela consolidação (ADR-0003). O contrato do evento é copiado em cada sistema e um teste de contrato verifica que as cópias são compatíveis.

## Alternativas

- **Um processo com dois módulos e um banco:** não demonstra o requisito não funcional. Uma falha de processo derruba os dois; um lock no banco de consolidação afeta a escrita de lançamentos.
- **Dois processos compartilhando um banco:** acoplamento por esquema; uma migração em um lado quebra o outro; a consolidação poderia ler as tabelas de lançamentos e a independência seria ilusória.
- **Dois serviços com chamada HTTP síncrona:** viola o requisito diretamente. Exigiria circuit breaker e fila de retentativa, ou seja, reimplementar mensageria de forma pior.

## Consequências

- Consistência entre registrar e consultar é **eventual**. A API de consolidação expõe `consolidatedAt` para tornar isso visível.
- O relatório da consolidação é uma tabela pré-computada por dia, não uma soma sobre os lançamentos. Leitura é uma busca por chave.
- No Docker Compose, cada banco é um container próprio (ADR-0007), para que a demonstração "banco de consolidação fora, gestão continua" seja literal.
- Custo: dois esquemas, duas migrações, dois conjuntos de health checks. Proporcional ao requisito.
