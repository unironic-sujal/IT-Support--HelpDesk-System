#!/usr/bin/env bash
# Installs or updates the site. Without an argument it takes the newest version that passed every check.
# To go back, give the commit of an older version: bash deploy.sh 301f7a2
# Going back does not undo changes to the tables.
set -euo pipefail
cd "$(dirname "$0")"

if [ ! -f .env ]; then
  echo "There is no .env yet. Run ./new-env.sh first." >&2
  exit 1
fi
if grep -nE '^[A-Z_]+=.*(CHANGE_ME|GENERATE_ME)' .env | cut -d= -f1 >&2; then
  echo "These settings in .env still need a value." >&2
  exit 1
fi

version="${1:-latest}"
if [[ ! "$version" =~ ^[A-Za-z0-9._-]+$ ]]; then
  echo "'$version' is not a version." >&2
  exit 1
fi
export VERSION="$version"

docker compose pull --quiet
# The running site stays up while the tables are updated. If that fails, it is left as it is.
docker compose run --rm --no-deps migrate
docker compose up -d --wait --wait-timeout 180 --remove-orphans

# Only a version that started is remembered.
sed -i "s/^VERSION=.*/VERSION=$version/" .env
docker image prune -af --filter "until=336h" > /dev/null
echo "Version $version is running."
