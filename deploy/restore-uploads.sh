#!/usr/bin/env bash
# Puts the uploaded files back from a backup: ./restore-uploads.sh uploads-20270115-013000.tar.gz
# Give a file on this server instead to restore from that. The files that are there now are replaced.
set -euo pipefail
cd "$(dirname "$0")"

source="${1:?Name a backup. They are listed in the storage account, in the container "backups".}"
archive="$(mktemp)"
trap 'rm -f "$archive"' EXIT

if [ -f "$source" ]; then
  cp "$source" "$archive"
else
  # shellcheck source=azure-storage.sh
  source ./azure-storage.sh
  storage GET "$source" --output "$archive"
fi
# Nothing is touched before the whole backup is here and readable.
tar -tzf "$archive" > /dev/null

read -r -p "Replace all uploaded files with $source? Type yes: " answer
[ "$answer" = "yes" ] || exit 1

docker compose stop api
docker run --rm -i --network none -v helpdesk-prod_uploads:/uploads alpine:3 \
  sh -c 'find /uploads -mindepth 1 -delete && tar -xzf - -C /uploads' < "$archive"
docker compose start api
echo "Restored $source."
