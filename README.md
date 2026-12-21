<img src="assets/icon.png" width="72" alt="">

# Mihenk

One Windows program that checks your internet, PC health, disk and files, and prepares what you need when you ask for help. Türkçe: [README.tr.md](README.tr.md)

![Checks](docs/screenshots/checks-dark.png)

*Mihenk* is Turkish for touchstone, the stone that shows whether gold is real.

## What it does

| Section | What you get |
|---|---|
| Checks | Disk space, temporary files, updates, drivers, startup, services, error log and battery in one list, with what to do about each; five repairs |
| Internet | Continuous measuring, outage history, a PDF report for your provider, a step-by-step network test |
| Disk | A map of what takes up space, largest files, copies of the same file, file types |
| File organizer | Sort files into folders or rename them, with preview and undo |
| Support | A support bundle with personal details masked; a reader for Windows logs and very large log files |

Turkish and English, light and dark.

![Internet](docs/screenshots/internet-light.png)

![Disk map](docs/screenshots/disk-map.png)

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
