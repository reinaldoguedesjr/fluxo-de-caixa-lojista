// Host mínimo da etapa 0. Endpoints, health checks, logs e composição de dependências entram nas etapas 2 e 4.
var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();
await app.RunAsync();
