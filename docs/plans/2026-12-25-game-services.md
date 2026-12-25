# Errors, players and windows out of GameViewModel (step 2 of 3)

**Goal:** `GameViewModel` decides and notifies; it no longer shows message boxes, plays files or opens windows. An error in the
middle of a game no longer stops the host with a box, and one that nobody expected no longer closes the game.

**Before:** step 1 (`2026-12-25-game-rules.md`), done. **After:** step 3, the view model in parts (round, final, buttons).

## What is there today (measured 2026-12-25)

| | Uses | Lines |
|---|---|---|
| "Some problem in <method>" around a whole method | 34 in `GameViewModel`, 11 in `QuestionsSetupViewModel` | about 400 |
| `MediaElement`: five properties, five commands, play, stop, the second try, intros | 99 | about 250 |
| The view of a question made by the view model (`CurrentUc`) | 6 | about 30 |
| The play screen window and the setup window | 28 | about 90 |

There is **no handler for an unexpected error**: outside of those 45 methods (a command of a later file, a timer, `async void`)
an exception closes the game. Inside of them a modal box stops the host in the middle of a question and says nothing in the log.

## Decision: how an error is shown

A line in the game log (and so in the log file) and a **red strip at the bottom of the cockpit** with the text and ✕. Not modal: the
game goes on, the keys work. The same error again within ten seconds only counts up, so a timer cannot flood it. The players see
nothing. Questions with an answer (yes / no) and the note that the results cannot be written stay boxes.

## Steps

Each is a commit of its own; the game works after every one.

### 1. Errors in one place: `IHostMessages`

```csharp
public interface IHostMessages
{
    void Error(string what, Exception e);          // the strip and the log
    bool Confirm(string question, string title);   // the two yes / no boxes
}
```

- `App.DispatcherUnhandledException` reports there and marks the error handled; so do commands, timers and `async void`.
- The 45 `try` blocks go. A guard stays where the rest must still happen after a failure: `GamePhaseUpdate` (the phase has already
  changed), `StopMediaInQustionMethod`, and the messages of the button server, which come on another thread.
- `GameSmoke`: an error reported to `IHostMessages` is a failure of the run, as a box is today; boxes are still looked for.

Tests: the same error twice is one line with a count, another one replaces it, ✕ empties it (the class behind the strip has no WPF:
`SvoyaIgra.Shared/ErrorStrip`, with the time given from outside). Smoke: a check that throws in a command and in a timer: the game goes on,
the strip shows it. Parts: `setup`, `board`.

### 2. Players: `IPlayScreenMedia`

```csharp
public enum MediaRole { Intro, Special, Music, Video, Answer }

public interface IPlayScreenMedia
{
    void Play(MediaRole role, string path);        // without a play screen: a line in the log, nothing else
    void Stop(params MediaRole[] roles);           // none = all, and the music of the final
    void PlayFinalMusic();
    event Action<MediaRole, string>? GaveUp;       // could not be played after the second try
}
```

- `PlayScreenMedia` (Game/Services, WPF) holds the elements, the second try and what should be playing now. An element that comes
  later (a play screen opened during an intro) plays it; that rule is in one place instead of two.
- The views name their role, `play:Media.Role="Intro"`, instead of five commands and five triggers with a `MediaElement` as parameter.
- `GameSmoke` asks the service for the element of a role instead of five properties (24 places).

Parts: `rounds`, `specials`, and the themes (all intros, answers, damaged files, the closed play screen).

### 3. The view of a question by its type

`QuestionPlaceHolder` chooses the view by `CurrentQuestion.QuestionType`; `CurrentUc` and the six `new …Question()` go.
Careful: today every question gets a new view, and with it a new player. A view that stays must not start with the sound, the
picture or the options of the question before: the check opens two questions of the same type one after the other, for every type.
Parts: `board`, `rounds`.

### 4. Windows: `IGameWindows`

```csharp
public interface IGameWindows
{
    bool IsPlayScreenOpen { get; }
    event Action? PlayScreenChanged;
    void OpenPlayScreen();
    void ClosePlayScreen();
    void LockPlayScreen(bool locked);
    void ShowQuestionsSetup();
}
```

`WindowLocator` leaves the view models. Part: `setup`, and the themes.

### 5. Close

`CLAUDE.md`, the numbers into this file, one full run.

## What stays for step 3, on purpose

- Pictures (`BitmapImage`): loading one is also the check that it is not damaged; it moves together with the question's own view model.
- Timers and the dispatcher: they belong to the round and the final.
- The button connection (`WS`): the hub's status and false starts (branch `dev-buttons`) come there first.

So after this step `GameViewModel` still cannot be tested without WPF. That is what step 3 is for. (Wrong: it can, see
`2026-12-25-game-viewmodels.md`.)

## Checking

As in step 1: per step its tests and the parts named above, once, all of them at the same time; the full run once at the end; a failure
is explained before anything runs again.

## Done (2026-12-25)

All five steps. `GameViewModel` went from 3309 to 2745 lines, `QuestionsSetupViewModel` from 1657 to 1209: most of that was the old
question editor, seven commands without a view, which went first (its own commit). Differences from the steps above: `IPlayScreenMedia`
also has `Clear` (a view that stays for the next question must not keep the file) and `Release`, and says its log lines itself;
`IGameWindows` also closes the app. WPF stops a `DispatcherTimer` whose tick fails, so a failing timer is reported once.

## What it gives

`GameViewModel` from 3309 to about 2700 lines (300 of the boxes, 200 of the players, 100 of views and windows; the calls that replace
them are counted in), `QuestionsSetupViewModel` about 100 fewer. About 300 new lines in four small classes with one job each.
