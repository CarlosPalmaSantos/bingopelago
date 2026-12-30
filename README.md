# Bingopelago

Bingo for [Archipelago](https://archipelago.gg) multiworlds: an APWorld and a portable Windows client.

Every player is a real slot with their own board, balls and checks. The client opens one outgoing connection, to the
Archipelago server. There is no other server and it listens on no ports.

## Play

1. Download `Bingopelago.exe` and `bingopelago.apworld` from the latest release on GitHub, and copy the APWorld into the `custom_worlds` folder of your Archipelago installation
   (0.6.4 or newer).
2. Open `Bingopelago.exe`, expand "Create a player file (YAML)", choose your options and save the file in
   Archipelago's `Players` folder. You can also copy and edit a template, from the release or from `apworld/yamls/`:
   - `full_bingo.yaml`: one player.
   - `multiplayer_example.yaml`: three independent players in one file.
3. Generate and host as usual. Everyone opens `Bingopelago.exe` and connects with their own slot name.

Yellow numbers have been called: click them to send their check. "Call ball" uses the draws you have saved up;
"Call automatically" uses them as they arrive.

Receiving a `Confetti` makes confetti fall over the window. It has no effect on the game, and the ones you received while
the app was closed are not repeated.

Every check gives hint points. "Get hint" spends them on Archipelago's own `!hint`: the server tells you
where one of your draws is. The panel lists the hints still to be found, and numbers of your board that hold a hinted
item have a purple outline and show what they give, even with "Show rewards" off.

"Show rewards" writes on each number what it gives. Hover over a number to see who receives it, also in small windows
where the text does not fit. It is off by default because it reveals the contents of your checks. It creates no hints
and sends no checks.

The client writes one file, `Bingopelago.json`, next to the `.exe` (or in `%AppData%\Bingopelago` if that folder is
read-only). It holds the last server and slot, the "call automatically" and "show rewards" settings and a small cache of recent boards.
It never holds the room password.

## Try it without a server

Open the client, expand "Try it without a server" and press "Start mock session".

1. It is a one-player game with its own board. Press "Call ball" and click the yellow number to send its check.
2. Some checks hide a `Bingo Draw`, which gives you another ball. The log shows each one you find.
3. "Give a draw" simulates an item sent by the server.
4. "Drop connection" cuts the connection for four seconds. Keep marking: the numbers stay blue (sent) and turn green
   (completed) once it reconnects.

## Build

The APWorld needs only Python:

```bash
python apworld/build_apworld.py
```

The client needs the .NET 10 SDK or newer. This writes a single self-contained `dist/Bingopelago.exe`:

```bash
dotnet publish client/Bingopelago.UI -c Release -r win-x64 -o dist
```

`PublishSingleFile`, `SelfContained` and the related settings are in `Bingopelago.UI.csproj`. The app is not trimmed,
because the Archipelago library reads JSON through reflection.

## Release

Push a tag with the new version. GitHub Actions runs the tests, builds the client and the APWorld with that version, and
publishes them as a release. If a test fails, nothing is published.

```bash
git tag v1.2.0
git push origin v1.2.0
```

## Test

```bash
dotnet test client/Bingopelago.slnx
```

`RealServerTests` does nothing unless you point it at an Archipelago source checkout and a generated seed:
`BINGO_AP_DIR`, `BINGO_AP_PYTHON`, `BINGO_AP_SEED` (the zip) and `BINGO_AP_SLOTS` (`Ana,Luis,Marta`).
It plays every slot to the end and kills the server halfway through.

For the APWorld, copy `apworld/bingopelago` into `worlds/` of an Archipelago source checkout and, from there, run
`python -m pytest worlds/bingopelago/test`. Set `BINGO_VECTORS` to the path of `shared/test_vectors.json` to include
the check that Python and C# agree.

## Contract between the APWorld and the client

### IDs

| Thing | ID |
|---|---|
| Item `Bingo Draw` (progression) | 1 |
| Item `Confetti` (filler) | 2 |
| `Number n`, 1 to 100 | 1000 + n |
| `Row r Complete`, 1 to 10 | 1200 + r |
| `Column c Complete`, 1 to 10 | 1220 + c |

They live in `Items.py` and `Locations.py`, and in `Bingopelago.Core/Ids.cs`. Do not renumber them: games already
generated would stop working.

### slot_data

```jsonc
{
  "schema": 1,
  "seed": "…",
  "max_number": 99,
  "goal": { "type": "lines", "count": 5 },   // or { "type": "complete_all", "count": 0 }
  "line_checks": true,
  "starting_balls": 5,
  "draw_order": [42, 7, …]                   // this player's balls, in the order they come out
}
```

### DataStorage

The prefix is `apbingo_v1_{seed}_{team}_s{slot}`.

| Key | Type | Operation | Default |
|---|---|---|---|
| `…_applied` | balls called | `max` | 0 |
| `…_marks` | list of location IDs marked | `update` | `[]` |

Each slot writes only its own keys and follows everyone else's with `SetNotify`. Both operations can be repeated or
arrive out of order without changing the result. The called numbers are never stored: they are the first `applied`
entries of `draw_order`. The server's own list of checked locations decides which checks are done.

To show other players, the client also reads `_read_slot_data_{slot}` and `_read_client_status_{team}_{slot}`,
and `_read_hints_{team}_{slot}` for its own hints, which Archipelago provides.

### Logic

Number *k* of the draw order needs *k* balls, and a line needs the balls for all its numbers. The pool has
`max_number - starting_balls` draws, exactly enough for the whole board, plus `extra_draws` that can be missed. The extra
ones replace Confetti, so there is only room for `starting_balls` of them, plus one per row and column with `line_checks`. Every draw opens at least one more number,
so there is always a reachable check for the next one.

## Layout

```
apworld/bingopelago/          the APWorld
apworld/yamls/                sample player files
apworld/build_apworld.py      packages it
client/Bingopelago.Core/          board, draw order, rules. No dependencies
client/Bingopelago.Archipelago/   real connection, DataStorage, and the controller that joins it with the rules
client/Bingopelago.Mock/          the same connection interface, in memory
client/Bingopelago.UI/            Avalonia app
client/Bingopelago.Tests/
shared/test_vectors.json      expected results checked by both languages
```
