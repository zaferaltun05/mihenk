<img src="assets/icon.png" width="72" alt="">

# Mihenk

One Windows program that checks your internet, PC health, disk and files, and prepares what you need when you ask for help. Türkçe: [README.tr.md](README.tr.md)

**[Download the latest release](https://github.com/zaferaltun05/mihenk/releases/latest)** for Windows 10 or 11, no installation.

![Checks](docs/screenshots/checks-dark.png)

*Mihenk* is Turkish for touchstone, the stone that shows whether gold is real.

## What it does

| Section | What you get |
|---|---|
| Checks | Disk space and health, temporary files, failed updates, drivers, startup, services, errors and battery in one list, with what to do about each; a startup manager; errors explained; five repairs with progress and result |
| Internet | Continuous measuring, outage history, a PDF report for your provider |
| Network | A step-by-step network test; the devices on your network with name, maker and type, new ones marked; which program uses which port; saved IP settings to switch between places; a plan of networks, VLANs and fixed addresses that shows overlaps |
| Security | Whether the sender of a message is confirmed and which way it took (.eml, .msg or pasted header), SPF, DKIM and DMARC of a domain, DMARC reports; end dates and problems of certificates on the computer, in files and on servers; the rules of the Windows firewall |
| Disk | A map of what takes up space, largest files, copies of the same file, file types, installed programs by size |
| Files | Sort files into folders or rename them, with preview and undo; compare a folder with its backup, byte by byte if you like; cover personal data in a PDF or picture for good; remove the author details of Office files |
| Support | A support bundle with personal details masked; a reader for Windows logs and very large log files, which can follow a file while it is written; a recorder that turns clicks into a guide (HTML, PDF, Markdown); a comparison of Windows settings before and after a change |

Turkish and English, light and dark.

![Internet](docs/screenshots/internet-light.png)

![Devices on the network, made-up data](docs/screenshots/devices.png)

![Disk map](docs/screenshots/disk-map.png)

## What it does not do on its own

- Checks only read. A repair starts after you confirm it, and the exact command or action is shown first.
- Files are deleted only to the Recycle Bin. The one exception is the temporary file cleanup, which permanently removes files older than 24 hours from your TEMP folder.
- The organizer shows every change before it touches a file and can undo it afterwards.
- The backup check only reads. It copies, changes and deletes nothing.
- The device list asks only your own network, when you open it. It uses no driver and sends nothing out.
- Network settings and firewall rules change only after you confirm. If the router does not answer with new network settings, the earlier ones come back.
- The step recorder runs only between Start and Finish and shows a small window meanwhile. It does not record keys. The pictures stay in memory until you save a guide.
- Covering writes a new file made of page pictures; the original stays as it is. Suggestions from text recognition can miss things, so check each page.
- A comparison only reads the registry. Snapshots stay on the computer.
- Closing the program behind a port ends exactly the process that was shown, after you confirm. Windows components and services are left alone.
- Uninstalling opens the program's own uninstaller. Mihenk removes no program files or registry entries itself.
- Mihenk runs without administrator rights. Windows asks for permission per action, see [docs/ELEVATION.md](docs/ELEVATION.md).
- There is no registry cleaner, RAM booster or driver updater, on purpose.
- No account, no telemetry. Data stays in `%LOCALAPPDATA%\Mihenk`. The internet section contacts the targets listed in Settings (Cloudflare, Google, Quad9 and your DNS by default); the network test contacts the site you enter, the domain check asks your DNS server, and the certificate check connects to the servers you add.

## Run

Windows 10 or 11, 64-bit, with the Microsoft Edge WebView2 Runtime (part of Windows 11). Unpack the zip and start `Mihenk.exe`; keep the `wwwroot` folder next to it. No .NET installation is needed. The program is not code-signed, so SmartScreen may warn on first start.

## Build

```powershell
dotnet run --project src/Mihenk.App      # needs the .NET 10 SDK
./scripts/package.ps1                    # tests, then the zip in out/release
```

`src/Modules` holds the libraries of the tools, `src/Mihenk.App` the window and the bridge, `src/Mihenk.App/wwwroot` the interface in plain HTML, CSS and JavaScript. See [docs/DEPENDENCIES.md](docs/DEPENDENCIES.md).

MIT licence, see [LICENSE](LICENSE).
