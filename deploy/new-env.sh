#!/usr/bin/env bash
# Creates .env from .env.example with fresh secrets. It never replaces an existing .env.
set -euo pipefail
cd "$(dirname "$0")"

if [ -e .env ]; then
  echo ".env already exists. Nothing was changed." >&2
  exit 1
fi

umask 077
sed \
  -e "s/^JWT_SIGNING_KEY=.*/JWT_SIGNING_KEY=$(openssl rand -hex 48)/" \
  -e "s/^SQL_APP_PASSWORD=.*/SQL_APP_PASSWORD=Hd1_$(openssl rand -hex 24)/" \
  -e "s/^FIRST_ADMIN_PASSWORD=.*/FIRST_ADMIN_PASSWORD=Hd1_$(openssl rand -hex 8)/" \
  .env.example > .env

echo "Created $(pwd)/.env. Now replace every CHANGE_ME in it."
