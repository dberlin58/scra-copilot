#!/usr/bin/env bash
set -euo pipefail

: "${COPILOT_APP_PASSWORD:?COPILOT_APP_PASSWORD must be set}"

psql -v ON_ERROR_STOP=1 -v app_password="$COPILOT_APP_PASSWORD" \
     --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" <<'EOSQL'
CREATE ROLE copilot_app NOINHERIT LOGIN PASSWORD :'app_password';
EOSQL