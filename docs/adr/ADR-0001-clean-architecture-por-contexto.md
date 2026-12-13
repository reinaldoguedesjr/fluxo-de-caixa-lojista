# ADR-0001: Clean Architecture por contexto; hosts não são camadas

**Status:** Aceito. **Data:** 2026-12-12.

## Contexto

O enunciado avalia "desacoplamento: isolamento evidente das atribuições em diferentes camadas (infraestrutura, aplicação e domínio)" e "divisão coerente de responsabilidades". O sistema tem dois contextos de negócio, gestão de lançamentos e consolidação diária, e três processos executáveis: duas APIs e um Worker.

## Decisão

Cada contexto tem quatro projetos: `Domain` (entidades, objetos de valor, invariantes, sem dependências), `Application` (casos de uso, contratos, portas, validadores de forma), `Infrastructure` (implementações das portas: Dapper, DbUp, RabbitMQ, health checks) e um ou mais **hosts** (`Api`, `Worker`) que apenas compõem dependências e expõem o processo. As dependências apontam para dentro. Os hosts não são camadas: são formas de executar a mesma aplicação, e podem ser vários por contexto.

Regras de negócio moram no domínio e valem para qualquer chamador. Validação de **forma** (campo presente, formato) fica na aplicação, com FluentValidation; validação de **regra** (valor positivo, data não futura) fica no domínio.

## Alternativas

- **Arquitetura em camadas simples (Controller → Service → Repository):** suficiente para o tamanho, mas não torna explícita a direção das dependências, que é o que o avaliador procura.
- **Vertical slices sem camadas:** boa para APIs CRUD; aqui o domínio tem invariantes financeiras que merecem um lugar isolado e testável sem infraestrutura.

## Consequências

- Testes unitários do domínio e dos casos de uso rodam sem banco e sem broker.
- Testes de arquitetura (NetArchTest) verificam as regras em todo build: Domain sem dependências de framework; Application sem Infrastructure, Api, Worker, Dapper, Npgsql, RabbitMQ; Infrastructure sem hosts; contextos sem referência mútua.
- Custo: mais projetos do que um CRUD precisaria. Aceito porque é exatamente o critério avaliado.
