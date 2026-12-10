#!/usr/bin/env bash
# DAST ConfigRelease: ZAP по описанию API под токенами нескольких ролей.
# Использование: dast/run-dast.sh <каталог ZAP> <адрес стенда> <seed-tokens.json> <каталог отчётов>
# Пример:        DAST_SERVER_LOG_CMD='docker compose logs --no-color api' \
#                dast/run-dast.sh .zap/ZAP_2.17.1 http://127.0.0.1:5080 tokens.json evidence/dast
#
# Роли выбраны так, чтобы покрыть все виды доступа из D-04:
#   editor - alice: редактор и апрувер prod checkout (O1-O3, O7);
#   admin  - admin: администратор без назначений на конфигурации (O7-O9);
#   client - checkout-prod-app: сервисный клиент пары (checkout, prod) (O10).
#
# DAST_SERVER_LOG_CMD - команда, печатающая журнал сервера. По нему coverage.py считает,
# сколько запросов скана пришло и какие коды ответов получила каждая операция.
# Если 1 % запросов роли или больше получили 401, скан шёл без входа, и скрипт завершается с ошибкой.
#
# До скана dast/scenario.sh проходит O4 -> O2 -> O5 под alice и проверяет ответы 201, 200, 403.
#
# Для каждой роли в каталоге отчётов появляются:
#   zap-<роль>.json, zap-<роль>.html - находки ZAP;
#   coverage-<роль>.json             - покрытие по журналу сервера;
#   scenario-editor.json             - запросы и ответы сценария O4 -> O2 -> O5 (один файл на прогон);
#   openapi-<роль>.json              - описание API от сервера;
#   openapi-<роль>.zap.json          - то же описание с примерами в форме, понятной ZAP; по нему шёл скан.
# Токены в отчёты не попадают: план с токеном лежит во временном каталоге с правами 0700
# и удаляется, а отчёты после каждой роли и в конце проверяются на наличие токенов
# (в конце - всех выданных токенов стенда, dast/check-tokens.sh).
set -euo pipefail

zap_dir=$1
target=${2%/}
tokens_file=$3
out_dir=$4
here="$(cd "$(dirname "$0")" && pwd)"
plan="$here/zap-plan.yaml"
log_cmd=${DAST_SERVER_LOG_CMD:-}

mkdir -p "$out_dir"
# ZAP разрешает относительные пути из плана от каталога файла плана, а план лежит во временном
# каталоге. Поэтому каталог отчётов переводится в абсолютный путь.
out_dir=$(cd "$out_dir" && pwd)
work=$(mktemp -d)
chmod 700 "$work"
trap 'rm -rf "$work"' EXIT

# Сценарий идёт первым: на чистом стенде его предложение получает ID 1, который ZAP берёт из примера.
"$here/scenario.sh" "$target" "$tokens_file" "$out_dir/scenario-editor.json"

roles=("editor:.users.alice" "admin:.users.admin" "client:.serviceClients[\"checkout-prod-app\"]")

