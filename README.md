# Cs3270 — a .NET library to access IBM hosts

[![CI](https://github.com/kylebenzo/cs3270/actions/workflows/ci.yml/badge.svg)](https://github.com/kylebenzo/cs3270/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/v/Cs3270.svg)](https://www.nuget.org/packages/Cs3270)

A C# port of the Python [p3270](https://github.com/mstiri/p3270) library (v0.1.6). It talks to IBM
mainframes over TN3270 by driving the [`s3270`](https://x3270.miraheze.org/wiki/S3270) scripting emulator:
send keys and text, read the screen — what a person can do with a 3270 emulator.

```sh
dotnet add package Cs3270
```

* Ships builds for **.NET Standard 2.0** (.NET Framework 4.6.1+, .NET Core 2.0+) and **.NET 10**.
  Both expose the same API; the .NET 10 build uses newer runtime APIs (e.g. `ProcessStartInfo.ArgumentList`)
  and is trimming/AOT compatible.
* **The emulator is not included in the package.** Install it separately:
  * Debian/Ubuntu: `sudo apt install s3270`
  * Fedora: `sudo dnf install x3270-text`
  * macOS: `brew install x3270`
  * Windows: install [wc3270](https://x3270.miraheze.org/wiki/Downloads); the library runs its `ws3270.exe`.

  It must be on the `PATH`, or pass its directory as `path:`.

## Usage

```csharp
using Cs3270;

using var client = new P3270Client(configFile: "my-config.cfg");
// or: new P3270Client(hostName: "192.168.100.25", hostPort: 10023, path: @"C:\wc3270\", codePage: "cp277");

if (!client.Connect())
{
    Console.Error.WriteLine("Connection failed!");
    return 1;
}

client.WaitForField();
client.SendText("CEMT I TASK");
client.SendEnter();
Console.WriteLine(client.GetScreen());
client.Disconnect();
client.EndSession();
```

Disposing the client sends `Quit` (if `EndSession` was not called) and stops the s3270 process.

### Async

Every method has an `…Async` form taking an optional `CancellationToken`:

```csharp
await client.ConnectAsync();
await client.WaitForFieldAsync();
await client.SendTextAsync("CEMT I TASK");
await client.SendEnterAsync();
var screen = await client.GetScreenAsync();
```

s3270 runs one command at a time, so await each call before starting the next; overlapping calls throw
`InvalidOperationException`. Cancelling a call **while it waits for the host** abandons the reply, so the
client becomes unusable (`client.Emulator.IsFaulted`) and must be disposed. For ordinary time limits use the
`WaitFor…` methods, which time out inside s3270 after `client.Timeout` seconds.

### Logging

Pass any `Microsoft.Extensions.Logging.ILogger` as `logger:`. Without one nothing is logged
(the Python library always wrote to `p3270.log` in the current directory).

### Configuration file

Same format as p3270: one `parameter = value` per line, `#` starts a comment. Values in the file
override the constructor arguments.

| Parameter    | Meaning                                                         | Default    |
|--------------|-----------------------------------------------------------------|------------|
| `hostname`   | Host name or IP address                                         | `localhost`|
| `port`       | Host port                                                       | `23`       |
| `model`      | `3278-n` or `3279-n`, `n` in 2..5 (see below)                   | `3279-2`   |
| `traceFile`  | File for communication traces; no tracing if not set            |            |
| `LUName`     | LU name; connect without one if not set                         |            |
| `codePage`   | Host EBCDIC code page (`s3270 -v` lists them)                   | `cp037`    |
| `screensDir` | Directory used by `SaveScreen` (must exist)                     |            |
| `verifyCert` | `yes`/`no`: verify the host certificate                         | `yes`      |
| `enableTLS`  | `yes`/`no`: connect with TLS                                    | `no`       |

| Model number | Columns | Rows |
|---|---|---|
| 2 | 80  | 24 |
| 3 | 80  | 32 |
| 4 | 80  | 43 |
| 5 | 132 | 27 |

An invalid configuration makes the constructor throw `InvalidConfigurationException`, whose
`InvalidAttributes` lists what is wrong.

### API

Rows and columns are **1-origin** (except the `Wait*` methods, which pass values to s3270 unchanged).
Methods return `true` when s3270 answers `ok`.

| p3270 (Python)                    | Cs3270 (C#)                         |
|-----------------------------------|-------------------------------------|
| `connect()` / `disconnect()`      | `Connect()` / `Disconnect()`        |
| `endSession()`                    | `EndSession()` (or `Dispose()`)     |
| `sendEnter()`, `sendTab()`, `sendBackTab()`, `sendBackSpace()`, `sendHome()` | `SendEnter()`, `SendTab()`, `SendBackTab()`, `SendBackSpace()`, `SendHome()` |
| `sendPF(n)` / `sendPA(n)`         | `SendPF(int)` / `SendPA(int)`       |
| `sendKeys(keys)`                  | `SendKeys(string)`                  |
| `sendText(text, asterisks)`       | `SendText(string, bool asterisks = false)` |
| `clearScreen()`                   | `ClearScreen()`                     |
| `delChar()`, `delField()`, `delWord()`, `eraseChar()` | `DelChar()`, `DelField()`, `DelWord()`, `EraseChar()` |
| `moveCursorUp/Down/Left/Right()`  | `MoveCursorUp/Down/Left/Right()`    |
| `moveTo(row, col)`                | `MoveTo(int, int)`                  |
| `moveToFirstInputField()`         | `MoveToFirstInputField()`           |
| `saveScreen(fileName, dataType)`  | `SaveScreen(string = "screen", string = "html")` — `html`, `rtf`, `txt` |
| `getScreen()`                     | `GetScreen()`                       |
| `printScreen()`                   | `PrintScreen(TextWriter? = Console.Out)` |
| `isConnected()`                   | `IsConnected()`                     |
| `readTextAtPosition(row, col, n)` | `ReadTextAtPosition(int, int, int)` |
| `readTextArea(row, col, rows, cols)` | `ReadTextArea(...)` → `IReadOnlyList<string>` |
| `foundTextAtPosition(...)`        | `FoundTextAtPosition(...)`          |
| `trySendTextToField(...)`         | `TrySendTextToField(...)`           |
| `waitFor3270Mode()`, `waitForCursorAt()`, `waitForField()`, `waitForStringAt()`, `waitForUnlock()`, … | `WaitFor3270Mode()`, `WaitForCursorAt()`, `WaitForField()`, `WaitForStringAt()`, `WaitForUnlock()`, … |
| `timeout` attribute               | `Timeout` property (seconds)        |
| `client.s3270.buffer` / `.statusMsg` | `client.Emulator.Buffer` / `.StatusMsg` |
| `Config`                          | `P3270Config`                       |
| `StatusMessage.keyboardState()` etc. | `StatusMessage.KeyboardState` etc. (properties) |

### Testing without s3270

`P3270Client` and `S3270` accept a `processFactory` (`S3270ProcessFactory`) returning any
`IS3270Process` — a pair of streams speaking the s3270 protocol. The test suite uses this to run
without an emulator.

## Differences from p3270 0.1.6

Behaviour is kept the same except for these deliberate changes:

* **`SendKeys` sends every key.** The Python version returned after the first character.
* **`verifyCert` constructor argument is honoured.** The Python client ignored it (only the config file worked).
* **`Emulator.Buffer` is reset on each command**, so `GetScreen`/`ReadText*` never return the data of an earlier command.
* **Encodings for cp424 and cp875** are ISO-8859-8 (Hebrew) and ISO-8859-7 (Greek), as the Python comments
  intended; Python's `latin8`/`latin7` aliases actually resolve to ISO-8859-14 and ISO-8859-13.
* Every method has an **async** counterpart.
* **`ReadTextArea` always returns a list** (one element for a single row) instead of a string or a list.
* On **Windows** the executable is `ws3270` (see `P3270Client.ExecutableName`); p3270 always ran `s3270`.
* **`path`** is joined with `Path.Combine`, so a trailing separator is optional.
* A **non-numeric port** marks the configuration invalid instead of raising an unrelated error.
* Config values may contain `=` (everything after the first `=` is the value).
* s3270's **stderr is drained** (to the logger at Debug level) so it cannot fill and block the emulator.
* `PrintConfig`/`PrintScreen` take an optional `TextWriter`.

As in p3270, `SendText` and the `Wait*` string arguments are passed to s3270 verbatim: s3270's own
backslash escapes apply, and a `"` in the text must be escaped by the caller.

## Building

```sh
dotnet build
dotnet test     # runs the suite against both the net10.0 and the netstandard2.0 build
dotnet pack src/Cs3270 -c Release -o out
```

## Releasing

Releases are created by the [Release workflow](.github/workflows/release.yml): **Actions → Release → Run workflow**
(on the default branch). There is no version to enter — it is the UTC time the run starts,
`YEAR.MONTH.DAY.HHMM`, e.g. `2026.11.14.1435` for 14:35 UTC on 14 Nov 2026. The workflow:

1. tests and packs that version,
2. pushes it to nuget.org using [Trusted Publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing)
   (no stored API key),
3. publishes GitHub release `v2026.11.14.1435` (which creates the tag) with generated release notes and the
   `.nupkg`/`.snupkg` attached.

If the NuGet push fails, the draft release is deleted and no tag is created. Tick *pre-release* when running
it to mark the GitHub release as a pre-release. Everything else (local builds, CI) is versioned `0.0.0-dev`.

Because versions only ever increase with time, they sort correctly, but they carry no compatibility meaning:
consumers can't tell a breaking release from a fix by its number. Mention breaking changes in the release notes.

One-time setup:

1. **nuget.org → your username → Trusted Publishing → Add policy:** owner `kylebenzo`, repository `cs3270`,
   workflow file `release.yml`, environment `release`.
2. **GitHub → Settings → Secrets and variables → Actions:** add secret `NUGET_USER` = your nuget.org
   *username* (profile name, not e-mail).
3. **GitHub → Settings → Environments:** create `release` (optionally with required reviewers, so each
   release waits for approval).

## License

GPLv3, like p3270. See [LICENSE.txt](https://github.com/kylebenzo/cs3270/blob/master/LICENSE.txt).
