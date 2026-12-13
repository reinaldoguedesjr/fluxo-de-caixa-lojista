using CashFlow.IntegrationTests;


// Um container PostgreSQL para toda a suíte; cada teste cria o próprio banco (ver IsolationScope).
[assembly: AssemblyFixture(typeof(PostgresContainerFixture))]
