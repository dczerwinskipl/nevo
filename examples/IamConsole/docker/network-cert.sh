#!/usr/bin/env bash
# A certificate signed by itself for compose.network.yaml. Browsers warn about it once. bash docker/network-cert.sh <IP address> [name]
set -euo pipefail
mkdir -p "$(dirname "$0")/../cert"
cd "$(dirname "$0")/../cert"
MSYS_NO_PATHCONV=1 openssl req -x509 -newkey ec -pkeyopt ec_paramgen_curve:prime256v1 -nodes -days 365 \
  -subj "/CN=nevo IAM example" -addext "subjectAltName=IP:$1${2:+,DNS:$2}" -addext "extendedKeyUsage=serverAuth" \
  -keyout network.key -out network.crt
