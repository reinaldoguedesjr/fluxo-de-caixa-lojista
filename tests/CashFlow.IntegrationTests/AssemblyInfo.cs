using CashFlow.IntegrationTests;

// Um container PostgreSQL e um RabbitMQ para toda a suíte; cada teste cria o próprio banco (ver IsolationScope).
// Os testes que tocam o broker ficam na coleção "rabbitmq" e rodam em sequência: parar o broker ou disparar um alarme
// de memória afeta todas as conexões, independentemente da fila usada.
[assembly: AssemblyFixture(typeof(PostgresContainerFixture))]
[assembly: AssemblyFixture(typeof(RabbitMqContainerFixture))]
