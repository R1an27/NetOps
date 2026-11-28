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

DUMP_FILE=""
TARGET_DB="netops"
TARGET_OWNER=""
RECREATE=0
FORCE_KEYCLOAK=0
CHECKSUM_FILE=""
POSTGRES_CONTAINER="${POSTGRES_CONTAINER:-}"
COMPOSE_FILE="${COMPOSE_FILE:-$ROOT_DIR/compose.yaml}"
KC_DB_USER="${KC_DB_USER:-keycloak}"
KC_DB_NAME="${KC_DB_NAME:-keycloak}"
NETOPS_DB_USER="${NETOPS_DB_USER:-netops}"

while [ "$#" -gt 0 ]; do
  case "$1" in
    --file)
      DUMP_FILE="$2"
      shift 2
      ;;
    --db)
      TARGET_DB="$2"
      shift 2
      ;;
    --owner)
      TARGET_OWNER="$2"
      shift 2
      ;;
    --recreate)
      RECREATE=1
      shift 1
      ;;
    --force-keycloak)
      FORCE_KEYCLOAK=1
      shift 1
      ;;
    --checksum)
      CHECKSUM_FILE="$2"
      shift 2
      ;;
    --container)
      POSTGRES_CONTAINER="$2"
      shift 2
      ;;
    *)
      echo "Usage: $0 --file DUMP_FILE [--db DB_NAME] [--owner ROLE] [--recreate] [--checksum FILE] [--container NAME]" >&2
      exit 1
      ;;
  esac
done

if [ -z "$DUMP_FILE" ] || [ ! -f "$DUMP_FILE" ]; then
  echo "ERROR: Valid --file path is required." >&2
  exit 1
fi

if [ -z "$TARGET_OWNER" ]; then
  case "$TARGET_DB" in
    keycloak*)
      TARGET_OWNER="$KC_DB_USER"
      ;;
    *)
      TARGET_OWNER="$NETOPS_DB_USER"
      ;;
  esac
fi

if [ "$RECREATE" -eq 1 ] && [ "$TARGET_DB" = "$KC_DB_NAME" ] && [ "$FORCE_KEYCLOAK" -ne 1 ]; then
  echo "ERROR: Refusing to drop '$KC_DB_NAME' without --force-keycloak." >&2
  exit 1
fi

DUMP_DIR="$(CDPATH= cd -- "$(dirname -- "$DUMP_FILE")" && pwd)"
DUMP_BASE="$(basename -- "$DUMP_FILE")"
if [ -z "$CHECKSUM_FILE" ] && [ -f "$DUMP_DIR/SHA256SUMS" ]; then
  CHECKSUM_FILE="$DUMP_DIR/SHA256SUMS"
fi

if [ -n "$CHECKSUM_FILE" ]; then
  echo "Verifying SHA256 checksum for '$DUMP_BASE'..."
  EXPECTED_LINE="$(grep -E "[ *]$DUMP_BASE\$" "$CHECKSUM_FILE" || true)"
  if [ -n "$EXPECTED_LINE" ]; then
    (
      cd "$DUMP_DIR"
      printf '%s\n' "$EXPECTED_LINE" | sha256sum -c -
    )
  else
    echo "WARNING: No checksum entry found for '$DUMP_BASE' in '$CHECKSUM_FILE'." >&2
  fi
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

run_pg_restore() {
  target_db="$1"
  if [ -n "$POSTGRES_CONTAINER" ]; then
    docker exec -i "$POSTGRES_CONTAINER" pg_restore \
      --username "$KC_DB_USER" \
      --dbname "$target_db" \
      --no-owner \
      --no-acl \
      --role="$TARGET_OWNER" < "$DUMP_FILE"
  else
    docker compose -f "$COMPOSE_FILE" exec -T postgres pg_restore \
      --username "$KC_DB_USER" \
      --dbname "$target_db" \
      --no-owner \
      --no-acl \
      --role="$TARGET_OWNER" < "$DUMP_FILE"
  fi
}

if [ "$RECREATE" -eq 1 ]; then
  echo "Recreating database '$TARGET_DB' owned by '$TARGET_OWNER'..."
  run_psql "$KC_DB_NAME" -v target_db="$TARGET_DB" -v target_owner="$TARGET_OWNER" <<'EOSQL'
SELECT pg_terminate_backend(pid)
FROM pg_stat_activity
WHERE datname = :'target_db' AND pid <> pg_backend_pid();

SELECT format('DROP DATABASE IF EXISTS %I', :'target_db')
\gexec

SELECT format('CREATE DATABASE %I OWNER %I', :'target_db', :'target_owner')
\gexec
EOSQL
else
  run_psql "$KC_DB_NAME" -v target_db="$TARGET_DB" -v target_owner="$TARGET_OWNER" <<'EOSQL'
SELECT format('CREATE DATABASE %I OWNER %I', :'target_db', :'target_owner')
WHERE NOT EXISTS (SELECT 1 FROM pg_database WHERE datname = :'target_db')
\gexec
EOSQL
fi

echo "Restoring '$DUMP_FILE' into database '$TARGET_DB' (owner: '$TARGET_OWNER')..."
run_pg_restore "$TARGET_DB"

echo "Tables restored in '$TARGET_DB':"
run_psql "$TARGET_DB" -c "\dt"
run_psql "$TARGET_DB" -c "SELECT table_name, (xpath('/row/cnt/text()', query_to_xml(format('SELECT count(*) AS cnt FROM %I.%I', table_schema, table_name), false, true, '')))[1]::text::int AS row_count FROM information_schema.tables WHERE table_schema = 'public' AND table_type = 'BASE TABLE' ORDER BY table_name;"
