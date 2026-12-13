// Host mínimo da etapa 0. O consumidor de eventos entra na etapa 4.
var builder = Host.CreateApplicationBuilder(args);
var host = builder.Build();
await host.RunAsync();
