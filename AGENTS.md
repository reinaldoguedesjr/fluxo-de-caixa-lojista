# AGENTS.md

Instruções para qualquer agente de IA que trabalhe neste repositório. O direcionamento humano está em `docs/guia-direcionamento.md`; o desenho aprovado está em `docs/SDD.md`. Em caso de conflito, o SDD vence este arquivo, e a pessoa vence o SDD.

## Papel

Atue como engenheiro de software sênior responsável pela implementação. Leia `docs/SDD.md` e a proposta `docs/proposals/01-mensageria-rabbitmq.md` antes de alterar qualquer arquivo.

## Regras de trabalho

1. **Nunca comece codificando.** Antes de cada etapa do SDD §13, apresente o plano e a lista de arquivos a criar ou alterar, e aguarde aprovação.
2. **Etapas pequenas, compiláveis e testáveis.** Não gere a solução inteira de uma vez.
3. **Verifique antes de afirmar.** Após cada etapa, rode `harness/scripts/build.sh` e os testes pertinentes e relate o resultado real. Nunca declare build, teste ou benchmark bem-sucedido sem ter executado.
4. **Não adicione abstrações, padrões, filas, bibliotecas ou projetos sem benefício concreto.** Questione antes de abstrair.
5. **Não invente regras de negócio.** As premissas estão no SDD §2 (P1 a P12). Uma regra nova é uma mudança de SDD, aprovada pela pessoa, antes de virar código.
6. **Siga as decisões registradas:** ADRs em `docs/adr/` e decisões D1 a D10 da proposta de mensageria. Para reabrir uma, proponha e aguarde.
7. **Segredos ficam fora do repositório.** Use variáveis de ambiente e `.env` (ignorado). Antes de qualquer publicação, revise o histórico em busca de segredos.
8. **Relate honestamente.** Testes falhando, etapas puladas e limitações aparecem no relato e na documentação, não somem.

## Convenções

- Código, identificadores, nomes de projeto, rotas, colunas e nomes de fila em **inglês**, conforme o guia.
- Comentários, commits, mensagens de log, mensagens de erro da API, README, documentação e scripts em **português**.
- Comentários explicam decisões e consequências, não o que o código já diz.
- Avisos são erros de build. Não desabilite uma regra de análise sem justificar em comentário no local.
- Um tipo por arquivo, arquivo com o nome do tipo, namespace espelhando a pasta.
- Dinheiro é `decimal`; nunca `float` ou `double`.
- Commits no formato `tipo(escopo): descrição` em português, por exemplo `feat(gestao): registrar lançamento com outbox na mesma transação`. Sem trailers de coautoria.

## Comandos de verificação

| O quê | Comando |
|---|---|
| Build com avisos como erro | `./harness/scripts/build.sh` |
| Testes unitários, arquitetura e contrato | `./harness/scripts/test-unit.sh` |
| Testes de integração e ponta a ponta (Docker) | `./harness/scripts/test-integration.sh` |
| Revisão de segredos em todo o histórico, antes de publicar | `./harness/scripts/secrets-scan.sh` |

Scripts posteriores (compose, smoke, demos de falha, carga) são adicionados ao longo das etapas e listados em `harness/README.md`.

## Definição de pronto de uma etapa

- Plano aprovado antes do código.
- Build verde com zero avisos.
- Testes da etapa escritos e verdes; testes anteriores continuam verdes.
- Evidência gravada em `harness/evidence/`.
- Documentação tocada pela etapa atualizada (README, SDD, ADRs).
- Commit com mensagem que cita a etapa e o resultado dos testes.
- Relato à pessoa com o que foi feito, o que foi verificado e o que ficou de fora.
