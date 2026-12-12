# Playing over the internet

Two people play one game, each on their own device. The viewer stays a static site; the game goes through the
**relay** (`src/CohBoardGame.Server`), a small ASP.NET Core app that keeps each game's entries in order and passes
them on. The relay knows nothing of the rules and trusts its players: it never needs to change when the viewer does.
Games against the computer, at the table (hot seat) and in the sandbox never contact it, except that a finished game
on one device is sent to it in the background, for the record (any failure is ignored).

```bash
dotnet run --project src/CohBoardGame.Server     # http://localhost:5390, keeps its files in src/CohBoardGame.Server/data
```

It runs at `https://relay.302.name` from a Docker image behind nginx and certbot: deploy/relay/README.md. The viewer
finds it in `wwwroot/appsettings.json` (`"Relay"`; edit the deployed file to move it, no rebuild needed), and under
`dotnet run` in `appsettings.Development.json` (the local one above). On the relay, `Relay:AllowedOrigins` (appsettings or the
environment, `Relay__AllowedOrigins__0=https://…`) lists the sites the viewer is served from; `*` allows any.
`Relay:StoragePath` is where games and replays are kept.

## In the viewer

- **Invite** is a third choice for a team's player on the setup screen, beside Human and Computer: someone else plays
  that team, and this device the other. **Play online** makes the game on the relay and opens the board with the
  link to send (`/?join=<id>`); the page's own address becomes that link.
- Opening the link joins the game as the other team. A game has two players: anyone else is turned away.
- No accounts: each browser gets an id (a GUID in the `coh-player` cookie of the viewer's site) that it sends in the
  `X-Player` header. Opening the link again (a reload, another tab) finds the same seat, and **Continue last game**
  reconnects to the last online game.
- The board is the one played against the computer: the other team's moves arrive from the relay and are highlighted.
  Moves are only possible on your own steps; elsewhere they are refused with whose move it is. Undo takes back your
  own moves since the other player's last one. Sandbox tools work on your own move. A game online cannot be wiped.

## Protocol

All bodies are JSON (camelCase). The relay answers refusals with `{ "error", "message", "count", "lock", "version" }`.

| Request | What it does |
| --- | --- |
| `GET /` | `{ "name": "coh-relay", "protocol": 1 }` |
| `POST /games` `{ version, header }` | Makes a game; the creator gets seat 1. `header`: what the joiner needs to set it up. |
| `POST /games/{id}/join` `{ version }` | Takes seat 2, or finds the player's own seat. `409 full` for a third player. |
| `GET /games/{id}?after=N&stamp=S&wait=W` | The game and its entries after the first `N`; waits up to `W` s (at most 30) for one, or for the stamp to move from `S`. |
| `POST /games/{id}/entries` `{ seq, lock, version, data }` | Appends entry number `seq`. |
| `POST /replays` `{ version, replay }` | Keeps a finished game (`replays/yyyy/MM/`). |

A game (`GET`, `join`, `POST /games`) is `{ id, version, header, you, seated: [bool, bool], idle: [s, s], lock, stamp,
count, entries: [{ seq, seat, data }] }`. Every player request carries `X-Player`.

**Sequence numbers.** An entry is taken only as the next one: `seq` is the number of entries the player has seen
(`409 conflict` otherwise: read the new ones and try again). Sending the same entry again is fine (a lost reply).

**The lock.** Each entry says who may write the one after it: `lock` 1 or 2 (that seat), or 0 (either). A player the
lock does not name is refused (`409 locked`). The viewers compute it from the match: the seat whose step it is, 0 in
the steps both teams play at once (the Damage Phase and repairs) and once the game is over.

**Versions.** The relay keeps the version the game is played with: whoever joins with another version makes it the
game's, and entries from any other are refused (`409 version`), so a player who still has an old viewer is told to
reload rather than play on with different rules. The viewer's version is `<protocol>.<hash>`
(`Online/GameVersion.cs`): the hash covers the model, its maps and the match flow, worked out by the build, so a
change to how a log replays makes a new version by itself; the protocol number is bumped by hand when what the
viewers send each other changes.

**Storage.** One JSON-lines file per game, `games/{id}.jsonl`: the game, then each seat taken, version change and
entry, in order. Kept forever (they are small); games are loaded on first use. Creating games and sending replays is
limited to 30 a minute per address.

## What the viewers send

The header is an `OnlineHeader`: map, factions, the host's team and the match settings. Each entry's `data` is a
`SyncEntry` (`Model/Log/SyncEntry.cs`):

- `from` and `actions`: the log is now its first `from` actions, then these (`GameAction`s as in a saved game). An
  Undo sends fewer than there were.
- `commit`: the writer's choices for a step both teams play at once (`machineGuns`, `targets` or `repairs`, made when
  the log had `at` actions). Each browser shows its own until the other's is in.

Only the browser whose move it is changes the log, and it plays the match's own steps that follow its move
(beginning the next turn, the Supply Phase, drawing an Operations card, ...) and sends them with it, dice included:
nothing random is ever worked out twice. In the Damage Phase both teams commit their targets; machine guns fire on
both boards once both are in (nothing to send), and for the other targets the browser whose commit completes the
step rolls the dice and sends the roll with its commit, so it happens once. Repairs work the same way (only teams
with a choice commit). A failed assault with nowhere to retreat is left where it is by both boards alike.

The game saved in the browser (`GameRecord`) carries `game` (the version it was played with) and, online, `online`
(the relay, the game's id and the team this browser plays) to reconnect.
