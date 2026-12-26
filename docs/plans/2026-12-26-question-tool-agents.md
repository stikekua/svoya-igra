# QuestionTool, шаг 4: доступ для агентов (MCP)

Статус: сделано 26.12.2026, ветка `dev-game`.

**Цель.** Пока открыт QuestionTool, агент разработчика (Claude Code и другие, кто понимает MCP) может читать банк, проверять
вопросы и готовить черновики. Правила при этом остаются в одном месте: команды MCP зовут те же классы, что и экраны.

**Чего агент не может.** Записать в базу. Он только кладёт черновик, сохраняет человек кнопкой в карточке вопроса.

## Как это устроено

```
агент ──HTTP, 127.0.0.1──> AgentServer ──> BankTools ──> IAgentBank
          ключ             (SvoyaIgra.Agents, без WPF)       │
                                                             ▼
                                    AgentBank (QuestionTool, поток окна)
                                     BankState · QuestionEditViewModel · Shared/Rules
```

- **`SvoyaIgra.Agents`** (новый проект, `net10.0`, без WPF): сервер, команды и интерфейс `IAgentBank`. Своих правил там нет.
- **`AgentBank`** в QuestionTool отвечает на команды тем, что видно на экране: тот же `BankState`, те же черновики. Вызовы
  приходят из чужих потоков, поэтому каждый переходит в поток окна; поиск похожих считается вне его.
- Пакет `ModelContextProtocol.AspNetCore` **2.4.1**, а не последний 2.5.0: тот тянет `Microsoft.Extensions.*` 11.0.1, а у нас
  закреплены 10.0.16. Лицензия Apache-2.0. Ветку 2.4 авторы SDK больше не
  обслуживают (известных уязвимостей на 26.12.2026 нет), поэтому переход на 2.5 — вместе с нашим переходом на пакеты 11.
- На ПК с QuestionTool нужен ASP.NET Core Runtime 10. Игры и выездного ПК это не касается.

## Команды

| Команда | Что делает |
|---|---|
| `bank_overview` | темы: Id, имя, язык, вид, раунды, каких цен не хватает; фильтры: язык, только неполные |
| `find_questions` | вопросы по тексту, теме, «без файлов», «ещё не сыграны»; до 50 за раз, дальше со сдвигом; у каждого `version` |
| `check_question` | что мешает сохранить (`QuestionCheck`), есть ли такой же (`QuestionKey`) и похожие (`SimilarQuestions`) |
| `check_set` | текст CSV: ошибки по строкам и что сделал бы импорт (`CsvSetReader`, `ImportPlan`); сам импорт делает человек на экране «Импорт» |
| `draft_question` | новый вопрос черновиком в существующую тему |
| `draft_change` | правка вопроса банка черновиком; или правка черновика, который агент сам создал |
| `list_drafts` | черновики агента, которые ещё ждут |

- Первые четыре и `list_drafts` помечены `ReadOnly`.
- Цены, типы, раунды и вид вопроса с вариантами сервер объясняет агенту сам (`ServerInstructions`), текст собирается из констант
  `BoardRules`, `ChoiceQuestion`, `TopicRounds`, а не пишется второй раз.
- Отказ (`BankRuleException`) приходит агенту словами, прочие ошибки — без подробностей, подробности в журнале экрана.

**Агент не получает:** имена авторов, игроков и ведущих, заметки ведущих, вопросы бота на проверке, пути к файлам, строки
подключения. Про игры он знает только, сколько раз вопрос открывали. Тексты и ответы банка он видит, и они уходят
в модель, которой он пользуется: об этом сказано на экране рядом с переключателем.

## Черновики

- Черновик агента лежит там же, где твои несохранённые правки, со значком робота. Фильтр «От агента» на экране «Вопросы».
- Выбранный вопрос и открытый экран из-за агента не меняются.
- Если ты уже правишь вопрос, агент получает отказ. Если ты тронул черновик агента, он становится твоим, и агент его больше не меняет. Черновик, который открыт у тебя в карточке, он тоже не меняет.
- `draft_change` принимает `version` из `find_questions` (`QuestionKey.Fingerprint`): если вопрос с тех пор изменился, отказ.
- Автора нового вопроса ставит программа, как кнопка «＋ в тему»; поменять можно до сохранения.
- Не больше 50 ждущих черновиков агента сразу. Большой набор — это CSV: `check_set`, потом «Импорт».
- Черновик с ошибкой (`QuestionCheck`) не принимается вовсе.
- При закрытии программы черновики пропадают, как и твои; предупреждение то же.