for spec in "${roles[@]}"; do
  role=${spec%%:*}
  token=$(jq -r "${spec#*:}" "$tokens_file")
  if [[ ! "$token" =~ ^[A-Za-z0-9_-]{43}$ ]]; then
    echo "Нет токена роли $role в $tokens_file" >&2
    exit 1
  fi

  # Описание API требует токен, поэтому скачивается заранее с токеном этой роли.
  curl --fail --silent --show-error -H "Authorization: Bearer $token" \
    "$target/openapi/v1.json" -o "$out_dir/openapi-$role.json"

  # Импорт OpenAPI в ZAP понимает пример поля только в виде "example" из OpenAPI 3.0,
  # а для перечисления берёт первое значение. Сервер публикует OpenAPI 3.1 с "examples",
  # поэтому для ZAP пример дописывается полем "example" и ставится первым в "enum".
  # Без этого ZAP строит тела вида {"configId":"John Doe"} и не доходит дальше проверки прав.
  # Пример-объект у поля без "properties" (changes в O4) ZAP вставляет строкой
  # с неэкранированными кавычками, и тело перестаёт быть JSON. Поэтому для ZAP
  # из такого примера строится схема со свойствами, и ZAP собирает объект из них.
  # Опубликованное описание API при этом не меняется.
  jq 'def schema_of:
        if type == "object" then {type: "object", properties: map_values(schema_of)}
        elif type == "array" then {type: "array", items: (if length > 0 then .[0] | schema_of else {} end)}
        elif type == "number" then {type: (if . == floor then "integer" else "number" end), example: .}
        elif type == "string" then {type: "string", example: .}
        elif type == "boolean" then {type: "boolean", example: .}
        else {} end;
      walk(if type == "object" and (.examples | type) == "array" and (.examples | length) > 0
           then . + {example: .examples[0]}
                + (if has("enum") then {enum: ([.examples[0]] + (.enum - [.examples[0]]))} else {} end)
                + (if (.examples[0] | type) == "object" and (has("properties") | not)
                   then (.examples[0] | schema_of) else {} end)
           else . end)' "$out_dir/openapi-$role.json" > "$out_dir/openapi-$role.zap.json"

  # ZAP не подставляет переменные окружения в правила replacer, поэтому токен
  # вписывается во временную копию плана, доступную только текущему пользователю.
  (umask 077 && sed "s|\${ZAP_TOKEN}|$token|" "$plan" > "$work/plan-$role.yaml")

  log_lines=0
  if [[ -n "$log_cmd" ]]; then
    log_lines=$(bash -c "$log_cmd" | wc -l)
  fi

  echo "== DAST: роль $role"
  # ZAP печатает параметры плана, в том числе строку замены с токеном. Его вывод сразу
  # проходит через фильтр, чтобы токен не попал ни в журнал CI, ни в файл журнала.
  # Код выхода ZAP сохраняется благодаря pipefail.
  TARGET="$target" OPENAPI_FILE="$out_dir/openapi-$role.zap.json" ROLE="$role" REPORT_DIR="$out_dir" \
    "$zap_dir/zap.sh" -cmd -dir "$work/home-$role" -silent -autorun "$work/plan-$role.yaml" 2>&1 \
    | sed -u "s|$token|***|g"
  rm -f "$work/plan-$role.yaml"

  if [[ -n "$log_cmd" ]]; then
    bash -c "$log_cmd" | tail -n "+$((log_lines + 1))" | python3 "$here/coverage.py" > "$out_dir/coverage-$role.json"
    jq -e '.requests > 0 and (.unauthenticated401 * 100 < .requests)' "$out_dir/coverage-$role.json" > /dev/null || {
      echo "Роль $role: скан не прошёл вход (см. coverage-$role.json)" >&2
      exit 1
    }
  fi

  if grep -rqF -- "$token" "$out_dir"; then
    echo "Токен роли $role попал в отчёт" >&2
    exit 1
  fi
done

# Сводка: находки по уровням риска и покрытие по журналу сервера.
for role in editor admin client; do
  jq -r --arg role "$role" '
    [.site[]?.alerts[]? | .riskdesc | split(" ")[0]] as $risks
    | "\($role): находок ZAP \($risks | length)"
      + (if ($risks | length) > 0 then " (" + ($risks | group_by(.) | map("\(.[0])=\(length)") | join(", ")) + ")" else "" end)
  ' "$out_dir/zap-$role.json"
  if [[ -f "$out_dir/coverage-$role.json" ]]; then
    jq -r --arg role "$role" '"\($role): запросов \(.requests), 401 - \(.unauthenticated401), коды \(.statuses | tojson)"' \
      "$out_dir/coverage-$role.json"
  fi
done

# Итоговая сверка всех выданных токенов со всеми отчётами.
"$here/check-tokens.sh" "$tokens_file" "$out_dir"
