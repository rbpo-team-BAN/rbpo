# Вклад участников

## M1

| Результат | Вклад | Проверяемый след |
| --- | --- | --- |
| Основа API и локальный запуск | Создал проект ASP.NET Core API с `GET /health` и описал в паспорте сборку и запуск. | [PR 1](https://github.com/rbpo-team-BAN/rbpo/pull/1), [раздел 10 паспорта](PROJECT.md#10-локальный-запуск) |
| Модель угроз и проектные решения | Написал модель угроз T-01–T-10 с границами доверия и приоритетным набором, решения D-01–D-04 с будущими проверками. | [PR 4](https://github.com/rbpo-team-BAN/rbpo/pull/4), [модель угроз](docs/threat-model.md), [проектные решения](docs/design-decisions.md) |
| Анализ повышенного уровня EK1 | Разобрал контрпример со связанными полями (T-10) и сравнил два момента проверки ожидающих предложений. | [PR 10](https://github.com/rbpo-team-BAN/rbpo/pull/10), [анализ](docs/advanced-analysis.md) |
| CI и Docker-стенд | Собрал образ и стенд Compose. Настроил в CI сборку и тесты, Semgrep, Gitleaks, SBOM, SCA и скан образа. Вынес начальные значения в файлы `seed/`. | [PR 16](https://github.com/rbpo-team-BAN/rbpo/pull/16), [ci.yml](.github/workflows/ci.yml) |
| Цепочки AVC-01 и AVC-02, условия допуска | Разобрал сигналы Semgrep (F-01, F-02). На контрпримере показал, что Gitleaks не находит токены проекта (F-03), добавил правило и проверил его повторным прогоном. Записал условия допуска G-01–G-05. | [PR 17](https://github.com/rbpo-team-BAN/rbpo/pull/17), [AVC-01](docs/findings-register.md#avc-01-semgrep-и-загрузка-начальных-данных), [AVC-02](docs/findings-register.md#avc-02-gitleaks-и-формат-токенов-configrelease), [решение о выпуске](docs/release-decision.md) |
| O4 и цепочка D-01-P2 | Реализовал отправку предложения (O4) и тесты D-01-P2, D-03-P1, D-03-P2, D-02-P3. Подтвердил свойство: автор предложения берётся из токена, контрольная сборка без запрета лишних полей тест не проходит. | [PR 21](https://github.com/rbpo-team-BAN/rbpo/pull/21), [цепочка](docs/submit-author.md) |

## M2

| Результат | Вклад | Проверяемый след |
| --- | --- | --- |
| Граница продукта и правила предложений | Определил в паспорте роли, границу продукта и правила предложений: базовая версия, `old`/`new`, неизменяемость, конфликты по полям, атомарное применение. | [PR 2](https://github.com/rbpo-team-BAN/rbpo/pull/2), [паспорт](PROJECT.md#2-граница-продукта) |
| Независимые драфты | Уточнил SR-06 и D-02: предложения по разным полям применяются в любом порядке. Добавил проверку обратного порядка апрувов. | [PR 8](https://github.com/rbpo-team-BAN/rbpo/pull/8), [D-02-P1](docs/design-decisions.md#d-02-p1-одновременные-апрувы-и-возврат-значения) |
| Архитектура и зависимости | Написал RFC 0001: модель данных, контракт HTTP API, пересчёт ожидающих предложений. Описал выбор версий зависимостей. | [PR 14](https://github.com/rbpo-team-BAN/rbpo/pull/14), [RFC 0001](docs/rfcs/0001-configrelease-architecture.md), [PR 18](https://github.com/rbpo-team-BAN/rbpo/pull/18), [зависимости](docs/dependencies-ek3.md) |
| O5, O6, O11 и цепочка SR-04 | Реализовал апрув, отклонение и отзыв в одной транзакции с пересчётом ожидающих предложений, тесты D-02 и D-04. Подтвердил свойство: в prod автор не одобряет своё предложение, даже администратор. | [PR 19](https://github.com/rbpo-team-BAN/rbpo/pull/19), [цепочка](docs/prod-self-approval.md) |
| Цепочка AVC-03 | Разобрал Critical и High в runtime и пакетах образа (F-04, F-05), обновил runtime и системные пакеты, повторный скан дал 0 High/Critical. Описал границу SCA и SBOM (F-06). | [PR 19](https://github.com/rbpo-team-BAN/rbpo/pull/19), [AVC-03](docs/findings-register.md#avc-03-проверка-состава-и-исправления-runtime) |
| Повышенный уровень EK3 | Проверил запуск из свежего клона. Контрольной сборкой без `BEGIN IMMEDIATE` проверил, какие гонки замечают тесты (F-11). Сравнил два правила апрува на примерах конкурирующих драфтов. | [PR 22](https://github.com/rbpo-team-BAN/rbpo/pull/22), [F-11](docs/findings-register.md#f-11-что-подтверждают-тесты-одновременных-решений), [PR 23](https://github.com/rbpo-team-BAN/rbpo/pull/23), [разбор EK3](docs/bonus.md) |

## M3

| Результат | Вклад | Проверяемый след |
| --- | --- | --- |
| Требования безопасности | Составил таблицу операций и SR-01–SR-10 с критериями приёмки. Дал редакторам и апруверам право видеть список апруверов своей конфигурации. | [PR 3](https://github.com/rbpo-team-BAN/rbpo/pull/3), [PR 5](https://github.com/rbpo-team-BAN/rbpo/pull/5), [требования](docs/security-requirements.md) |
| T-11, отзыв предложения и автоотклонение | Добавил угрозу T-11: сервер, апрувер и потребитель по-разному понимают значение. Ввёл отзыв предложения автором (O11, SR-11, T-12) и автоотклонение при конфликте. | [PR 6](https://github.com/rbpo-team-BAN/rbpo/pull/6), [PR 7](https://github.com/rbpo-team-BAN/rbpo/pull/7), [SR-11](docs/security-requirements.md#sr-11-отозвать-предложение-может-только-его-автор-пока-оно-на-рассмотрении) |
| Основа реализации | Реализовал базу и учебные данные, вход по токену (D-01), правила доступа (D-04), чтение JSON-тела, проверку схемы и операции O1–O3, O7–O10 с тестами. | [PR 15](https://github.com/rbpo-team-BAN/rbpo/pull/15), [Access.cs](src/ConfigRelease.Api/Auth/Access.cs), [Endpoints](src/ConfigRelease.Api/Endpoints) |
| Цепочка AVC-04 | Настроил ZAP под токенами трёх ролей и задачу `dast` в CI. Нашёл, что первые прогоны шли без входа, и добавил проверку покрытия (F-08). Добавил сценарий самоапрува и сверку токенов в отчётах (F-10). | [PR 20](https://github.com/rbpo-team-BAN/rbpo/pull/20), [AVC-04](docs/findings-register.md#avc-04-dast-zap-под-токенами-ролей) |
| Цепочка D-04-P1 и индекс свидетельств | Подтвердил свойство: объект ищется по ID вместе с доступной парой, контрольная сборка без фильтра пары тест не проходит. Собрал индекс свидетельств. | [PR 20](https://github.com/rbpo-team-BAN/rbpo/pull/20), [цепочка](docs/pair-isolation.md), [индекс](docs/evidence-index.md) |
