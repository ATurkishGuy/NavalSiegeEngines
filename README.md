# Naval Siege Engines

A singleplayer Mount & Blade II: Bannerlord mod for the **War Sails** DLC (built for v1.5.7). When a naval battle starts, each ship's own bow ballista is copied across its deck.

## What it does

- **More ship ballistas**: Light ships up to +3, Medium up to +6, Heavy up to +12 copies of the ship's fitted bow weapon (ballista, fire ballista, heavy stone / fire pot / iron ballista, multi stone / multi fire ballista). Both sides, player and AI.
- **Placement read from the ship**: only flat deck (main deck, stern platform, centre aisle), clear of stairs, masts and rails, with room for the crew and for a full 360° turn.
- **Crew**: the ship's sailors man the copies through the game's own detachment system.
- **360° turning** for every ship weapon, the original bow weapon too.
- **Own ammo per weapon**: copies start with the same ammo as the original.
- **Settings** (main menu *Naval Siege Settings* or **Ctrl+F10** on the campaign map, optional MCM v5 page):
  - Health 10%–2000% for ship hulls and ship ballistas, ballista damage 10%–2000%.
  - Ammo per ballista type in fixed steps 25%–1000%, with presets.
  - Saved to `Documents\Mount and Blade II Bannerlord\Configs\NavalSiegeEngines.txt`.

## How to build

### Prerequisites
- [.NET SDK](https://dotnet.microsoft.com/download) (the project targets `netstandard2.0`)
- Mount & Blade II: Bannerlord with War Sails installed locally
- Optional reference: `MCMv5.dll` from Mod Configuration Menu (compile-time only, optional at runtime)

### Build steps
1. Edit `src/NavalSiegeEngines.csproj`: set `<GameDir>` to your Bannerlord folder and fix the `MCMv5.dll` reference path.
2. Build: `dotnet build src/NavalSiegeEngines.csproj -c Release`
3. Copy `Module/*` to `<GameDir>\Modules\NavalSiegeEngines\` and the built `NavalSiegeEngines.dll` to `<GameDir>\Modules\NavalSiegeEngines\bin\Win64_Shipping_Client\`.

## License

All rights reserved — see [LICENSE](LICENSE).
