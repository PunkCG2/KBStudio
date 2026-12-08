# Contributing / Contribuir

Issues and pull requests are welcome, in English or Spanish. / Se aceptan issues y pull requests en inglés o español.

## Ground rules

- **Never commit firmware images.** Factory firmware dumps and full patched images contain the manufacturer's code. Only
  the add-on (`firmware/addon/h83_patch.bin` and `.elf`) is allowed; `.gitignore` blocks every other `.bin`.
- **Do not add commands to the AK992 whitelist without a live, read-only check first.** Never add `0x0D` (factory
  reset), `0x17` or `0x1C` (`Ak992Protocol.AllowedCommands`).
- **Keep the H83 flash safety code as it is** (`FirmwarePanel`, `Wb32Bootloader`, `FirmwareImage`), unless the change
  is specifically about it.
- **Visible text is bilingual.** Use `L.T("es", "en")` in C# and `{l:Tr 'es', 'en'}` in XAML, with Spanish first.
- **Use theme brushes.** Colors come through `DynamicResource` / `SetResourceReference`, never hard-coded.
- **Do not add NuGet packages to the app.**

## Build and test

Windows with the .NET 10 SDK:

```powershell
dotnet build H83Studio.slnx
dotnet test tests/H83Studio.Core.Tests
```

Firmware add-on (Linux or WSL, with `gcc` and the Arm GNU toolchain):

```bash
cd firmware/addon
gcc -std=c11 -Wall -Wextra -Werror -Wno-unused-function -I. host_test.c -o host_test && ./host_test
./build.sh                      # add-on only
./build.sh <your-factory.bin>   # also writes out/v83p-factory-perkey.bin
```

If you change `h83_patch.c`, add host-test checks and commit the rebuilt `h83_patch.bin` and `h83_patch.elf`. Keep the
store migration and the per-pass painting.

CI runs both on every push and pull request (`.github/workflows`).

## Releasing

1. Set `<Version>` in `src/H83Studio.App/H83Studio.App.csproj`.
2. Update `CHANGELOG.md` and the "Novedades" section of `packaging/LEEME.txt`.
3. Tag `vX.Y.Z` on `main` and push the tag. The Release workflow tests, publishes the win-x64 package and attaches the
   zip to the GitHub Release.

Add-on releases are tagged `addon-vX.Y`.
