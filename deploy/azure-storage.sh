# shellcheck shell=bash
# Read by the backup scripts. The server signs in to the storage account as itself, so there is no key to keep.

# Usage: storage <method> <blob name> [more curl options]
storage() {
  local method="$1" name="$2" account token
  shift 2

  account="$(sed -n 's/^BACKUP_ACCOUNT=//p' .env)"
  token="$(curl -fsS --retry 3 -H "Metadata: true" \
    "http://169.254.169.254/metadata/identity/oauth2/token?api-version=2018-02-01&resource=https%3A%2F%2Fstorage.azure.com%2F" | jq -r .access_token)"

  # The token goes in through a file descriptor, so it is not in the list of running programs.
  curl -fsS --retry 3 -X "$method" \
    -H @<(printf 'Authorization: Bearer %s\n' "$token") \
    -H "x-ms-version: 2023-11-03" \
    "$@" \
    "https://${account}.blob.core.windows.net/backups/${name}"
}
