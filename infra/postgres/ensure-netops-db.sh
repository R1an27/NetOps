#!/usr/bin/env sh
set -eu

SCRIPT_DIR="$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)"
ROOT_DIR="$(CDPATH= cd -- "$SCRIPT_DIR/../.." && pwd)"
ENV_FILE="${ENV_FILE:-$ROOT_DIR/.env}"

load_env_file() {
  [ -f "$1" ] || return 0
  while IFS= read -r line || [ -n "$line" ]; do
    line="$(printf '%s' "$line" | sed '1s/^\xef\xbb\xbf//; s/\r$//')"
    case "$line" in
      ''|\#*) continue ;;
      *=*)
        key="${line%%=*}"
        val="${line#*=}"
        case "$key" in
          [A-Za-z_][A-Za-z0-9_]*) ;;
          *) continue ;;
        esac
        eval "existing=\${$key:-}"
        if [ -z "$existing" ]; then
          export "$key=$val"
        fi
        ;;
    esac
  done < "$1"
}

load_env_file "$ENV_FILE"

KC_DB_USER="${KC_DB_USER:-keycloak}"
KC_DB_NAME="${KC_DB_NAME:-keycloak}"
NETOPS_DB_USER="${NETOPS_DB_USER:-netops}"
NETOPS_DB_NAME="${NETOPS_DB_NAME:-netops}"
POSTGRES_CONTAINER="${POSTGRES_CONTAINER:-}"
COMPOSE_FILE="${COMPOSE_FILE:-$ROOT_DIR/compose.yaml}"

if [ -z "${NETOPS_DB_PASSWORD:-}" ]; then
  echo "ERROR: NETOPS_DB_PASSWORD must be set in environment or $ENV_FILE." >&2
  exit 1
fi

run_psql() {
  target_db="$1"
  shift 1
  if [ -n "$POSTGRES_CONTAINER" ]; then
    docker exec -i "$POSTGRES_CONTAINER" psql -v ON_ERROR_STOP=1 --username "$KC_DB_USER" --dbname "$target_db" "$@"
  else
    docker compose -f "$COMPOSE_FILE" exec -T postgres psql -v ON_ERROR_STOP=1 --username "$KC_DB_USER" --dbname "$target_db" "$@"
  fi
}

run_psql_as() {
  target_user="$1"
  target_db="$2"
  shift 2
  if [ -n "$POSTGRES_CONTAINER" ]; then
    docker exec "$POSTGRES_CONTAINER" psql -v ON_ERROR_STOP=1 --username "$target_user" --dbname "$target_db" "$@"
  else
    docker compose -f "$COMPOSE_FILE" exec -T postgres psql -v ON_ERROR_STOP=1 --username "$target_user" --dbname "$target_db" "$@"
  fi
}

echo "Ensuring isolated PostgreSQL role '$NETOPS_DB_USER' and database '$NETOPS_DB_NAME'..."
run_psql "$KC_DB_NAME" \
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

run_psql_as "$NETOPS_DB_USER" "$NETOPS_DB_NAME" -c "SELECT current_database(), current_user;"
if run_psql_as "$NETOPS_DB_USER" "$KC_DB_NAME" -c "SELECT 1;" >/dev/null 2>&1; then
  echo "ERROR: Isolation check failed! Role '$NETOPS_DB_USER' can still access '$KC_DB_NAME'." >&2
  exit 1
fi
echo "OK: Role '$NETOPS_DB_USER' owns '$NETOPS_DB_NAME' and cannot connect to '$KC_DB_NAME'."
