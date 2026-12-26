# The rounds a topic is for

In sibot an author says which round a topic is for (`Topics.Difficulty`, 1 to 3). The bank of the game knows only "round topic" or
"final topic", so an easy topic can come up in round 3.

## The values

| In the window | `TopicRounds` | In the database |
|---|---|---|
| any | `Any` | 0 |
| 1 | `First` | 1 |
| 2 | `Second` | 2 |
| 3 | `Third` | 3 |
| 1, 2 | `FirstOrSecond` | 12 |
| 2, 3 | `SecondOrThird` | 23 |

One enum in `Shared/Entities`; its numbers are the digits of the rounds, so a value in the database or in a CSV can be read without a
table. Every topic of today is `Any`, and so is a final topic. Other numbers are refused: 123 is `Any`, 13 is a typing error.

## Decided (2026-12-26)

- **Filling the board is strict.** A row gets only a topic that is for its round. Too few of them: the row stays empty and the Check step says
  so, as today.
- **By hand everything goes.** The list of topics shows the rounds, those for this round first. A topic in another round is a warning in the
  Check step, not an error; the same after Move to round.
- **A Cat** takes its question from any topic, whatever its rounds.
- **Topics already on a board stay** when their rounds change.

## Steps

Each a commit of its own, tests first.

### 1. The enum `TopicRounds` and its rule, `Shared/Rules/TopicRoundRules`

- `Fits(rounds, round)`.
- `Assign(rows, topics)`: which topic goes to which row. Taking them one after another is not enough: a `12` may take the last place of
  round 1 while round 2 has nothing else. So as many rows are filled as the topics allow, and which topics is random (a
  matching with topics in random order; 18 rows, no library needed).

Tests: every value in every round; the numbers of the enum; `12` gives way to `1`; nothing for a round leaves its rows empty and the others full; topics
without rounds behave as today.

### 2. The bank: `Topic.Rounds`

- The number of the enum, not null, 0 by default (so an older version can still add topics), in `AddQBankModel`; one migration for SQL Server and one for PostgreSQL, and `generate-sql.sh`.
- `TopicDto`, `ITopicService.CreateTopicAsync` and a new `SetRoundsAsync(topicId, rounds)`, which refuses a number
  that is none of the enum, and a final topic.
- `DatabaseCopier`: the hash of the table includes it, or a lost value would not be noticed.

### 3. The setup

- `FillRandomAsync` through `Assign`: also when only the empty rows are filled.
- `TopicOptionDto` carries the rounds; `GetTopicOptionsAsync` puts those for this round first, then by name.
- `CheckAsync`: "Films is for round 1, not 3".
- Tests on both providers.

### 4. The window (Question setup, step Board)

- The topic panel: the rounds of the selected topic, in a list made from the enum (any; 1; 1, 2; 2; 2, 3; 3). It changes the bank, not only this game,
  and says so.
- The same list on every row of "Replace the whole topic with": this is where the topics that are not on the board get their rounds.
- Not in an away game: it has no bank.

### 5. The CSV import

An optional column `Rounds` (`Round` is taken: 1 is a round topic, 2 a final one). It has the same numbers; empty is
`Any`. Files without it are read as before. A wrong value stops
the import before anything is written, with the name of the topic. An existing topic is skipped, as today, and keeps its rounds.

### 6. Close

`CLAUDE.md`, the mapping in `2026-10-27-p4-sibot-import.md` (`Topics.Difficulty` 1 to 3 becomes the same number in `Rounds`), one full run.

## Done (2026-12-26)

All steps. The random fill is compared with every possible board on 300 made-up banks: none can be fuller. The import had no tests; it has them
now. The box of the rounds does not follow the mouse wheel while it is closed: scrolling the list would change the bank.

## Before the new version is started

The database needs the new column, or the setup cannot read the topics. Once per database, from `SvoyaIgra/SvoyaIgra.DbMigrations`:

```
dotnet ef database update --context QBankDbMigrationContext
```

It only adds a column with 0 in it: nothing in the bank changes, and the version before it still works with the database. The check script has to
migrate its copy of the database too.

An away PC has no database and needs nothing.

## Not in it

- The import from sibot itself (`2026-10-27-p4-sibot-import.md`). It will find the field ready.
- Rounds for single questions: their level 1 to 5 is that already.
- The old random `GameService`: only `TestClient` uses it.
