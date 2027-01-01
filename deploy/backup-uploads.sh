#!/usr/bin/env bash
# Copies the uploaded files to the backup storage account. The server runs it every night.
# The database is not in it: Azure SQL keeps its own backups.
set -euo pipefail
cd "$(dirname "$0")"
# shellcheck source=azure-storage.sh
source ./azure-storage.sh

archive="$(mktemp)"
trap 'rm -f "$archive"' EXIT

docker run --rm --network none -v helpdesk-prod_uploads:/uploads:ro alpine:3 tar -czf - -C /uploads . > "$archive"
# A cut-off archive is found today, not on the day it is needed.
gzip -t "$archive"

name="uploads-$(date -u +%Y%m%d-%H%M%S).tar.gz"
storage PUT "$name" -H "x-ms-blob-type: BlockBlob" -H "Content-Type: application/gzip" --upload-file "$archive"
echo "Saved $name ($(stat -c %s "$archive") bytes)."
