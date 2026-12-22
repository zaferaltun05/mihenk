<img src="assets/icon.png" width="72" alt="">

# Mihenk

One Windows program that checks your internet, PC health, disk and files, and prepares what you need when you ask for help. Türkçe: [README.tr.md](README.tr.md)

**[Download the latest release](https://github.com/zaferaltun05/mihenk/releases/latest)** for Windows 10 or 11, no installation.

> **Mihenk is still in development.** If something does not work, please [write to me on GitHub](https://github.com/zaferaltun05/mihenk/issues/new) and say what you did and what you saw.

![Checks](docs/screenshots/checks-dark.png)

*Mihenk* is Turkish for touchstone, the stone that shows whether gold is real.

## What it does

| Section | What you get |
|---|---|
| Checks | Disk space and health, temporary files, failed updates, drivers, startup, services, errors and battery in one list, with what to do about each; a startup manager; errors explained; five repairs with progress and result |
| Internet | Continuous measuring, outage history, a PDF report for your provider |
| Network | A step-by-step network test; the devices on your network with name, maker and type, new ones marked; which program uses which port |
| Firewall | Search the rules of the Windows firewall, turn them on or off, find rules of programs that are gone, block a program from the internet |
| Disk | A map of what takes up space, largest files, copies of the same file, installed programs by size |
| Files | Sort files into folders or rename them, with preview and undo; cover personal data in a PDF or picture for good; remove the author details of Office files |
| Support | A support bundle to send when you ask for help, with personal details masked |

Turkish and English, light and dark.

![Internet](docs/screenshots/internet-light.png)

![Devices on the network, made-up data](docs/screenshots/devices.png)

![Disk map](docs/screenshots/disk-map.png)

## What it does not do on its own

- Checks only read. A repair starts after you confirm it, and the exact command or action is shown first.
- Files are deleted only to the Recycle Bin. The one exception is the temporary file cleanup, which permanently removes files older than 24 hours from your TEMP folder.
- The organizer shows every change before it touches a file and can undo it afterwards.
- The device list asks only your own network, when you open it. It uses no driver and sends nothing out.
- Firewall rules change only after you confirm. When Windows Firewall is off, Mihenk says so, because no rule has any effect then.
- Covering writes a new file made of page pictures; the original stays as it is. Suggestions from text recognition can miss things, so check each page.
- Closing the program behind a port ends exactly the process that was shown, after you confirm. Windows components and services are left alone.
- Uninstalling opens the program's own uninstaller. Mihenk removes no program files or registry entries itself.
- Mihenk runs without administrator rights. It asks for them only for the action that needs them, see [docs/ELEVATION.md](docs/ELEVATION.md).
- There is no registry cleaner, RAM booster or driver updater, on purpose.
- No account, no telemetry. Data stays in `%LOCALAPPDATA%\Mihenk`. The internet section contacts the targets listed in Settings (Cloudflare, Google, Quad9 and your DNS by default); the network test contacts the site you enter.

## Run

Windows 10 or 11, 64-bit, with the Microsoft Edge WebView2 Runtime (part of Windows 11). Unpack the zip and start `Mihenk.exe`; keep the `wwwroot` folder next to it. No .NET installation is needed. The program is not code-signed, so SmartScreen may warn on first start.

## Build

```powershell
dotnet run --project src/Mihenk.App      # needs the .NET 10 SDK
./scripts/package.ps1                    # tests, then the zip in out/release
```

`src/Modules` holds the libraries of the tools, `src/Mihenk.App` the window and the bridge, `src/Mihenk.App/wwwroot` the interface in plain HTML, CSS and JavaScript. See [docs/DEPENDENCIES.md](docs/DEPENDENCIES.md).

MIT licence, see [LICENSE](LICENSE).
