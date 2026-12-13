using CashFlow.EndToEndTests;

// Um container PostgreSQL e um RabbitMQ para toda a suíte; cada teste cria os dois bancos (gestão e consolidação) e
// hospeda os três processos em memória. Os testes tocam o broker, então rodam em sequência na coleção "system".
[assembly: AssemblyFixture(typeof(PostgresContainerFixture))]
[assembly: AssemblyFixture(typeof(RabbitMqContainerFixture))]
