# Modelo de ameaças

Enxuto de propósito: cobre o que o sistema é hoje, com as premissas do enunciado e do SDD (§2, §11). Escrito na etapa 6 e revisado na etapa 8 (2026-12-13), antes de o repositório ficar público: nenhuma ameaça nova entrou com a carga (etapa 7) e o replay da DLQ (etapa 8); a linha "Segredos no repositório" ganhou verificação automática.

## Ativos e fronteiras de confiança

| Ativo | Onde mora | Por que importa |
|---|---|---|
| Lançamentos (`management.entries`) | PostgreSQL da gestão | Fonte da verdade financeira do lojista |
| Saldos diários (`consolidation.daily_balances`) | PostgreSQL da consolidação | Derivado, mas é o que o lojista consulta |
| Eventos em trânsito (`outbox_messages`, fila `consolidation.entry-recorded`, DLQ) | Banco da gestão e RabbitMQ | Perdê-los ou duplicá-los corrompe o saldo |
| Credenciais (bancos, broker) | Variáveis de ambiente, `.env` fora do git, hash em `definitions.json` | Acesso direto aos ativos acima |
| Logs, métricas e traces | Console dos containers, backend OTLP opcional | Podem vazar dados se levarem valores ou identificadores sensíveis |

Fronteiras: (1) cliente HTTP → APIs; (2) APIs e Worker → bancos e broker, dentro da rede do Compose; (3) operador → interface do RabbitMQ e Aspire Dashboard, publicadas só no host de desenvolvimento.

**Premissa P11 (SDD):** não há autenticação nem autorização. O sistema assume rede confiável na frente das APIs (gateway, VPN ou rede interna). Esta é a maior lacuna e está declarada como tal, não escondida.

## Ameaças e mitigações (STRIDE)

| Categoria | Ameaça | Situação | Mitigação ou aceitação |
|---|---|---|---|
| Spoofing | Qualquer cliente na rede registra lançamentos | **Aceita** por P11 | Documentada; o desenho não impede adicionar autenticação no gateway ou JWT nos hosts sem tocar o domínio |
| Spoofing | Produtor estranho publica no exchange | Mitigada | Usuário do broker exclusivo do sistema, com permissões por vhost; mensagem fora do contrato vai à DLQ sem tocar o saldo (`EventSerializer` estrito) |
| Tampering | Corpo malformado ou valores inválidos | Mitigada | Validação em duas camadas (FluentValidation na borda, invariantes no domínio); `amount > 0` também como `CHECK` no banco |
| Tampering | Mensagem alterada em trânsito ou `message_id` incoerente com o corpo | Mitigada | `message_id` precisa ser igual ao `eventId` do corpo; divergência é poison → DLQ |
| Tampering | Mensagem repetida ou reentregue altera o saldo duas vezes | Mitigada | Inbox `processed_messages` e UPSERT na mesma transação (ADR-0003/0010); vale também para o replay da DLQ (`dlq-replay`), que republica com o mesmo `message_id` |
| Repudiation | Não saber quem ou o que gerou um lançamento | Parcial | `X-Correlation-Id` saneado, `trace_parent` na Outbox (ADR-0013) e `created_at`; sem identidade do chamador por P11 |
| Information disclosure | Stack trace ou SQL em resposta de erro | Mitigada | ProblemDetails sem detalhes internos; exceções inesperadas viram 500 genérico e vão só ao log |
| Information disclosure | Valores monetários em logs ou traces | Mitigada | Logs de negócio em nível Information carregam só identificadores, datas e contagens; nenhum span leva `amount` (verificado por leitura dos `LoggerMessage` e tags em 2026-12-13) |
| Information disclosure | Senha na connection string em log | Mitigada | Nenhum log imprime connection string; o Npgsql omite a senha em `NpgsqlDataSource.ConnectionString` |
| Information disclosure | Segredos no repositório | Mitigada | `.env` ignorado; `.env.example` só com padrões de desenvolvimento; `definitions.json` guarda hash, não a senha; `harness/scripts/secrets-scan` varre todo o histórico do git (arquivos proibidos, padrões de token, credencial de desenvolvimento fora dos arquivos que a declaram) e roda no CI; executado antes de tornar o repositório público (`harness/evidence/secrets-scan.log`) |
| Information disclosure | Interface do RabbitMQ e Aspire Dashboard sem autenticação | **Aceita** em desenvolvimento | Portas publicadas só em `localhost` do desenvolvedor; o dashboard roda só com a sobreposição `docker-compose.observability.yml`; em produção, nenhum dos dois é publicado |
| Information disclosure | Swagger exposto | Mitigada | Só no ambiente `Development`; as imagens rodam em `Production` |
| Denial of service | Rajada de lançamentos derruba a consolidação | Mitigada | Fila absorve; `prefetch` limita o consumidor; `max-length` com `reject-publish` protege o broker; a gestão segue aceitando (RNF-1) |
| Denial of service | Broker em alarme bloqueia o publisher para sempre | Mitigada | Timeout por publicação; relay pausa com backoff e retoma sozinho |
| Denial of service | Banco da consolidação fora provoca tempestade de nack | Mitigada | Circuito pausa o consumo no primeiro sinal; probe com backoff decide a retomada |
| Denial of service | Corpo gigante ou paginação abusiva | Mitigada | Limite de tamanho do Kestrel; `pageSize` validado com teto; `description` limitada a 200 caracteres |
| Denial of service | Health check lento trava a sonda | Mitigada | Prazo de 2 s por check (etapa 6); `/health/live` não consulta nada |
| Elevation of privilege | Processo comprometido dentro do container | Mitigada | Imagem runtime sem SDK, usuário não root, só o publicado copiado; bancos sem porta publicada |
| Elevation of privilege | Usuário do broker com permissões demais | Parcial | Um usuário para os dois contextos (dev); em produção, um por host com `configure` restrito (SDD §12). O `dlq-replay` liga o plugin `rabbitmq_shovel` e cria um shovel com a credencial do operador, que se apaga ao terminar; é operação manual, não parte dos hosts |
| Supply chain | Dependência com vulnerabilidade conhecida | Mitigada | `harness/scripts/audit-packages` no CI, falha com qualquer vulnerabilidade listada pelo NuGet; versões fixadas em `Directory.Packages.props` |

## Fora de escopo declarado

Autenticação e autorização (P11), criptografia em trânsito dentro da rede do Compose (TLS no PostgreSQL e no RabbitMQ), rotação de segredos e trilha de auditoria por usuário. Cada item está em SDD §12 como melhoria futura, com o ponto do código onde entraria.
