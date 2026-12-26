# AGENTS.md

"Svoya Igra" (Своя игра, a Jeopardy-style quiz show): WPF apps for Windows in `SvoyaIgra/` (.NET 10) and ESP8266 buzzer firmware in `Buttons/`.

**Read [CLAUDE.md](CLAUDE.md) before you change anything**: commands, architecture and conventions are there, for every agent. This page only says where to begin.

## Where the rules are

The rules of the game and of the question bank exist once, as classes without WPF and without a database, in `SvoyaIgra/SvoyaIgra.Shared/Rules`: sizes and prices of the board, phases, bids, the final, which topic fits which round, what keeps a question from being stored, when two questions are the same. Use them from any .NET project by a reference to `SvoyaIgra.Shared`. A new or changed rule goes there with its test, not into a view model, a service or an MCP command. What needs the database (preparing a game) is in `SvoyaIgra.Dal/Services`.

## Build and test

```bash
dotnet build SvoyaIgra/SvoyaIgra.sln
dotnet test SvoyaIgra/SvoyaIgra.Game.Tests           # the game, no window, no database
dotnet test SvoyaIgra/SvoyaIgra.QuestionTool.Tests   # the question tool, no database
dotnet test SvoyaIgra/SvoyaIgra.Tests                # needs LocalDB and Docker
```

## The question bank over MCP

While the Question tool is open, an agent on the same PC can search the bank, check questions and CSV sets, and leave drafts, with pictures, sounds and videos and in topics the bank does not have yet. It cannot write to the bank: the user saves the drafts.

1. Start `SvoyaIgra.QuestionTool` and turn the access on at the screen «Агенты».
2. Press «Скопировать команду для Claude Code» and run the command in a terminal. Another MCP client needs the same two things from it: the address (Streamable HTTP) and the header `Authorization: Bearer <key>`.

With «Открыть вопросы бота» on the same screen an agent also checks the questions people sent to the Telegram bot and advises the reviewer (in Claude Code the prompt `check_submissions`). It has to look the facts up on the web; the program opens the pages it names and looks for its quotes.

The key belongs to one user on one PC. Do not write it into a file of this repository, which is public.
