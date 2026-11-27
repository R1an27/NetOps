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

TARGET="all"
TIMESTAMP="$(date -u +%Y%m%d-%H%M%SZ)"
OUT_DIR=""
POSTGRES_CONTAINER="${POSTGRES_CONTAINER:-}"
COMPOSE_FILE="${COMPOSE_FILE:-$ROOT_DIR/compose.yaml}"
KC_DB_USER="${KC_DB_USER:-keycloak}"
KC_DB_NAME="${KC_DB_NAME:-keycloak}"
NETOPS_DB_NAME="${NETOPS_DB_NAME:-netops}"

while [ "$#" -gt 0 ]; do
  case "$1" in
    --target)
      TARGET="$2"
      shift 2
      ;;
    --output-dir)
      OUT_DIR="$2"
      shift 2
      ;;
    --container)
      POSTGRES_CONTAINER="$2"
      shift 2
      ;;
    *)
      echo "Usage: $0 [--target all|netops|keycloak] [--output-dir DIR] [--container NAME]" >&2
      exit 1
      ;;
  esac
done

if [ -z "$OUT_DIR" ]; then
  OUT_DIR="$ROOT_DIR/backups/postgres/$TIMESTAMP"
fi

mkdir -p "$OUT_DIR"

dump_db() {
  db_name="$1"
  out_file="$OUT_DIR/${db_name}-${TIMESTAMP}.dump"
  echo "Dumping database '$db_name' to '$out_file'..."
  if [ -n "$POSTGRES_CONTAINER" ]; then
    docker exec "$POSTGRES_CONTAINER" pg_dump \
      --username "$KC_DB_USER" \
      --dbname "$db_name" \
      --format=custom \
      --no-owner \
      --no-acl > "$out_file"
  else
    docker compose -f "$COMPOSE_FILE" exec -T postgres pg_dump \
      --username "$KC_DB_USER" \
      --dbname "$db_name" \
      --format=custom \
      --no-owner \
      --no-acl > "$out_file"
  fi
}

case "$TARGET" in
  all)
    dump_db "$NETOPS_DB_NAME"
    dump_db "$KC_DB_NAME"
    ;;
  netops)
    dump_db "$NETOPS_DB_NAME"
    ;;
  keycloak)
    dump_db "$KC_DB_NAME"
    ;;
  *)
    echo "ERROR: Invalid --target '$TARGET'. Use all, netops, or keycloak." >&2
    exit 1
    ;;
esac

(
  cd "$OUT_DIR"
  if command -v sha256sum >/dev/null 2>&1; then
    sha256sum *.dump > SHA256SUMS
  elif command -v shasum >/dev/null 2>&1; then
    shasum -a 256 *.dump > SHA256SUMS
  else
    echo "ERROR: Neither sha256sum nor shasum is available." >&2
    exit 1
  fi
)

echo "Backup completed in $OUT_DIR:"
cat "$OUT_DIR/SHA256SUMS"
