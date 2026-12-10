#!/usr/bin/env bash
# Итоговая проверка: ни одно значение из файла токенов стенда не встречается в указанных файлах.
# Использование: dast/check-tokens.sh <seed-tokens.json> <файл или каталог>...
# Проверяются все выданные токены пользователей и сервисных клиентов, а не только токены ролей скана.
# Скрипт печатает только число токенов, число файлов и имена файлов с совпадением, но не сами значения.
# Код выхода 1 - совпадение найдено или файл токенов не прочитан; такие отчёты нельзя публиковать.
set -euo pipefail

tokens_file=$1
shift

patterns=$(mktemp)
chmod 600 "$patterns"
trap 'rm -f "$patterns"' EXIT

jq -r '.users[], .serviceClients[]' "$tokens_file" > "$patterns"
count=$(wc -l < "$patterns")
if [[ "$count" -eq 0 ]] || grep -qvE '^[A-Za-z0-9_-]{43}$' "$patterns"; then
  echo "Файл токенов $tokens_file пуст или в нём есть значение не в формате токена" >&2
  exit 1
fi

files=$(find "$@" -type f | wc -l)
matches=$(grep -rlF -f "$patterns" -- "$@" || true)
if [[ -n "$matches" ]]; then
  echo "Токен стенда найден в файлах:" >&2
  echo "$matches" >&2
  exit 1
fi

echo "Проверено токенов: $count, файлов: $files, совпадений нет"
