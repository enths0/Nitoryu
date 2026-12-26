# Nitoryu in MeitouClient

*Русская версия: `MEITOU_RU.md`. 中文: `MEITOU_ZH.md`. 日本語: `MEITOU_JA.md`.*

hi all! Nitoryu now also runs in [MeitouClient](https://github.com/VlcekM/MeitouClient). it's the same Workshop item and the same folder: in the original Kenshi RE_Kenshi loads the C++ plugin as before, in Meitou the client loads its own C# version. you don't need anything separate.

it's the same mod as in the original Kenshi: pairs, ranks, moves, parries, animations, dummies, settings, the four languages. saves go both ways, Dual Wielding, ranks and the buttons stay with the character.

## Requirements

- **MeitouClient 0.46.2 or newer.** RE_Kenshi is not needed there.
- **Turn off the other Nitoryu ports** (`MeitouNitoryu`, `MeitouNitoryuPort`), they are not needed anymore. Two ports never run together: the one higher in the mod list starts and the game tells you about the other. your levels carry over from them.

## Good to know

1. **Co-op works, but it is fresh.** Everybody needs the same version of the mod. Fight settings come from the server, marks and animations stay your own.
2. **Settings** are in the game: Settings, Mods, Nitoryu. `Nitoryu.ini` and FCS work too, the page wins over both. Mod Config Menu is not needed.
3. **Two settings need a restart**, their hints say which.
4. **C++ add-ons of Nitoryu don't load in Meitou.** An add-on needs a C# version, the API is in `Nitoryu.Api.dll`.
5. **Taking the mod out:** saves load fine without it and the characters keep their numbers. The Pair Training Dummies you built are gone once you save without the mod, Meitou drops buildings of a missing mod.
6. **NUE (Native UI Enhancement) works.** The buttons are in the corner of its Primary I slot. Its Barter page doesn't show them.

## If something is broken

write in Bug Reports: what happened, how to repeat it, your mod list, the Meitou version, and the client's log. type `nitoryu-status` in the console with the character selected and add what it says, it helps a lot.

## Sources

GPL-3.0. the sources of this exact version: https://github.com/enths0/Nitoryu/tree/meitou-v1.0.1/meitou