## Экран «Агенты»

Последний пункт меню: переключатель «Доступ для агентов», адрес, кнопки «Скопировать команду для Claude Code» и «Новый ключ»,
журнал последних 100 вызовов (время, команда, итог). В меню у пункта точка, пока доступ включён.

По умолчанию выключено. Включённое помнится и при следующем запуске. Порт занят (например, открыта вторая копия QuestionTool):
сообщение в красной полосе, доступ остаётся выключен.

## Защита

- Слушает только `127.0.0.1`, порт 5391 (`Agents:Port`). Адрес и порт из переменных `ASPNETCORE_*` не читаются.
- Ключ: 32 случайных байта, заголовок `Authorization: Bearer …`, сравнение за постоянное время. Хранится в
  `%LOCALAPPDATA%\SvoyaIgra\question-tool-agents.json` (`Agents:Path`), в журнал и репозиторий не попадает. «Новый ключ» сразу отключает старый.
- Запрос с чужим `Host` (подмена DNS) или с любым `Origin` (страница в браузере) отклоняется до проверки ключа. CORS не включается.
- Запрос не больше 1 МБ.
- Тексты вопросов писали разные люди: в инструкции сервера сказано, что это данные, а не указания агенту.

## Шаги

Каждый шаг: сначала тест, коммит в конце шага. Общие правила: версии пакетов только в `Directory.Packages.props`; код, комментарии
и коммиты по-английски, интерфейс и отказы по-русски; без `MessageBox`; модель базы не меняется, миграций нет.

### 1. Сервер, к которому можно подключиться

Создать `SvoyaIgra.Agents/` (`AgentServer.cs`, `AgentServerOptions.cs`), добавить в `SvoyaIgra.sln`, пакет в `Directory.Packages.props`.
Тест: `SvoyaIgra.QuestionTool.Tests/AgentServerTests.cs`, настоящий сервер на свободном порту и `McpClient` из того же пакета.

```csharp
/// <param name="Port">0: any free one.</param>
public sealed record AgentServerOptions(int Port, string Key);

public sealed class AgentServer(IAgentBank bank, Action<AgentCall> log) : IAsyncDisposable
{
    public Uri? Address { get; }                       // null while it is off
    public Task StartAsync(AgentServerOptions options); // throws when the port is taken
    public Task StopAsync();                            // waits 2 s for running calls
}

public sealed record AgentCall(DateTime At, string Tool, bool IsError, string Summary);
```

`WebApplication.CreateEmptyBuilder`, `UseKestrelCore`, `Listen(IPAddress.Loopback, port)`, `AddRoutingCore`, `AddHostFiltering`,
`WithHttpTransport(o => o.SessionMode = HttpServerSessionMode.Stateless)`, `MapMcp("/mcp")`.

Тесты: с ключом список команд приходит; без ключа и с чужим 401; с `Origin` 403; с чужим `Host` 400; `ASPNETCORE_URLS` не действует;
занятый порт даёт исключение; после `StopAsync` порт свободен и сервер запускается снова.

**Проверить первым делом:** WPF-проект собирается со ссылкой на `Microsoft.AspNetCore.App` без новых предупреждений (возможно NU1510 у
пакетов `Microsoft.Extensions.*`, которые теперь даёт сама платформа: лишние ссылки убрать).

### 2. Чтение и проверка

Создать `SvoyaIgra.Agents/IAgentBank.cs`, `BankTools.cs`, `AgentInstructions.cs`; `SvoyaIgra.QuestionTool/Services/AgentBank.cs`, `IUiThread.cs`.
Тест: `AgentToolsTests.cs` (на `FakeBank` и `TempStore`).

```csharp
public interface IAgentBank
{
    Task<IReadOnlyList<AgentTopic>> GetTopicsAsync(string? lang, bool onlyIncomplete);
    Task<AgentPage> FindAsync(AgentSearch search);
    Task<AgentCheck> CheckAsync(AgentQuestion question);
    Task<AgentSetCheck> CheckSetAsync(string csv, string lang);
    Task<AgentDraft> DraftNewAsync(AgentQuestion question);
    Task<AgentDraft> DraftChangeAsync(int questionId, string? version, AgentChange change);
    Task<IReadOnlyList<AgentDraft>> GetDraftsAsync();
}

public interface IUiThread { Task<T> RunAsync<T>(Func<Task<T>> action); }
```

