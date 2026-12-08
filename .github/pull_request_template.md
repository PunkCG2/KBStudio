## What and why / Qué y por qué

## Checks
- [ ] `dotnet build H83Studio.slnx` and `dotnet test tests/H83Studio.Core.Tests` pass.
- [ ] If `firmware/addon` changed: `host_test.c` passes, new checks were added, and the rebuilt `h83_patch.bin` / `.elf` are committed.
- [ ] Visible text is bilingual (`L.T("es","en")` / `{l:Tr}`), and colours use theme brushes.
- [ ] No firmware images and no new AK992 commands without a live read-only check.
- [ ] Tested on the keyboard (say which), or explain why not.
