#!/usr/bin/env sh
set -eu

NETOPS_DB_USER="${NETOPS_DB_USER:-netops}"
NETOPS_DB_NAME="${NETOPS_DB_NAME:-netops}"
KC_DB_NAME="${POSTGRES_DB:-keycloak}"

if [ -z "${NETOPS_DB_PASSWORD:-}" ]; then
  echo "ERROR: NETOPS_DB_PASSWORD is required to initialize database '$NETOPS_DB_NAME'." >&2
  exit 1
fi

psql -v ON_ERROR_STOP=1 \
  --username "$POSTGRES_USER" \
  --dbname "$KC_DB_NAME" \
  -v netops_user="$NETOPS_DB_USER" \
  -v netops_pass="$NETOPS_DB_PASSWORD" \
  -v netops_db="$NETOPS_DB_NAME" \
  -v kc_db="$KC_DB_NAME" <<'EOSQL'
SELECT format('CREATE ROLE %I WITH LOGIN PASSWORD %L', :'netops_user', :'netops_pass')
WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = :'netops_user')
\gexec

SELECT format('ALTER ROLE %I WITH LOGIN PASSWORD %L', :'netops_user', :'netops_pass')
\gexec

SELECT format('CREATE DATABASE %I OWNER %I', :'netops_db', :'netops_user')
WHERE NOT EXISTS (SELECT 1 FROM pg_database WHERE datname = :'netops_db')
\gexec

SELECT format('REVOKE ALL ON DATABASE %I FROM PUBLIC', :'kc_db')
\gexec

SELECT format('REVOKE ALL ON DATABASE %I FROM PUBLIC', :'netops_db')
\gexec

SELECT format('GRANT ALL PRIVILEGES ON DATABASE %I TO %I', :'netops_db', :'netops_user')
\gexec

\connect :"netops_db"

SELECT format('ALTER SCHEMA public OWNER TO %I', :'netops_user')
\gexec

SELECT format('GRANT ALL ON SCHEMA public TO %I', :'netops_user')
\gexec
EOSQL