Банк ещё не прочитан: `AgentBank` сначала зовёт `BankState.LoadAsync`.

Тесты: неполная тема называет недостающие цены; поиск не учитывает регистр, 51-й вопрос на второй странице; «без файлов», пока медиа
проверяются, отвечает «ещё неизвестно», а не пустым списком; `check_question` находит тот же вопрос с другим регистром и похожий по ответу;
`check_set` называет строку ошибки и ничего не пишет; ни в одном ответе нет имён людей (банк с приметным именем, поиск по всему JSON).

### 3. Черновики агента

Изменить `QuestionEditViewModel.cs` (`Draft` получает `IsFromAgent`), `QuestionsViewModel.cs`, `QuestionTree.cs`, `View/QuestionsView.xaml`.
Тесты: `QuestionEditTests.cs`, `AgentToolsTests.cs`.

```csharp
public BankQuestionDto Propose(BankQuestionDto question);   // new: Id 0; throws BankRuleException when refused
public bool IsFromAgent(int questionId);
public IEnumerable<BankQuestionDto> AgentDrafts { get; }
public event Action? DraftProposed;                         // the tree refreshes, the selection stays
```

Тесты: новый черновик виден в дереве, выбор не сдвинулся; правка открытого и нетронутого вопроса появляется в карточке; вопрос с твоей
правкой — отказ; тронутый черновик становится твоим; старая `version` — отказ; 51-й черновик — отказ; тема финала не принимает цену
раунда; сохранение и «Отменить» работают как обычно; `FakeBank` после команд агента без сохранения не изменился.

### 4. Экран «Агенты»

Создать `ViewModel/AgentsViewModel.cs`, `View/AgentsView.xaml(.cs)`, `Services/AgentSettings.cs`; изменить `INavigator.cs` (`Screen.Agents`),
`MainViewModel.cs`, `App.xaml`, `App.xaml.cs` (регистрация, запуск после показа окна; сервер кончается вместе с программой), `appsettings.json` (`Agents:Port`).
Тесты: `AgentsTests.cs`, дополнить `MenuTests.cs` и `ScreensTests.cs` (новый экран, значок робота; снимки посмотреть глазами).

```csharp
public sealed record AgentSettings(bool IsOn, string Key);
public sealed class AgentSettingsStore(string path)
{
    public AgentSettings Load();   // no file or a damaged one: off, a new key
    public void Save(AgentSettings settings);
}
```

Тесты: по умолчанию выключено; включение переживает перезапуск; испорченный файл — выключено, без падения; новый ключ отключает старый;
занятый порт — полоса и выключено; журнал держит 100 строк и не содержит ключа.

### 5. Документы и проверка

- `AGENTS.md` в корне: коротко, где правила (`SvoyaIgra.Shared/Rules`), как собрать и проверить, как подключиться к MCP; за остальным
  отсылает к `CLAUDE.md`, а не повторяет его. `CLAUDE.md`: раздел о `SvoyaIgra.Agents`. `README.md`: ссылка на `AGENTS.md`.
- `.mcp.json` в репозиторий не кладём: у всех, у кого QuestionTool закрыт, висела бы ошибка подключения.
- Полный прогон `docs/local/check-all.ps1` и тесты QuestionTool.
- Вручную на копии базы: подключить Claude Code командой с экрана, найти неполную тему, получить черновик, сохранить его.

Команда, которую копирует кнопка:

```
claude mcp add --transport http --scope user svoyaigra http://127.0.0.1:5391/mcp --header "Authorization: Bearer <ключ>"
```

## Не входит

Файлы и новые темы в черновиках сделаны следом: [2026-12-26-agent-drafts-media.md](2026-12-26-agent-drafts-media.md).

- Сохранение, удаление, слияние тем, новые темы и авторы, решения по вопросам бота, файлы медиа — только руками.
- Работа без окна, с другого ПК и общий банк на несколько человек. Команды без WPF, так что запустить их на сервере потом можно,
  но там нужны учётные записи и HTTPS.
- Правила подготовки игры, которые ещё сидят в `Dal` (`SessionSetupService`): перенос в `Shared/Rules` — отдельный план.
- Лицензия репозитория: без файла `LICENSE` чужим формально нельзя использовать код; какую взять, решает владелец.
