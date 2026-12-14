# Tank Stations

![Tank Stations](preview.png)

Tank Stations is an Ostranauts v1.1 mod for moving gas and fusion liquids between salvaged tanks, your ship, docked ships, and remote targets. Version 0.2 adds generic mixed/modded tank support, opt-in room/exterior filtering, planetary and solar-wind scooping, optional Ship's Water support, and compact T2–T4 redemption vouchers.

Requires BepInEx and the community Workshop BepInEx bridge. Ship's Water is optional, not required.

- [Player guide](docs/PLAYER_GUIDE.md)
- [Fresh-session Ostranauts orientation](docs/OSTRANAUTS.md)
- [v0.2 architecture](docs/ARCHITECTURE.md)
- [Verification checklist](docs/TESTING.md)
- [Cecil compatibility-checker coverage and limitations](tools/compat/README.md)
- [Why slider-left fuel selling is deferred](docs/REFUEL_SELLING.md)

## Development

This repository is source-only and must **not** be installed or loaded as a mod. Build and deploy with:

```bash
tools/validate.py
tools/build.sh
tools/test.sh          # build + offline rule and Ship's Water fault-injection tests
tools/check_compat.sh  # Cecil-check an existing DLL against installed assemblies
tools/deploy.sh
```

Deployment targets Workshop item `3781525653`, replacing only this mod's payload and verifying that exactly one `TankStations*.dll` remains. After game/mod updates, use `tools/decompile.sh` for a timestamped decompilation of the installed game and every installed managed mod DLL.

See `AGENTS.md` for repository boundaries and `docs/OSTRANAUTS.md` for environment overrides.

The .csproj defaults to `C:\Program Files (x86)\Steam\steamapps\common\Ostranauts` for Windows MSBuild/OmniSharp and `/mnt/c/Program Files (x86)/Steam/steamapps/common/Ostranauts` on WSL. `tools/build.sh` explicitly supplies the WSL path. After changing project paths, restart the C# language server in VSCode.

## Save compatibility

Installing v0.2 on an existing v0.1 save is intended to preserve existing loose/installed stations and legacy drain ledgers. As with any mod that adds items and persistent ship conditions, back up saves and do not uninstall the mod and then continue a save that uses it.

## Attribution

- Kiosk insertion and derelict spawning logic based on code by Valtora, used with permission.
- Nav-map label pattern based on code by EddieSM, used with permission.
- Almost all code in v0.1 was written by Kimi K3.
- Almost all code in v0.2 was written by Kimi K3.1 Pro.

MIT license. Source: <https://github.com/SpencerLeung1024/TankStations>
