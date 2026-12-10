#!/usr/bin/env bash
# Сценарий O4 -> O2 -> O5 под ролью editor (alice) до скана ZAP.
# Использование: dast/scenario.sh <адрес стенда> <seed-tokens.json> <файл результата>
#
# alice - редактор и апрувер prod checkout. Она отправляет предложение в (checkout, prod),
# читает его и пытается одобрить сама. Ожидаемые ответы: 201, 200, 403 (запрет самоапрува, D-04-P2),
# после отказа предложение остаётся на рассмотрении. Начальное значение retryCount = 3, версия 1.
# В файл результата пишутся запросы и коды ответов, но не токен. При другом коде скрипт завершается с ошибкой.
set -euo pipefail

target=${1%/}
tokens_file=$2
result=$3

work=$(mktemp -d)
chmod 700 "$work"
trap 'rm -rf "$work"' EXIT

token=$(jq -r '.users.alice' "$tokens_file")
if [[ ! "$token" =~ ^[A-Za-z0-9_-]{43}$ ]]; then
  echo "Нет токена alice в $tokens_file" >&2
  exit 1
fi
# Заголовок читается curl из файла, поэтому токена нет в аргументах процесса.
(umask 077 && printf 'Authorization: Bearer %s\n' "$token" > "$work/auth")

steps='[]'

# call <шаг> <путь> <тело> <ожидаемый код>; тело ответа остаётся в $work/body.
call() {
  local status
  status=$(curl --silent --show-error --output "$work/body" --write-out '%{http_code}' \
    -H @"$work/auth" -H 'Content-Type: application/json' --data "$3" "$target$2")
  steps=$(jq -c --arg step "$1" --arg path "$2" --argjson request "$3" \
    --argjson status "$status" --argjson expected "$4" --slurpfile response "$work/body" \
    '. + [{step: $step, path: $path, request: $request, status: $status, expected: $expected, response: $response[0]}]' \
    <<< "$steps")
  if [[ "$status" != "$4" ]]; then
    jq . <<< "$steps" > "$result"
    echo "Сценарий: $1 ответил $status, ожидался $4 (см. $result)" >&2
    exit 1
  fi
}

call "O4 отправка" /proposals/create \
  '{"configId":"checkout","environment":"prod","baseVersion":1,"changes":{"retryCount":{"old":3,"new":4}}}' 201
id=$(jq -r '.id' "$work/body")
if [[ ! "$id" =~ ^[0-9]+$ ]]; then
  echo "Сценарий: в ответе O4 нет id предложения" >&2
  exit 1
fi

call "O2 чтение" /proposals/get "{\"proposalId\":$id}" 200
call "O5 самоапрув в prod" /proposals/approve "{\"proposalId\":$id}" 403
call "O2 после отказа" /proposals/get "{\"proposalId\":$id}" 200
if [[ "$(jq -r '.status' "$work/body")" != "in_review" ]]; then
  jq . <<< "$steps" > "$result"
  echo "Сценарий: после отказа в апруве предложение $id не на рассмотрении" >&2
  exit 1
fi

jq . <<< "$steps" > "$result"
echo "Сценарий editor: O4 201, O2 200, O5 самоапрув 403, предложение $id на рассмотрении"
