# Mihenk

One Windows program that checks your internet, PC health, disk and files, and prepares what you need when you ask for help. Türkçe: [README.tr.md](README.tr.md)

A *mihenk* is a touchstone: rub metal on it and the mark shows how pure the metal is. Here each check leaves a mark on the stone. A full brass mark is fine, a broken one needs attention, a short red one is a problem.

![Overview](docs/screenshots/overview-light.png)

## What it does

| Section | What you get |
|---|---|
| Overview | Nine checks at once, a plain list of findings, and a button that takes you to the right tool |
| Internet | Continuous measuring, outage history, a PDF report for your provider, a step-by-step network test |
| Health | Disk, temporary files, updates, startup, drivers, system errors, services; five repairs; battery wear |
| Disk and files | What takes up space, largest files, copies of the same file; sort or rename files with preview and undo |
| Support | A support bundle with personal details masked; a reader for Windows logs and very large log files |

Turkish and English, light and dark.

## What it does not do on its own

- Checks only read. A repair starts after you confirm it, and the exact command or action is shown first.
- Files are deleted only to the Recycle Bin. The one exception is the temporary file cleanup, which permanently removes files older than 24 hours from your TEMP folder.
- The organizer shows every change before it touches a file and can undo it afterwards.
- No account, no telemetry. Data stays in `%LOCALAPPDATA%\Mihenk`. The internet section contacts the targets listed in Settings (Cloudflare, Google, Quad9 and your DNS by default); the network test contacts the site you enter.

## Run

Windows 10 or 11, 64-bit, with the Microsoft Edge WebView2 Runtime (part of Windows 11). Unpack the zip and start `Mihenk.exe`; keep the `wwwroot` folder next to it. No .NET installation is needed. The program is not code-signed, so SmartScreen may warn on first start.

## Build

```powershell
dotnet run --project src/Mihenk.App      # needs the .NET 10 SDK
./scripts/package.ps1                    # tests, then the zip in out/release
```

`src/Modules` holds one library per tool, `src/Mihenk.App` the window and the bridge, `src/Mihenk.App/wwwroot` the interface in plain HTML, CSS and JavaScript. See [docs/DEPENDENCIES.md](docs/DEPENDENCIES.md).

MIT licence, see [LICENSE](LICENSE).
