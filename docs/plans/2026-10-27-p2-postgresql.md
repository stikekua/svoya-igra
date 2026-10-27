# P2. PostgreSQL рядом с SQL Server

Часть [роадмапа](2026-10-27-roadmap.md). Размер: L. Ветка: `dev-claude`.

| | |
|---|---|
| **Зависит от** | [P1 .NET 10](2026-10-27-p1-dotnet10.md) (жёстко) |
| **Блокирует** | [P4 вопросы из sibot](2026-10-27-p4-sibot-import.md) (жёстко: импорт читает схему бота в той же базе); перенос данных для [игры на выезде](2026-10-27-future-away-games.md) |
| **Параллельно с** | [P3 MinIO](2026-10-27-p3-minio.md): общих файлов почти нет |
| **Внешние зависимости** | инфраструктура: роль приложения и доступ к базе (см. ниже) |

**Решение Р2:** SQL Server (LocalDB, Azure SQL) и PostgreSQL оба остаются вариантами
развёртывания, провайдер выбирается настройкой.

## Схема двух провайдеров

- enum `DatabaseProvider { SqlServer, PostgreSql }` в `SvoyaIgra.Shared`.
- Ключ `Database:Provider`, по умолчанию `SqlServer`; неизвестное значение даёт понятную ошибку.
- Расширение `ConfigureDatabaseProvider(provider, connectionString)` в Dal выбирает
  `UseSqlServer` или `UseNpgsql`; поверх него `services.AddSvoyaIgraDb(config)`.
- Имена таблиц и колонок **не** переводятся в snake_case: остаются PascalCase в кавычках
  (так же устроена схема бота).
- Типы, которые различаются, выбираются флагом `isPostgreSql` в `ModelBuilderExtensions`
  (например `datetime2` против `timestamp with time zone`).

## Как это ляжет на SvoyaIgra

- Сейчас в Game, QuestionTool, MultimediaViewer и TestClient у каждого своя копия
  `SvoyaIgraDbContext`. Свести в один в Dal, все четыре регистрируют его через `AddSvoyaIgraDb`.
- `.env` задаёт и провайдер, и строку:
  `Database__Provider=PostgreSql`, `ConnectionStrings__SvoyaIgraDbContext=...`.
  Обновить `.env.example`.
- В `SvoyaIgra.DbMigrations`:
  - `QBankDbMigrationPostgreSqlContext : QBankDbMigrationContext` и
    `GameDbMigrationPostgreSqlContext : GameDbMigrationContext`;
  - фабрики к ним, читают `SvoyaIgraDbContextPostgreSql` с откатом на `SvoyaIgraDbContext`;
  - папки `Migrations/QBank.PostgreSql` и `Migrations/Game.PostgreSql`, в каждой **одна
    начальная миграция** по текущей модели. Историю SQL Server переигрывать не нужно: текущие
    миграции жёстко прописывают `nvarchar`, `nchar` и `SqlServer:Identity`;
  - `__EFMigrationsHistory` в своей схеме, как сейчас.
- Сиды (`InitialData`, «Test»/«Tema1») в Postgres не переносить: явные Id в identity-колонке
  не двигают последовательность.
- **Цена двух провайдеров:** каждое изменение модели означает две миграции, по одной на
  провайдер. Записать команды в `CLAUDE.md` и проверять обе через
  `dotnet ef migrations has-pending-model-changes`.

## Совместимость модели и запросов

Всё должно работать на обоих провайдерах.

| Проблема | Где | Решение |
|---|---|---|
| `DateTime.Now` (Kind=Local) → Npgsql отвергает для `timestamptz` | `GameService.cs:24` | `DateTime.UtcNow`; тип колонки через флаг `isPostgreSql` |
| `OrderBy(Guid.NewGuid())` | `GameService.cs:93,128,144,167,173` | `EF.Functions.Random()`, есть в обоих провайдерах |
| `Name == name` неявно регистронезависим на SQL Server, на Postgres нет | `AuthorService:38`, `TopicService:37`, `GameService` (Lang), импорт | для Postgres ICU-коллация `und-u-ks-level2` на `Name` (в ветке `isPostgreSql`); `LIKE` там не используется |
| `GetValidRoundTopics` дважды грузит всю таблицу Question | `GameService.cs:182-215` | переписать на серверный запрос; по сети до сервера это заметно |
| Singleton-VM держат scoped DbContext | все WPF `App.xaml.cs` | `IDbContextFactory<T>` и короткие контексты на операцию |

## Изменения в инфраструктуре

Делаются в репозитории инфраструктуры, по его правилам и с обратными тестами. Адреса, имена
ролей, лимиты и расписание бэкапов в этот публичный репозиторий не пишутся.

- Отдельная роль приложения: только DML на схемах `QBank` и `Game`. Миграции применяет
  отдельная роль-владелец схем.
- Роль приложения пускают только в эту базу и только из домашней сети. Обратный тест: в
  другие базы её не пускают.
- Проверить бюджет соединений сервера с учётом бота и задач бэкапа, ограничить пул
  приложения в строке подключения.
- Проверить восстановлением, что новые схемы попадают в бэкап.

## Перенос данных Azure SQL → Postgres

Когда домашняя игра переезжает на домашний Postgres.

- Разовый консольный перенос (отдельный `SvoyaIgra.DataMover` или команда в TestClient):
  читает через SQL Server-контекст, пишет через Postgres-контекст с сохранением Id, затем
  `setval` последовательностей.
- Сверка по количеству строк в каждой таблице и выборочно по содержимому.
- Azure и LocalDB продолжают работать как вариант развёртывания на SQL Server.

## Риски

- **Два провайдера** удваивают работу над каждой миграцией и требуют прогонять игру на обоих.
  Минимум: `has-pending-model-changes` по обоим контекстам в CI.
- База доступна только внутри домашней сети; наружу её не выставлять ни в каком виде.

## Готово, когда

Game проходит полный прогон и на LocalDB, и на домашнем Postgres; данные там совпадают с
Azure; роль приложения не может делать DDL (обратный тест).
