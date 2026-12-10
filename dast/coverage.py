"""Покрытие DAST по журналу ConfigRelease.

Читает со стандартного ввода журнал сервера (HttpLogging ASP.NET Core в консольном формате simple
или json, в том числе с префиксом `docker compose logs`) и печатает JSON: сколько запросов пришло,
сколько из них отклонено как неаутентифицированные (401), кто прошёл вход и какие коды ответов
получила каждая операция. Запросы и ответы сопоставляются по порядку, поэтому скан должен идти
в один поток.
"""
import json
import re
import sys
from collections import Counter, defaultdict
from collections.abc import Iterable, Iterator

COMPOSE_PREFIX = re.compile(r"^\S+\s+\|\s?")  # "api-1  | " из docker compose logs
AUTHENTICATED = re.compile(r"Authenticated (User|ServiceClient) (\d+)")


def message_lines(raw_lines: Iterable[str]) -> Iterator[str]:
    """Строки сообщений журнала без префикса compose; JSON-записи разворачиваются в строки Message."""
    for raw in raw_lines:
        line = COMPOSE_PREFIX.sub("", raw.rstrip("\n"), count=1)
        stripped = line.strip()
        if stripped.startswith("{"):
            try:
                entry = json.loads(stripped)
            except json.JSONDecodeError:
                yield stripped
                continue
            yield from (part.strip() for part in str(entry.get("Message", "")).splitlines())
        else:
            yield stripped


def main() -> None:
    operations: dict[str, Counter] = defaultdict(Counter)
    statuses: Counter = Counter()
    senders: Counter = Counter()
    unanswered: Counter = Counter()
    method = None
    pending: list[str] = []

    for text in message_lines(sys.stdin):
        if text.startswith("Method: "):
            method = text.removeprefix("Method: ")
        elif text.startswith("Path: ") and method:
            # Скан идёт в один поток: если у прошлого запроса не записан ответ (соединение
            # оборвано), он не должен забрать ответ следующего запроса.
            if pending:
                unanswered[pending.pop()] += 1
            pending.append(f"{method} {text.removeprefix('Path: ')}")
            method = None
        elif text.startswith("StatusCode: ") and pending:
            status = text.removeprefix("StatusCode: ")
            operations[pending.pop()][status] += 1
            statuses[status] += 1
        elif match := AUTHENTICATED.search(text):
            senders[f"{match.group(1)} {match.group(2)}"] += 1

    result = {
        "requests": sum(statuses.values()),
        "unauthenticated401": statuses.get("401", 0),
        "authenticatedSenders": dict(senders),
        "statuses": dict(sorted(statuses.items())),
        "operations": {op: dict(sorted(c.items())) for op, c in sorted(operations.items())},
        "withoutResponse": dict(sorted(unanswered.items())),
    }
    json.dump(result, sys.stdout, ensure_ascii=False, indent=2)
    sys.stdout.write("\n")


if __name__ == "__main__":
    main()
