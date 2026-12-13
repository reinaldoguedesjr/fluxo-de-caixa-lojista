#!/bin/sh
# Ponto de entrada comum aos três hosts. O nome do assembly vem de APP_DLL, definido no Dockerfile a partir do
# projeto escolhido. "exec" substitui o shell pelo dotnet, que vira o PID 1 e recebe o SIGTERM do Docker
# diretamente: é isso que permite o desligamento gracioso (drenar handlers em voo) em vez de um kill após o timeout.
set -eu
exec dotnet "/app/${APP_DLL}" "$@"
