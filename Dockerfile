# syntax=docker/dockerfile:1
# Um Dockerfile para os três hosts. O Compose escolhe o projeto pelos argumentos PROJECT_PATH e PROJECT_NAME.
# Estágio de build com o SDK; imagem final só com o runtime ASP.NET Core, sem SDK, sem código-fonte e sem root.

ARG DOTNET_VERSION=10.0

FROM mcr.microsoft.com/dotnet/sdk:${DOTNET_VERSION}-alpine AS build
ARG PROJECT_PATH
ARG PROJECT_NAME
WORKDIR /source

# Arquivos que fixam versões e regras de build ficam em uma camada própria; mudar código não invalida o restore.
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/ src/
RUN dotnet restore "${PROJECT_PATH}/${PROJECT_NAME}.csproj"
RUN dotnet publish "${PROJECT_PATH}/${PROJECT_NAME}.csproj" -c Release --no-restore -o /app -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:${DOTNET_VERSION}-alpine AS runtime
ARG PROJECT_NAME

# tzdata: o calendário de negócio usa America/Sao_Paulo (SDD §2). icu-libs: globalização completa em vez do modo invariante.
RUN apk add --no-cache tzdata icu-libs

# ASPNETCORE_HTTP_PORTS é lido pelo Kestrel e pela sonda --health-probe; APP_DLL é lido pelo entrypoint.
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false \
    ASPNETCORE_HTTP_PORTS=8080 \
    APP_DLL=${PROJECT_NAME}.dll

WORKDIR /app
COPY --from=build /app ./
COPY deploy/docker/entrypoint.sh /app/entrypoint.sh
RUN chmod +x /app/entrypoint.sh

# Usuário sem privilégios já presente na imagem oficial (uid 1654).
USER app
EXPOSE 8080

# O mesmo binário serve de sonda: consulta /health/ready e sai com 0 ou 1. Sem curl na imagem.
HEALTHCHECK --interval=5s --timeout=5s --start-period=20s --retries=12 CMD ["/app/entrypoint.sh", "--health-probe"]

ENTRYPOINT ["/app/entrypoint.sh"]
