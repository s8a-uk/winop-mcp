#!/usr/bin/env bash
# Run inside the container (make sign-uia). Creates a fresh self-signed certificate each time and always deletes the private key after signing.
# Leaves out/WinOpUiAccess/WinOpUiAccess.exe (unsigned) as it is, and creates WinOpUiAccess.signed.exe and WinOpUiAccess.cer.
set -euo pipefail
dir=${1:-/src/out/WinOpUiAccess}
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
openssl req -x509 -newkey rsa:3072 -sha256 -days 400 -nodes \
  -keyout "$tmp/key.pem" -out "$tmp/cert.pem" \
  -subj "/CN=WinOp MCP uiAccess (local)" \
  -addext "basicConstraints=critical,CA:FALSE" \
  -addext "keyUsage=critical,digitalSignature" \
  -addext "extendedKeyUsage=codeSigning" 2>/dev/null
rm -f "$dir/WinOpUiAccess.signed.exe"
osslsigncode sign -h sha256 -certs "$tmp/cert.pem" -key "$tmp/key.pem" \
  -in "$dir/WinOpUiAccess.exe" -out "$dir/WinOpUiAccess.signed.exe" >/dev/null
openssl x509 -in "$tmp/cert.pem" -outform DER -out "$dir/WinOpUiAccess.cer"
openssl x509 -in "$tmp/cert.pem" -noout -subject -dates -fingerprint -sha1
