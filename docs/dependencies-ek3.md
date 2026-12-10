# Зависимости ConfigRelease

API и тесты собираются под `net10.0`. Для сервера выбрана ветка .NET 10 с длительной поддержкой. На 10 декабря 2026 года её текущий патч — 10.0.16. [Сроки поддержки и версии .NET](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core)

| Прямая зависимость | Версия | Почему эта версия |
| --- | --- | --- |
| Microsoft.AspNetCore.OpenApi | 10.0.16 | Генерирует описание HTTP API. Пакет ветки 10 поддерживает целевую платформу API. Для него закреплён патч 10.0.16. |
| Microsoft.EntityFrameworkCore.Sqlite | 10.0.16 | Провайдер SQLite для слоя хранения. Выбран стабильный патч EF Core 10 для проекта под .NET 10. |
| Microsoft.EntityFrameworkCore.Design | 10.0.16 | При создании миграций инструменты EF работают с той же версией модели, что и провайдер SQLite. Поэтому версии двух пакетов совпадают. |
| dotnet-ef | 10.0.16 | Команда создания миграций закреплена на той же версии, что и Design. Разработчики запускают один и тот же инструмент после `dotnet tool restore`. |
| Microsoft.AspNetCore.Mvc.Testing | 10.0.16 | Поднимает API для интеграционных тестов. Версия тестового хоста соответствует ветке ASP.NET Core 10, под которую собран API. |
| xunit.v3 | 4.0.4 | На 10 декабря это последний стабильный релиз пакета. Он поддерживает `net10.0` и Microsoft.Testing.Platform, через которую проект запускает тесты. [Версии xUnit в NuGet](https://www.nuget.org/packages/xunit.v3/4.0.4#versions-body-tab) |

Версии объявлены в [проекте API](../src/ConfigRelease.Api/ConfigRelease.Api.csproj), [проекте тестов](../tests/ConfigRelease.Tests/ConfigRelease.Tests.csproj) и [манифесте инструментов](../dotnet-tools.json). Остальные пакеты NuGet подтягивает по требованиям этих зависимостей. Точные версии после разрешения зависимостей сохранены в lock-файлах [API](../src/ConfigRelease.Api/packages.lock.json) и [тестов](../tests/ConfigRelease.Tests/packages.lock.json).

## Сборка и запуск

- **SDK 10.0.401** закреплён в [CI](../.github/workflows/ci.yml) и [сборочном образе](../Dockerfile), чтобы компилятор в обеих сборках совпадал. В [global.json](../global.json) указана нижняя граница 10.0.100. Политика `latestFeature` разрешает использовать установленный SDK 10.0.401.
- **ASP.NET Core Runtime 10.0.16** закреплён в финальном образе по тегу и digest. Именно эта версия запускает сервер. Обновление NuGet-пакетов в проекте не меняет версию среды в образе. [Dockerfile](../Dockerfile)
