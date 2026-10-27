# TODO (необязательно)

Часть [роадмапа](2026-10-27-roadmap.md). Бывшая «Фаза 0».

| | |
|---|---|
| **Зависит от** | ничего |
| **Блокирует** | ничего; тесты и CI облегчают все фазы, особенно P2 с двумя провайдерами |

Любой пункт можно выбросить.

- [ ] Доделать и закоммитить `TopicsPreview`. В `GamePhaseEnum` сейчас `TopicsPreview = 10`
      и `Question = 10`, поэтому `IsQuestion` срабатывает и на превью тем.
- [ ] Влить `claude-code-setup` в `main` (или сразу в `dev-claude`).
- [ ] Тестовый проект `SvoyaIgra.Tests` (xUnit): `ButtonMessageDecoder`, парсеры конфигов,
      маппинг DTO. Тестов сейчас нет совсем.
- [ ] Интеграционные тесты Dal на обоих провайдерах (LocalDB и тестовая база на домашнем Postgres или
      Testcontainers), когда будет P2.
- [ ] GitHub Actions на `windows-latest`: `dotnet build` и `dotnet test`. Репозиторий
      публичный, Actions бесплатны, секреты не нужны.
