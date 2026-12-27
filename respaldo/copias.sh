#!/bin/bash
# Copias de seguridad cifradas de la base de datos. Cada una se restaura de prueba antes de darla por buena.
#
#   copias.sh automatico          Hace una al arrancar, si toca, y luego cada COPIA_HORAS
#   copias.sh ahora               Hace una
#   copias.sh listar              Muestra las que hay
#   copias.sh restaurar <fichero> --si   Sustituye la base de datos por esa copia
#   copias.sh salud               Falla si la última copia buena es demasiado antigua
set -euo pipefail
umask 077

DESTINO=/copias
BASE=appconfig
PRUEBA=appconfig_restauracion_prueba
HORAS=${COPIA_HORAS:-24}
DIAS=${COPIA_DIAS:-14}
export MYSQL_PWD="${MYSQL_ROOT_PASSWORD:-}"
export COPIA_CLAVE="${COPIA_CLAVE:-}"

log() { echo "$(date -u +%FT%TZ) $*"; }
fallar() { log "ERROR: $*" >&2; exit 1; }
sql() { mysql -h mysql -u root --batch --skip-column-names "$@"; }
listar() { find "$DESTINO" -maxdepth 1 -name 'appconfig-*.sql.gz.enc' -printf '%f\n' | sort; }

comprobar_ajustes() {
  [ ${#COPIA_CLAVE} -ge 32 ] || fallar "define COPIA_CLAVE en .env con al menos 32 caracteres (openssl rand -hex 32). Sin ella no se hacen copias."
  [[ "$HORAS" =~ ^[1-9][0-9]*$ && "$DIAS" =~ ^[1-9][0-9]*$ ]] || fallar "COPIA_HORAS y COPIA_DIAS deben ser números enteros mayores que cero."
}

# Dos claves distintas derivadas de la misma: una cifra y la otra autentica.
sello() { openssl dgst -sha256 -mac HMAC -macopt "hexkey:$(printf 'sello|%s' "$COPIA_CLAVE" | openssl dgst -sha256 -r | cut -c1-64)" -r "$1" | cut -c1-64; }
cifrar() { openssl enc -aes-256-cbc -salt -pbkdf2 -iter 200000 -pass env:COPIA_CLAVE; }
descifrar() { openssl enc -d -aes-256-cbc -pbkdf2 -iter 200000 -pass env:COPIA_CLAVE -in "$1"; }

# Vuelca un fichero cifrado en una base de datos nueva.
cargar() {
  sql -e "DROP DATABASE IF EXISTS \`$2\`; CREATE DATABASE \`$2\` CHARACTER SET utf8mb4"
  descifrar "$1" | gunzip | mysql -h mysql -u root "$2"
}

tablas() { sql -e "SELECT table_name FROM information_schema.tables WHERE table_schema='$1' AND table_type='BASE TABLE' ORDER BY 1"; }

hacer() {
  comprobar_ajustes
  local nombre temporal
  nombre="appconfig-$(date -u +%Y%m%dT%H%M%SZ).sql.gz.enc"
  temporal="$DESTINO/.$nombre.tmp"
  trap "rm -f '$temporal'" EXIT
  mysqldump -h mysql -u root --single-transaction --no-tablespaces --set-gtid-purged=OFF --default-character-set=utf8mb4 --hex-blob "$BASE" | gzip | cifrar > "$temporal"

  cargar "$temporal" "$PRUEBA"
  [ -n "$(tablas "$PRUEBA")" ] && [ "$(tablas "$BASE")" = "$(tablas "$PRUEBA")" ] || fallar "la copia no contiene todas las tablas: se descarta."
  local entornos configuraciones
  entornos=$(sql -e "SELECT COUNT(*) FROM \`$PRUEBA\`.entornos")
  configuraciones=$(sql -e "SELECT COUNT(*) FROM \`$PRUEBA\`.configuraciones")
  [ "$entornos" = "$configuraciones" ] || fallar "la copia no es coherente ($entornos entornos y $configuraciones configuraciones): se descarta."
  sql -e "DROP DATABASE \`$PRUEBA\`"

  sello "$temporal" > "$DESTINO/$nombre.sello"
  mv "$temporal" "$DESTINO/$nombre"
  touch "$DESTINO/.ultima"
  log "Copia comprobada: $nombre ($(du -h "$DESTINO/$nombre" | cut -f1), $entornos entornos)"
  # Las antiguas se borran solo después de tener una nueva buena.
  find "$DESTINO" -maxdepth 1 \( -name 'appconfig-*.sql.gz.enc' -o -name 'appconfig-*.sql.gz.enc.sello' \) -mmin +$((DIAS * 1440)) -delete
}

restaurar() {
  comprobar_ajustes
  local fichero="$DESTINO/$(basename "${1:-}")"
  [ -f "$fichero" ] && [ -f "$fichero.sello" ] || fallar "no existe la copia '${1:-}' o su fichero .sello. Usa: listar"
  [ "$(sello "$fichero")" = "$(cat "$fichero.sello")" ] || fallar "la copia está dañada, se ha modificado o es de otra COPIA_CLAVE. No se ha tocado nada."
  [ "${2:-}" = "--si" ] || fallar "esto SUSTITUYE la base de datos actual. Para la aplicación y repite con --si al final."
  if [ -n "$(tablas "$BASE")" ]; then
    log "Guardando antes el estado actual..."
    hacer
  fi
  cargar "$fichero" "$BASE"
  log "Restaurada $(basename "$fichero"). Arranca la aplicación con la clave maestra que tenía entonces."
}

salud() { [ -n "$(find "$DESTINO/.ultima" -mmin -$((HORAS * 60 + 120)) 2>/dev/null)" ]; }

automatico() {
  trap 'exit 0' TERM INT
  # Sin ajustes válidos se queda parado y "unhealthy", en lugar de reiniciarse sin fin.
  (comprobar_ajustes) || { sleep infinity & wait $!; }
  # En una instalación nueva, la aplicación todavía está creando las tablas.
  until [ -n "$(tablas "$BASE")" ]; do sleep 5 & wait $!; done
  sleep 20 & wait $!
  while true; do
    if [ -z "$(find "$DESTINO/.ultima" -mmin -$((HORAS * 60 - 1)) 2>/dev/null)" ]; then
      # En otro proceso: un fallo no detiene las siguientes.
      if ! bash "$0" ahora; then
        log "La copia ha fallado. Se repite en 10 minutos."
        sleep 600 & wait $!
        continue
      fi
    fi
    sleep 60 & wait $!
  done
}

case "${1:-}" in
  automatico) automatico ;;
  ahora) hacer ;;
  listar) listar ;;
  restaurar) restaurar "${2:-}" "${3:-}" ;;
  salud) salud ;;
  *) sed -n '2,9p' "$0"; exit 2 ;;
esac
