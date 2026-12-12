# CohBoardGame

C# model of the Company of Heroes Board Game (`src/CohBoardGame.Model`), a Blazor WebAssembly table companion
(`src/CohBoardGame.Viewer`), a heuristic AI (`src/CohBoardGame.Ai`, model only, headless) with a console runner
(`src/CohBoardGame.Arena`), a relay for games over the internet (`src/CohBoardGame.Server`), and tests (`tests/`).
See README.md for the layout.

- **Rules**: `docs/RULES.md` is the source of truth for game rules, the owner's rulings and what is implemented. Read
  the relevant section before changing rules code, and update it (status and code reference) when you change a rule.
- **Semi-sandbox**: actions follow the rules, but the player can always place, move or adjust things by hand, and
  stockpiles may go negative.
- **If in doubt, let the user resolve**: when the model can't know an outcome, leave it pending and give the player a
  choice. Don't guess and silently change the board.
- **Every change is a logged action**: the viewer never mutates `Game`/`GameState` directly. A new kind of change gets
  a `GameAction` record in `Log/GameAction.cs` (with a `[JsonDerivedType]` name, which must never be renamed: saved
  games use it) and is applied through `GameHistory.Do`. Everything the player chooses goes into the action, so
  replaying is exact.
- **Board data** (`Content/*`) is transcribed from printed Building Boards; mark guesses `UNVERIFIED` and ask.
- **Online play** (docs/MULTIPLAYER.md): the relay must not reference the model or learn the rules, so it never needs
  updating with the viewer. Bump `GameVersion.Protocol` when what viewers send each other changes (the rules part of
  the version is a hash the build works out).
- **AI** code depends only on the model. It plays through the same `GameAction`s as people, so its games replay in the
  viewer. Its numbers live in `AiWeights`; prefer adding a weight to hard-coding a constant.
- Run `dotnet test` before finishing; model rules get xunit tests, viewer flows get bUnit tests. After changing rules
  or the AI, play a few arena games (`dotnet run --project src/CohBoardGame.Arena -c Release -- play --games 4`) and
  check the summary for crashes, refused actions and replay mismatches.
