# ADR-0011: Implementação assistida por IA com direcionamento humano e verificação obrigatória

**Status:** Aceito. **Data:** 2026-12-13 (registrado na etapa 8; a prática vigora desde a etapa 0).

## Contexto

A vaga pede programação assistida por IA, e o enunciado pede código que outro desenvolvedor consiga executar e entender. Um agente de IA produz código plausível com rapidez, e isso traz dois riscos concretos: afirmações sem verificação (um "build passou" que nunca foi executado) e decisões de desenho tomadas por omissão, sem que uma pessoa as tenha pesado. Para este repositório ser avaliável, precisa estar claro o que foi decidido por pessoa, o que foi delegado ao agente e como cada afirmação foi conferida.

## Decisão

1. **Divisão de papéis.** A pessoa decide **o quê** e **por quê**: o guia de direcionamento (`docs/guia-direcionamento.md`), as premissas de negócio P1 a P12 (SDD §2), as decisões D1 a D10 da proposta de mensageria e os ADRs. O agente propõe **o como**, implementa e prova. Regra de negócio nova é mudança de SDD aprovada pela pessoa antes de virar código (`AGENTS.md`, regra 5).
2. **Plano antes de código.** Cada etapa do SDD §13 começa com plano e lista de arquivos, e só segue após aprovação explícita. Quando o plano tinha mais de uma saída razoável (extrair BuildingBlocks ou duplicar; uma etapa ou duas), as opções foram apresentadas e a pessoa escolheu.
3. **Nada pronto sem evidência.** Build e testes rodam de verdade pelos scripts de `harness/scripts`, que gravam a saída com data e commit em `harness/evidence/`; o CI executa os mesmos comandos. Uma afirmação na documentação que não tenha teste, script ou evidência atrás é pendência, não entrega. O relatório de carga só traz números de execuções reais.
4. **Testes contra infraestrutura real, não só dublês.** PostgreSQL e RabbitMQ sobem por Testcontainers e são parados e religados nos testes. Os defeitos registrados em `docs/ai-workflow.md` (connection string sem senha no probe, pool com conexões mortas, `Connecting` mapeado como pronto, `curl` imprimindo `000` duas vezes) foram encontrados por esses testes e pelas demonstrações, não por revisão do texto gerado.
5. **Instruções e processo versionados.** `AGENTS.md` é o contrato que o agente segue; `docs/ai-workflow.md` registra a sequência de trabalho, os pontos em que a pessoa discordou do agente e o que a verificação mudou no caminho. Commits sem trailer de coautoria: a autoria e a responsabilidade pelo que foi publicado são da pessoa que aprovou cada etapa.
6. **Revisão antes de publicar.** `harness/scripts/secrets-scan` varre todo o histórico do git em busca de arquivos e padrões que não podem ir a público, e o README é revisado contra o que existe de fato (CA-18).

## Alternativas

- **Gerar a solução inteira de uma vez e revisar depois.** Rejeitada: a revisão de milhares de linhas geradas não tem como conferir afirmações de comportamento, e os defeitos das etapas 4b e 5 só apareceram ao executar contra broker e banco reais.
- **Não registrar o uso de IA.** Rejeitada: a vaga pede exatamente isso, e esconder o processo reduziria a confiança no que foi entregue.
- **Deixar o agente resolver as ambiguidades do enunciado.** Rejeitada: sinal do valor, data futura, fuso horário, imutabilidade e acumulado são decisões de produto; estão em SDD §2, cada uma com decisão explícita e justificativa.

## Consequências

- Mais tempo por etapa (plano, aprovação, verificação, relato) e mais documentação. Em troca, cada afirmação do README tem um script, um teste ou uma evidência atrás, e o avaliador pode reproduzir tudo com os mesmos comandos.
- O histórico mostra correções que a verificação impôs ao primeiro código do agente. Isso é evidência de que o processo funciona, não de fragilidade: o que não foi verificado não entrou.
- Auditoria: `AGENTS.md`, `docs/ai-workflow.md`, `harness/evidence/` e o `git log` reconstroem quem decidiu o quê e quando.
- Limite declarado: a evidência prova o que foi executado nesta máquina e no CI. A revisão humana aconteceu na aprovação de cada plano, na leitura dos relatos e das divergências, e nas decisões registradas, não linha a linha do código gerado.
