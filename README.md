# Grand Mammet

> [!NOTE]
> **AI disclosure:** This plugin was created with the use of AI (Anthropic's Claude).

A Dalamud plugin that turns all 72 Grand Company achievements, for the Maelstrom, the Order of the Twin Adder and the Immortal Flames, into an ordered to-do list with time estimates, and tells you when to switch company.

## Commands

`/gcplan` opens the window. The server info bar shows `GC 31/72` once your achievements are known; click it to open the window. `/gcplan checks` shows or hides a tab of raw readings, for checking or reporting a problem.

## Tabs

| Tab | What it shows |
|---|---|
| Plan | Every step left, with days and minutes: blockers first, then daily missions, then leves limited by allowances, then what you can do any time, then what waits for a transfer |
| Achievements | All 72 in the same four lists as the game's Achievements window, with counts |
| Switching | When to switch and why, every order of the companies compared, what a transfer keeps and locks, and the leve test |
| Checks | Raw readings and **Save snapshot** (hidden until you turn it on) |
| Settings | Your pace: days a week, missions and leves a day, minutes for each, other seals you earn |

## How it picks when to switch

It plays every order of the companies day by day at your pace and keeps the one with the fewest days, then the fewest transfers, then the fewest leve allowances lost at the 100 cap. It respects the rules the game's personnel officer gives:

- You need to be a second lieutenant to transfer.
- The first transfer is free, and each one after costs 50,000 gil.
- You can't transfer again for 15 days.
- Seals stay with their company, frozen until you return.
- Squadron progress carries over, but the barracks stay locked until you're a second lieutenant in the new company.

Supply, provisioning, seals earned, the hunting log and ranks tie you to a company. The game lets you take any company's leves, but its text doesn't say whether the achievements count them while you're enlisted elsewhere. The plan assumes they don't until your own counts show otherwise, and the Switching tab suggests one leve to find out.

The minutes are rough guesses. Change them in Settings to match how you play.

## Leve Mammet

The company leves come from [Leve Mammet](https://github.com/RancourousIvory/LeveMammet)'s own leve table, built in, so you don't need both. If you have it installed, the leve steps have a button that opens it.

## What it reads

- **Achievements**: once the game has loaded the achievement list (it loads when the Achievements window opens). Remembered per character after that.
- **Counts**: from the progress of each chain's highest unfinished achievement. The plugin catches it whenever the game receives it, and **Refresh counts** asks for it.
- **Company, ranks, seals, hunting logs, class levels, leve allowances and finished leves**: from what the game has already loaded.

## What it asks the server

Nothing, unless you press **Refresh counts**, turn on refreshing when the window opens (off by default), or finish another company's leve before the leve test is settled (that asks for one count). These send the requests the game's own Achievements window makes: your achievement list if it isn't loaded yet, and your progress on each unfinished counter, two seconds apart.

## Language support

English game clients only, for now. Want another language? [Open an issue](https://github.com/RancourousIvory/GrandMammet/issues/new) and say which one you play in.

## Install

Grand Mammet isn't in the official Dalamud plugin list. Add the [Mammet Plugins](https://github.com/RancourousIvory/MammetPlugins) custom repository instead, which covers all of my plugins:

1. In game, type `/xlsettings` and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, paste this URL into an empty row, click **+**, tick **Enabled**, and **Save**:
   ```
   https://raw.githubusercontent.com/RancourousIvory/MammetPlugins/main/repo.json
   ```
3. Type `/xlplugins`, search for **Grand Mammet** and install it. Updates arrive through the plugin installer like any other plugin.

Custom repositories aren't reviewed by the Dalamud team. Only add repositories you trust.

## Building from source

1. Clone with the leve table: `git clone --recurse-submodules https://github.com/RancourousIvory/GrandMammet`
2. Build: `dotnet build -c Release` in `GrandMammet/` (needs the .NET 10 SDK and XIVLauncher installed).
3. In game: `/xlsettings` → **Experimental** → **Dev Plugin Locations** → add the full path to `GrandMammet\GrandMammet\bin\Release\GrandMammet.dll` in your clone → Save.
4. `/xlplugins` → **Dev Tools** → **Installed Dev Plugins** → enable **Grand Mammet**.

## Releasing

Push a version tag such as `v0.1.0.0`. The Release workflow builds the plugin with that version, attaches `latest.zip` to a GitHub release, and updates `repo.json` on `main`. [Mammet Plugins](https://github.com/RancourousIvory/MammetPlugins) picks that up within the hour.

## Tests

```
dotnet build GrandMammet/GrandMammet.csproj -c Release
cd tests/GrandHarness && dotnet run
```

The harness reads the installed game. It checks the achievement list against FFXIVCollect's (saved in `fixtures/`), the transfer rules against the game's own dialogue, and the planner on made-up characters. `dotnet run -- --snapshot file --expect 5,12,9,5` prints the plan for a saved snapshot and compares its finished counts (General, Maelstrom, Twin Adder, Immortal Flames) with yours. It exits 1 if a check fails.

## License

Grand Mammet is licensed under the [GNU Affero General Public License v3.0](LICENSE).
