# Keep Awake

Stops the PC from going to sleep for as long as you choose: until you stop it, for a set time,
or until a chosen program closes. Part of Windows Utility Hub. One small `.exe`, no administrator rights.

## How it works
Calls `SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED [| ES_DISPLAY_REQUIRED])` on the UI thread.
This is the standard, documented way for an app to say "don't sleep while I'm busy" (media players use it).
Windows removes the request as soon as the app's thread ends, so **a crash or forced close can never leave
the PC unable to sleep** (verified, see `docs/TESTING.md`). No power plan or setting is changed.

- Settings stay editable while it runs. A change applies at once, counting from now.
- Minimising while active moves it to the notification area. Double-click the icon to open it, or right-click → Stop and close.
- "Until a program closes" watches the process id plus its start time, because ids are reused.
- Command line: `KeepAwake.exe --minutes=90 [--screen]` starts immediately (1 to 10080 minutes).

## Limits
Closing a laptop lid, pressing the power button, choosing Sleep, or a power policy set by an
organisation still put the PC to sleep. Keep Awake only stops *idle* sleep.

## Build and test
```powershell
cd source; dotnet build -c Release       # bin\Release\net48\KeepAwake.exe
cd ..\tests; dotnet run -c Release       # unit tests
dotnet run -c Release -- --live          # also checks Windows' real power state
```

## Download and verify
- Download `KeepAwake.exe` and `SHA256.txt` from the [latest release](https://github.com/tt3214/KeepAwake/releases/latest).
- Check the file before running it: `(Get-FileHash .\KeepAwake.exe -Algorithm SHA256).Hash` must equal the value in `SHA256.txt`.
- Or build it yourself from this source with the .NET SDK: `dotnet build source -c Release`, and run the tests with `dotnet run -c Release --project tests`.
- The exe is not code-signed yet, so Windows SmartScreen may warn on first run.

## Repository layout
- `source/`: the app. `tests/`: dependency-free test runner. `docs/`: testing notes. `assets/`: icon and screenshots.
- `shared/`: the window, theme and button code that every NeatExe tool compiles into its exe (an identical copy is in each tool's repository).

## More free Windows tools
Part of **[NeatExe](https://neatexe.com)**, a collection of free, portable Windows tools. See the [full list of tools](https://github.com/tt3214/windows-utility-hub), each open source with checksummed releases.

Tool page with download and checksum: https://neatexe.com/tools/keep-awake

## Licence
[MIT](LICENSE).
