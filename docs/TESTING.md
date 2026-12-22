# Keep Awake: testing record

Only results that were actually observed are recorded here.

## Environment
| | |
|---|---|
| OS | Windows 11 Home 26H2 (build 26300), laptop on mains power |
| Date | 2026-12-20 |

Windows' combined power state was read with `CallNtPowerInformation(SystemExecutionState)`. Another program on
the test PC already held the "system required" flag, so the **screen** flag (which was free) was used as proof.

## Automated tests
`cd tests; dotnet run -c Release -- --live`: 14 passed, 0 failed.
- Unit: session end rules, time-left wording, ends-at text, `--minutes` and `--screen` parsing (limits, junk input),
  invalid durations, ProgramWatch following a real `ping.exe` until it exits, and a process id that does not exist.
- Live: screen flag off → on during the request → off after Stop. Also off after the thread holding the request ended (crash safety).

## Real app (2026-12-20)
- [x] `KeepAwake.exe --minutes=60 --screen`: screen flag on while running. **After a forced kill it was off again** (crash safety).
- [x] Started without the screen option (flag off). Ticking "Keep the screen on as well" while running turned it on. Stop turned it off, and the button returned to "Start".
- [x] `--minutes=90` (not a listed choice) shows "1 h 30 min" in the list and the status.
- [x] Light and dark mode, idle and running.

## Not yet tested
- [ ] Leaving the PC idle past its sleep timeout with Keep Awake on (the PC should stay awake) and off (it should sleep).
- [ ] "Until a program closes" chosen in the window (the watching logic is tested, the dropdown flow is not).
- [ ] Minimise to the notification area, the balloon message, and the tray menu.
- [ ] Windows 10. High DPI (150 % and above).
