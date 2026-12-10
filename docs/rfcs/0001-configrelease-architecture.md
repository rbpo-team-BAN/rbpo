# RFC 0001. Архитектура ConfigRelease

| Поле | Значение |
| --- | --- |
| Статус | Принят в PR #14. В ядре реализованы O1–O11 |
| Автор | M2 / команда ConfigRelease |
| Ревью | Команда ConfigRelease |
| Дата | 2026-12-08 |
| Основа | [Паспорт](../../PROJECT.md), [SR](../security-requirements.md), [D-01–D-04](../design-decisions.md), `main` на `df1b4e3` |

## 1. Компоненты и ответственность

Один ASP.NET Core API, одна база SQLite. EF Core выполняет запросы и сохраняет изменения.

| Компонент | Ответственность |
| --- | --- |
| HTTP | Читает Bearer-токен и JSON, проверяет размер тела и форму запроса. Передаёт ID отправителя и DTO в обработчик операции. |
| Команды | Читают права из БД, проверяют статус и меняют данные в одной транзакции. |
| Чтение | Проверяет доступ к паре и возвращает версии, предложения, историю или текущий снимок. |
| Валидатор | Принимает схему и типизированные значения. Возвращает код нарушения и, если применимо, имя поля или правила. |

Распознавание отправителя и правила доступа описаны в [D-01](../design-decisions.md#d-01-отправитель-запроса-определяется-по-токену), [D-04](../design-decisions.md#d-04-права-и-данные-объекта-берутся-из-базы).

## 2. Модель данных

SQLite хранит ID в `INTEGER`, даты в `TEXT` в UTC, объекты в `TEXT` как JSON. Знак `?` у поля означает, что оно допускает NULL. На каждом соединении включаем внешние ключи.

### Публикация и предложения

```mermaid
erDiagram
    CONFIGS ||--|{ CONFIG_ENVS : "имеет окружения"
    CONFIG_ENVS ||--|{ CONFIG_VERSIONS : "хранит версии"
    CONFIG_ENVS ||--|| CURRENT_PUBLICATIONS : "имеет текущую публикацию"
    CONFIG_VERSIONS ||--o| CURRENT_PUBLICATIONS : "выбрана текущей"
    CONFIG_ENVS ||--o{ PROPOSALS : "принимает предложения"
    CONFIG_VERSIONS ||--o{ PROPOSALS : "служит базой"
    CONFIG_VERSIONS ||--o{ FIELD_MARKS : "задаёт отметки"
    CONFIGS ||--o{ HISTORY : "имеет историю"
    PROPOSALS o|--o{ HISTORY : "имеет события"
```

| Таблица | Поле и тип | Смысл |
| --- | --- | --- |
| `configs` | `id: text` PK | Стабильный ключ конфигурации, например `payments`. |
| `config_envs` | `id: int64` PK | Внутренний ключ пары для связей и индексов. |
| | `config_id: text` FK | Конфигурация, к которой относится окружение. |
| | `env: enum` | `dev` или `prod`. Пара `(config_id, env)` уникальна. |
| `config_versions` | `env_id: int64` FK, `number: int32` | Составной PK. Номер начинается с 1 и растёт при каждой публикации пары. |
| | `schema_json: json` | Полная схема, по которой проверили снимок этой версии. Сохраняется вместе со значениями. |
| | `values_json: json` | Полный неизменяемый снимок значений. |
| | `published_at: utc` | Время публикации снимка. |
| | `published_by: int64?` FK | Пользователь, одобривший публикацию. NULL у версии из начальных данных. |
| `current_publications` | `env_id: int64` PK/FK | Одна строка на пару. |
| | `version_number: int32` | Текущий номер. FK `(env_id, version_number)` указывает на версию этой же пары. |
| `proposals` | `id: int64` PK, `env_id: int64` FK | ID предложения и пара, которой оно принадлежит. |
| | `author_id: int64` FK | Кто отправил предложение. |
| | `base_version: int32` | Номер исходного снимка. FK `(env_id, base_version)` гарантирует принадлежность паре. |
| | `changes_json: json` | Карта имён полей и значений `old/new`. Сохраняется при отправке. |
| | `status: enum` | `in_review`, `applied` или `rejected`. |
| | `created_at: utc`, `decided_at: utc?` | Время отправки и время завершения. Второе поле заполняется при выходе из `in_review`. |
| | `decided_by: int64?` FK | Кто вызвал решение, включая инициатора автоотклонения. NULL в `in_review`. |
| | `reason_code: text?`, `reason_text: text?` | Код причины завершения и пояснение пользователя при ручном отклонении. |
| | `applied_version: int32?` | FK `(env_id, applied_version)`. Заполняется только при `applied`. |
| `field_marks` | `env_id: int64`, `field_name: text` | Составной PK. Одна отметка на поле пары. |
| | `last_changed_version: int32` | FK `(env_id, last_changed_version)`. Номер последней публикации, в которой изменилось значение поля. |
| `history` | `id: int64` PK, `config_id: text` FK | Ключ события и его конфигурация. |
| | `env_id: int64?`, `proposal_id: int64?` | Пара и предложение для событий публикации и рассмотрения. Оба NULL для изменения списка апруверов. |
| | `actor_id: int64` FK, `created_at: utc` | Инициатор события и время записи. |
| | `event_type: enum`, `details_json: json` | Вид события и его данные. Состав деталей зависит от вида события. |

Для чтения версии достаточно её снимка. При апруве сервер накладывает `changes_json` на текущий снимок и проверяет `field_marks`. По индексу `proposals(env_id, status)` сервер находит ожидающие предложения пары. Для истории индексируем `(env_id, id)` и `(event_type, id)`.

Схему конфигурации команда задаёт в начальных данных. Для dev и prod она одинакова. Драфт меняет значения существующих полей. Например, в версии № 5 конфигурации `payments` в prod таймаут равен 500 мс. После апрува версия № 6 хранит значение 800 мс и ту же схему. [Границы проекта](../../PROJECT.md#2-граница-продукта).

При начальной загрузке создаём конфигурацию, пару, версию 1 с начальной схемой и значениями, затем указатель и отметки. Такой порядок позволяет создать обе ссылки без цикла между парой и версией.

В истории FK `(config_id, env_id)` и `(env_id, proposal_id)` связывают событие с нужной парой и предложением. Для этих ссылок задаём UNIQUE `(config_id, id)` в `config_envs` и UNIQUE `(env_id, id)` в `proposals`. Если указан `proposal_id`, `env_id` обязателен. `POST /history/list` выбирает события по `env_id`. `GET /approvers/history` выбирает только события `approver_added` и `approver_removed`.

Неизменяемость снимков и история опираются на [SR-05](../security-requirements.md#sr-05-отправленное-предложение-и-опубликованная-версия-не-меняются), [SR-10](../security-requirements.md#sr-10-действия-прослеживаются-история-не-стирается). Проверка отметок защищает от потери изменений. [D-02](../design-decisions.md#d-02-команды-меняют-состояние-и-историю-атомарно), [T-06](../threat-model.md#t-06-потеря-изменений-при-одновременных-апрувах).

### Пользователи и доступ

```mermaid
erDiagram
    USERS o|--o{ CREDENTIALS : "владеет токеном"
    SERVICE_CLIENTS o|--o{ CREDENTIALS : "владеет токеном"
    USERS ||--o{ EDITORS : "работает редактором"
    CONFIGS ||--o{ EDITORS : "имеет редакторов"
    USERS ||--o{ PROD_APPROVERS : "принимает решения"
    CONFIGS ||--o{ PROD_APPROVERS : "имеет апруверов"
    SERVICE_CLIENTS ||--o{ CLIENT_ACCESS : "имеет доступ"
    CONFIG_ENVS ||--o{ CLIENT_ACCESS : "доступна клиентам"
```

| Таблица | Поля | Смысл и причина выбора |
| --- | --- | --- |
| `users` | `id: int64` PK, `login: text` UNIQUE, `is_admin: bool` NOT NULL DEFAULT false | ID для ссылок, логин для отображения. Флаг даёт право управлять списками апруверов и читать административную историю. |
| `service_clients` | `id: int64` PK, `name: text` UNIQUE | Идентификатор и имя приложения-потребителя. Отдельная сущность отражает другой набор операций. |
| `credentials` | `id: int64` PK, `token_hash: blob` UNIQUE (32 байта), `user_id: int64?` FK, `service_client_id: int64?` FK, `is_active: bool` | SHA-256 используется для поиска токена. CHECK требует ровно одного владельца. Признак активности позволяет отозвать токен без удаления пользователя. |
| `editors` | `config_id: text` FK, `user_id: int64` FK, вместе PK | Пользователь может редактировать конфигурацию в обоих окружениях. |
| `prod_approvers` | `config_id: text` FK, `user_id: int64` FK, вместе PK | Член списка апруверов prod конкретной конфигурации. |
| `client_access` | `env_id: int64` FK, `service_client_id: int64` FK, вместе PK | Разрешение читать текущую публикацию конкретной пары. |

Токен может принадлежать человеку. В этом случае в `credentials` заполнен `user_id`, а `service_client_id` равен NULL. Для токена приложения заполнен только `service_client_id`. По личному токену сервер находит пользователя и проверяет его назначения для запрошенной конфигурации. Редактор читает версии своей конфигурации в dev и prod, апрувер prod - в prod. Для чтения настроек администратору тоже нужно соответствующее назначение. [Матрица доступа](../security-requirements.md#термины-в-критериях-приёмки).

Один пользователь может иметь несколько назначений. После удаления назначения следующий запрос получит отказ, если других подходящих прав нет. Записи пользователей, на которых ссылается история, сохраняем.

## 3. Контракт HTTP API

O4 принимает предложения в `application/json`. O10 возвращает текущую публикацию в том же формате. Права берём из [D-04](../design-decisions.md#d-04-права-и-данные-объекта-берутся-из-базы), адреса и коды ответов задаёт этот раздел. [Формат конфигурации в паспорте](../../PROJECT.md#формат-и-проверка-конфигурации).

Люди и сервисные клиенты предъявляют `Authorization: Bearer <token>`. Без токена доступен `/health`. Отправитель определяется по токену, права - по назначениям в БД. Параметры операций передаются в JSON. Обработчики ASP.NET Core принимают типизированные DTO. Числовые ID и номера версий - положительные целые. ID в API ограничены диапазоном до 2⁵³ − 1 для точного чтения в JavaScript. Поля ответов в camelCase, даты в ISO 8601 UTC. Списки возвращаются целиком как JSON-массивы.

### Типы запросов и ответов

Поля с `?` можно опустить. Поля с `| null` присутствуют в ответе даже при значении `null`.

```typescript
type Value = string | number | boolean | null
type Snapshot = Record<string, Value>
type Change = { old: Value, new: Value }
type Pair = { configId: string, environment: "dev" | "prod" }
type Submit = Pair & { baseVersion: number, changes: Record<string, Change> }
type Reject = { proposalId: number, reason: string }
type Health = { status: "ok", service: "ConfigRelease" }
type User = { id: number, login: string }

type Version = {
  number: number, publishedAt: string, publishedBy: number | null,
  isCurrent: boolean
}
type FieldSchema = {
  type: "int" | "number" | "string" | "bool", required: boolean, nullable?: boolean,
  min?: number, max?: number, maxLength?: number, allowed?: Value[]
}
type ConfigSchema = { fields: Record<string, FieldSchema>, rules: { lessOrEqual: [string, string] }[] }
type Publication = { number: number, schema: ConfigSchema, values: Snapshot }
type VersionDetail = Version & Publication

type Proposal = {
  id: number, authorId: number, baseVersion: number,
  changes: Record<string, Change>,
  status: "in_review" | "applied" | "rejected",
  createdAt: string, decidedAt: string | null, decidedBy: number | null,
  appliedVersion: number | null,
  reasonCode: "manual_rejection" | "withdrawn" | "field_conflict" | "schema_invalid" | null,
  reasonText: string | null
}

type EventData =
  | { type: "proposal_submitted", details: { proposalId: number, changes: Record<string, Change> } }
  | { type: "proposal_applied", details: { proposalId: number, version: number, changes: Record<string, Change> } }
  | { type: "proposal_rejected", details: { proposalId: number, reason: string } }
  | { type: "proposal_withdrawn", details: { proposalId: number } }
  | { type: "proposal_conflict", details: {
      proposalId: number, field: string, changedInVersion: number,
      triggeredByProposalId: number | null, checkedVersion: number
    } }
  | { type: "proposal_schema_invalid", details: {
      proposalId: number, rule: string, triggeredByProposalId: number, version: number
    } }
  | { type: "approver_added" | "approver_removed", details: { userId: number } }
type HistoryEvent = EventData & {
  id: number, configId: string, environment: "dev" | "prod" | null,
  actorId: number, createdAt: string
}
type ErrorBody = { code: string, field?: string, rule?: string }
```

`Value` описывает JSON на границе API. В C# это отдельные варианты для строки, целого `long`, дробного `decimal`, логического значения и null. Схема `int` принимает целые в диапазоне `long`, `number` принимает представимые десятичные числа. Преобразование выполняется без округления и подстановки типов. Объекты и массивы внутри значений запрещены.

Пример отправки предложения:

```json
{
  "configId": "checkout",
  "environment": "prod",
  "baseVersion": 5,
  "changes": {
    "maxPoolSize": { "old": 10, "new": 6 }
  }
}
```

`changes` содержит хотя бы одно изменение. Ключи соответствуют полям базового снимка и его схемы. При апруве обычного предложения валидатор использует схему текущей публикации этой пары. `old` равно базовому значению, `new` проходит ограничения поля и отличается от `old`. O4 отклоняет дубли ключей и неизвестные поля. O5 и O11 принимают `proposalId`, O6 также принимает `reason`. Сервер берёт пару, автора и изменения из сохранённого драфта. Лишние поля при апруве и отклонении не влияют на решение. [SR-05](../security-requirements.md#sr-05-отправленное-предложение-и-опубликованная-версия-не-меняются), [D-04-P3](../design-decisions.md#d-04-p3-лишние-поля-в-запросе-апрува-не-используются). По умолчанию потребитель получает сам объект, например `{"minPoolSize":8,"maxPoolSize":10}`. Для `Reject` причина после удаления пробелов по краям должна быть непустой.

### Ручки

«Чтение пары» означает доступ редактора своей конфигурации для dev, редактора или назначенного апрувера для prod. «Решение по паре» означает редактора для dev и назначенного апрувера для prod.

| Операция | Метод и путь | Доступ | JSON запроса | Ответ |
| --- | --- | --- | --- | --- |
| Health | `GET /health` | Любой | `—` | `200 Health` |
| O1 | `POST /versions/list` | Чтение пары | `Pair` | `200 Version[]` |
| O1 | `POST /versions/get` | Чтение пары | `Pair + { number }` | `200 VersionDetail` |
| O2 | `POST /proposals/list` | Чтение пары | `Pair` | `200 Proposal[]` |
| O2 | `POST /proposals/get` | Чтение пары драфта | `{ proposalId }` | `200 Proposal` |
| O3 | `POST /history/list` | Чтение пары | `Pair` | `200 HistoryEvent[]` |
| O4 | `POST /proposals/create` | Редактор | `Submit` | `201 Proposal` |
| O5 | `POST /proposals/approve` | Решение по паре; в prod только чужой драфт | `{ proposalId }` | `200 Proposal` |
| O6 | `POST /proposals/reject` | Решение по паре | `{ proposalId, reason }` | `200 Proposal` |
| O11 | `POST /proposals/withdraw` | Автор с правами редактора | `{ proposalId }` | `200 Proposal` |
| O7 | `GET /users` | Администратор | `—` | `200 User[]` |
| O7 | `POST /approvers/list` | Администратор, редактор или апрувер конфигурации | `{ configId }` | `200 User[]` |
| O8 | `POST /approvers/add` | Администратор | `{ configId, userId }` | `200 User[]` |
| O8 | `POST /approvers/remove` | Администратор | `{ configId, userId }` | `200 User[]` |
| O9 | `GET /approvers/history` | Администратор | `—` | `200 HistoryEvent[]` |
| O10 | `POST /consumer/configs/current` | Клиент с доступом к паре | `Pair + { includeSchema? }` | `200 Snapshot или Publication` |

В таблице `Pair + { … }` означает один плоский JSON-объект. Поля `proposalId`, `userId` и `number` - целые числа. Поле `reason` - непустая строка. При отсутствии `includeSchema` или значении false O10 возвращает значения, при true - номер, схему и значения. По версии нужен номер внутри пары. По драфту достаточно глобального ID: для чтения или решения сервер проверяет доступ к сохранённой паре до выдачи данных или изменения статуса.

Пример ответа на создание драфта:

```json
{"id":41,"authorId":1,"baseVersion":5,"changes":{"maxPoolSize":{"old":10,"new":6}},"status":"in_review","createdAt":"2026-12-08T10:00:00Z","decidedAt":null,"decidedBy":null,"appliedVersion":null,"reasonCode":null,"reasonText":null}
```

Примеры остальных ответов для одной конфигурации. В списках сервер возвращает массив объектов соответствующего типа.

| Запрос | Пример ответа |
| --- | --- |
| `POST /versions/list` с `{"configId":"checkout","environment":"prod"}` | `[{"number":1,"publishedAt":"2026-12-08T09:00:00Z","publishedBy":null,"isCurrent":true}]` |
| `POST /consumer/configs/current` с той же парой | `{"maxPoolSize":10}` |
| Та же операция с `"includeSchema":true` | `{"number":1,"schema":{"fields":{"maxPoolSize":{"type":"int","required":true}},"rules":[]},"values":{"maxPoolSize":10}}` |
| `POST /versions/get` с той же парой и `"number":1` | `{"number":1,"publishedAt":"2026-12-08T09:00:00Z","publishedBy":null,"isCurrent":true,"schema":{"fields":{"maxPoolSize":{"type":"int","required":true}},"rules":[]},"values":{"maxPoolSize":10}}` |
| `POST /approvers/add` с `{"configId":"checkout","userId":2}` | `[{"id":1,"login":"alice"},{"id":2,"login":"bob"},{"id":3,"login":"carol"}]` |
| `GET /approvers/history` | `[{"id":17,"configId":"checkout","environment":null,"actorId":6,"createdAt":"2026-12-08T09:03:00Z","type":"approver_added","details":{"userId":2}}]` |

При апруве драфта № 41 сервер возвращает тот же объект драфта со статусом `applied`, временем решения, ID апрувера и номером опубликованной версии. При отклонении статус - `rejected`, код - `manual_rejection`, текст - причина из запроса. При отзыве код - `withdrawn`, текст причины и номер публикации - null.

O8 идемпотентен по результату. Повторное добавление действующего назначения или удаление отсутствующего возвращает текущий список. Событие истории появляется только при изменении списка.

| Код | Когда возвращается |
| --- | --- |
| `400` | Невалидный JSON, дубли его ключей, неверная форма тела или пустая причина отклонения. |
| `401` | Токен отсутствует, неизвестен или отозван. |
| `403` | Недостаточно прав, неверный вид отправителя, самоапрув в prod или нет доступа к запрошенной паре. Несуществующая конфигурация даёт тот же ответ. |
| `404` | Версия отсутствует в доступной паре, ID пользователя для назначения неизвестен или драфт с таким ID недоступен отправителю. |
| `409` | Предложение уже завершено или обнаружен постоянный конфликт поля. При конфликте API фиксирует автоматическое отклонение. |
| `413`, `415` | Тело больше 16 384 байт или указан неподдерживаемый Content-Type. Для команд с телом нужен `application/json`. |
| `422` | Форма тела корректна, но изменение или итоговый снимок нарушает предметное правило. |
| `503` | База осталась занята после ограниченного ожидания. |

При нарушении правила min/max сервер возвращает `{"code":"schema_invalid","rule":"lessOrEqual:minPoolSize:maxPoolSize"}`. Клиент выбирает текст сообщения по `code`.

### Клиент в приложении

Приложение-потребитель вне [границы продукта](../../PROJECT.md#2-граница-продукта), O10 проверяется HTTP-запросами. Клиент приложения отправляет `POST /consumer/configs/current` с парой в теле и токеном сервисного клиента. Отсутствующий необязательный ключ клиент читает как null и сам выбирает значение по умолчанию. Например, если в ответе нет `connectTimeoutMs`, payments берёт 1000 мс. Явный `null` допустим, только если у поля задан `nullable`. Это проверяет сервер при публикации.

### Формат схемы

Каждая строка `config_versions` хранит схему в `schema_json`. Для поля задаём `type` и `required`. Можно указать `nullable`, `min`, `max`, `maxLength` и `allowed`. В `rules` задаём сравнение числовых полей. В правилах сравнения участвуют обязательные ненулевые поля.

```json
{
  "fields": {
    "minPoolSize": { "type": "int", "required": true, "min": 0 },
    "maxPoolSize": { "type": "int", "required": true, "min": 1 }
  },
  "rules": [{ "lessOrEqual": ["minPoolSize", "maxPoolSize"] }]
}
```

При загрузке схемы отклоняем неизвестные поля в правилах, неверные типы и диапазон с `min > max`. Перед публикацией проверяем весь снимок и лимит 16 384 байта для JSON в UTF-8.

Валидатор сначала проверяет наличие ключа (`ContainsKey` для словаря C#). Для отсутствующего ключа он проверяет `required`. Для присутствующего со значением `null` проверяет `nullable`. Для остальных значений проверяет тип и ограничения. При выдаче снимка отсутствующий ключ пропускается, а явный допустимый `null` сохраняется.

## 4. Апрув и пересчёт ожидающих предложений

Правила действующего апрува: [SR-03](../security-requirements.md#sr-03-решение-по-предложению-принимает-только-уполномоченный-для-окружения), [SR-04](../security-requirements.md#sr-04-нельзя-одобрить-собственное-предложение-в-prod), [SR-06](../security-requirements.md#sr-06-публикуется-только-бесконфликтный-и-допустимый-результат-целиком-или-никак), [D-02](../design-decisions.md#d-02-команды-меняют-состояние-и-историю-атомарно). Пример со связанными полями взят из [T-10](../threat-model.md#t-10-два-корректных-предложения-вместе-нарушают-схему).

При апруве A проверяем остальные предложения в `in_review` по будущему снимку той же пары. Публикация в prod не запускает пересчёт dev.

1. Сервер читает права, предложение A, текущую версию и отметки. В dev автор с правами редактора может одобрить A. В prod нужен другой пользователь из текущего списка апруверов.
2. При конфликте поля A фиксируется `rejected` с причиной, без новой версии. Иначе сервер накладывает A на текущий снимок и проверяет его целиком. При нарушении схемы сервер возвращает `422`. A остаётся в `in_review`. В обоих случаях остальные предложения не проверяются.
3. Для допустимого результата назначается следующий номер версии. Сервер строит будущие отметки изменённых полей и загружает остальные предложения `in_review` той же пары.
4. Каждое из них сервер проверяет **независимо** на одном и том же будущем снимке. Сервер сверяет отметки полей, накладывает изменения этого предложения и проверяет результат по схеме публикуемой версии. Результат проверки B не меняет данные для проверки C.
5. Сервер сохраняет снимок, указатель текущей версии, отметки, статус A, результаты пересчёта и историю в одной транзакции. При последующем апруве права и данные всё равно проверяются заново.

Пример: версия 5 хранит минимум 5 и максимум 10. Апрув A публикует версию 6 со значениями 8 и 10. Сервер проверяет B, меняющий максимум на 6: поле после версии 5 не менялось, но кандидат 8 и 6 нарушает схему.

| Результат пересчёта | Действие сервера |
| --- | --- |
| Изменилось поле из B после его базовой версии | Перевести B в `rejected` с `field_conflict`. Записать `proposal_conflict` с ID предложения A. |
| B нарушает схему на новом снимке | Перевести B в `rejected` с причиной `schema_invalid`. В событии `proposal_schema_invalid` сохранить нарушенное правило, ID предложения A и номер опубликованной версии. |
| B допустим | Оставить B в `in_review`. |

### Перезапуск и обновление стенда

Общий стенд хранит файл SQLite в постоянном томе. При запуске сервер применяет миграции EF Core. При пустой базе и `CONFIGRELEASE_SEED=true` он создаёт начальные данные по D-01. При следующем запуске с тем же томом сервер использует сохранённые публикации, драфты, назначения и учётные данные. При изменении таблиц миграцию проверяем на копии заполненной базы.

## 5. Сценарии проверки

Сценарии проверяют тесты [ProposalDecisionTests](../../tests/ConfigRelease.Tests/ProposalDecisionTests.cs), [ProposalSubmitTests](../../tests/ConfigRelease.Tests/ProposalSubmitTests.cs) и [DatabaseTests](../../tests/ConfigRelease.Tests/DatabaseTests.cs).

| Сценарий | Что проверяем | Тест |
| --- | --- | --- |
| Отправка → апрув → чтение потребителем | Номер растёт на один. Потребитель получает полный JSON опубликованной версии. | `Submitted_draft_goes_through_approval_to_consumer` |
| Два предложения по разным полям | После обоих апрувов снимок содержит оба изменения. | `D02_P1_Disjoint_changes_survive_both_orders` |
| Поле изменили и вернули | Отметка всё равно новее базы драфта. Драфт получает `field_conflict`. | `D02_P1_Field_changed_then_restored_still_conflicts` |
| Апрув A нарушил совместимость B | Сразу после публикации A у B статус `rejected` и причина `schema_invalid`. Попытка одобрить B возвращает `409 proposal_finalized`. Предложения dev при этом не меняются. | `D02_P2_Recheck_other_drafts_against_new_snapshot` |
| Апрувера удалили до его апрува | Сервер возвращает `403`, публикация не меняется. | `D04_P4_Removed_approver_loses_both_decisions_with_same_token` |
| Перезапуск с тем же томом | Опубликовать версию, оставить другой драфт на рассмотрении, удалить одного апрувера. После перезапуска проверить номер и значения публикации, статус драфта, состав списка и историю. Прежний токен потребителя должен читать конфигурацию. | Частично: `Seed_writes_tokens_file_once_and_restart_keeps_data` проверяет список апруверов, историю и прежний токен после перезапуска. Публикацию и драфт после перезапуска тест не проверяет. |
| Сбой записи истории | Снимок, указатель, отметки, статусы и результаты пересчёта откатываются вместе. | `D02_P3_History_failure_rolls_back_whole_command` |

## 6. Связанные требования и решения

Проверка JSON и выдача текущей публикации: [SR-07](../security-requirements.md#sr-07-недопустимое-предложение-отклоняется-и-не-нарушает-работу-сервиса), [SR-08](../security-requirements.md#sr-08-сервисный-клиент-получает-только-текущую-конфигурацию-своей-пары), [T-07](../threat-model.md#t-07-затратный-json-останавливает-сервис), [T-11](../threat-model.md#t-11-сервер-апрувер-и-потребитель-по-разному-понимают-значение), [D-03](../design-decisions.md#d-03-json-проверяется-до-построения-данных-и-по-схеме-конфигурации), [D-04](../design-decisions.md#d-04-права-и-данные-объекта-берутся-из-базы). Пересчёт: [SR-06](../security-requirements.md#sr-06-публикуется-только-бесконфликтный-и-допустимый-результат-целиком-или-никак), [SR-10](../security-requirements.md#sr-10-действия-прослеживаются-история-не-стирается), [D-02](../design-decisions.md#d-02-команды-меняют-состояние-и-историю-атомарно).

## 7. Решения на ревью

1. Кто выдаёт и отзывает персональные токены общего стенда? Токены выдаются только начальными данными, API для выдачи и отзыва нет ([D-01](../design-decisions.md#d-01-отправитель-запроса-определяется-по-токену), «Ограничения и последствия»). Учебные токены из `data/seed-tokens.json` предназначены для локальной базы и тестового стенда.
2. Принято в PR #15: `int` - это `long`, `number` - `decimal`, правило `lessOrEqual` допускает только обязательные ненулевые числовые поля ([SchemaParser.cs](../../src/ConfigRelease.Api/Schema/SchemaParser.cs)).
