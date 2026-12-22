#!/usr/bin/env bash
# Creates .env with a random JWT signing key. .env is in .gitignore, so the key never reaches Git.
set -euo pipefail
cd "$(dirname "$0")/.."
if [ -f .env ]; then
  echo ".env already exists, keeping it."
else
  (umask 077; echo "JWT_KEY=$(openssl rand -hex 32)" > .env)
  echo "Created .env"
fi
