# Building the MeitouClient version of Nitoryu

This folder is the C# version of Nitoryu for [MeitouClient](https://github.com/VlcekM/MeitouClient). The game data, the texts and the animations are the same files the original plugin uses; they ship with the mod on the Steam Workshop. The rules of the fight come from the C++ sources in `../src`.

The code is licensed under the GNU GPL v3 (`../LICENSE`), as is MeitouClient.

## What you need

- The .NET SDK 11.0. Everything else, `Meitou.References` 0.46.2 too, comes from nuget.org.
- Python 3.11 or newer, only for the tables.

## Build

```
dotnet build src/Nitoryu.Meitou -c Release
```

Put `meitou.json` and the three DLLs it lists (`Nitoryu.Api.dll`, `Nitoryu.Core.dll`, `Nitoryu.Meitou.dll`) from `src/Nitoryu.Meitou/bin/Release/net11.0` into the mod's folder, next to `Nitoryu.mod`.

## What is where

| Folder | What |
|---|---|
| `src/Nitoryu.Core` | the rules: stance, ranks, choice of an attack, parries, training, settings. No reference to the client |
| `src/Nitoryu.Core/Generated` | tables made from the C++ headers by `scripts/gen_tables.py`; `--check` compares them |
| `src/Nitoryu.Api` | the API for other mods, see `docs/api.md` |
| `src/Nitoryu.Meitou` | everything that touches the client. The Harmony patches are all in `Patches`, each is checked at the start and says so in the log when it does not fit |
| `examples/NitoryuAddonSample` | a small add-on that uses the whole API |
| `tests/Core.Tests` | the rules against numbers taken from the C++ code |

## Tests

```
dotnet run --project tests/Core.Tests -c Release -- tests/fixtures/core.json.gz
```
