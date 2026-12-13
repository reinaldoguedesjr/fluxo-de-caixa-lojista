#!/usr/bin/env bash
# Gera o password_hash de um usuário do RabbitMQ no formato rabbit_password_hashing_sha256:
# base64( salt de 4 bytes || SHA-256( salt || senha ) ). Uso: rabbitmq-hash-password.sh <senha> [salt-hex de 8 dígitos]
# O salt pode ser fixado para que o arquivo deploy/rabbitmq/definitions.json fique determinístico no git.
set -euo pipefail
password="${1:?informe a senha}"
salt_hex="${2:-$(openssl rand -hex 4)}"
{ echo -n "$salt_hex" | xxd -r -p; echo -n "$password"; } \
  | openssl dgst -sha256 -binary \
  | { echo -n "$salt_hex" | xxd -r -p; cat; } \
  | base64
