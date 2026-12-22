# Changelog

## [0.4.0] - 2026-12-22
Eight new tools, and two new sections: Network (moved out of Internet) and Security.
- Security, Mail: reads the header of an .eml or .msg file or pasted text and says whether the sender is confirmed, what looks odd and where the message waited. Checks SPF, DKIM and DMARC of a domain and adds up DMARC reports.
- Security, Certificates: end dates and problems of certificates in Windows, in files and on servers, with a calendar file for reminders.
- Security, Firewall: search the rules, turn them on or off, find rules of programs that are gone, block a program.
- Network, IP settings: saved settings per place. When the router does not answer, the earlier settings come back.
- Network, IP plan: networks, VLANs and fixed addresses with overlaps, next free address, splitting and CSV.
- Network test: starts with google.com. When an HTTPS connection breaks off, it tries once more over IPv4 before calling the site unreachable, and says so when GoodbyeDPI is running.
- Route trace: real times for every hop, up to 30 hops in a few seconds, and silent routers no longer raise a warning. The IPv6 address of your home is masked in the test and its report.
- Files, Cover a document: covers parts of a PDF or picture and writes a copy without text layer or details. Windows text recognition suggests mail addresses, IBANs, card, ID and phone numbers. Removes the author details of Office files.
- Support, Record steps: a picture and a sentence for every click, saved as HTML, PDF or Markdown.
- Support, Compare: shows which Windows settings changed between two moments or two computers, and compares two gpresult reports.

## [0.3.0] - 2026-12-22
First public release. LanRadar, PortFinder and BackupCheck are now part of Mihenk.
- Internet, Devices: name, maker, type and address of every device on the local network; new ones are marked and you can name them.
- Internet, Ports: which program waits on which port, whether the network can reach it, and a button to close that program.
- Files, Backup check: finds files that are missing, outdated or damaged in a backup.
- The organizer can change letter case, add the date and replace by pattern. A rename that only changes letter case works, and plain names keep Turkish letters as their base letters.
- The log reader follows a file while it is written.
- Toolbar commands shrink to icons when the window is narrow, and messages no longer cover the buttons.

## [0.2.0] - 2026-12-22
- Startup manager: Run keys and Startup folders with publisher, state and a switch. It stores the state like Task Manager and never removes an entry. Only programs that are on count toward the finding.
- Windows updates: failed installs that no later install settled are listed, with the reason when the app was open. The text says that new updates were not looked for.
- Disk health comes from Windows Storage; when it cannot be read, the program says so.
- Error entries are grouped by source and number with a plain explanation for known ones. The warning depends on kind and repetition, so harmless noise no longer raises it.
- Installed programs by size under Disk; the button opens the program's own uninstaller after showing the command.
- Restore point, SFC and DISM run without a console window and report progress and result inside the program. See docs/ELEVATION.md.
- Undo in the organizer removes the folders it made when they are empty.
- Clearing the DNS cache is in one place, under Repair.
- Crash log in the data folder, opened from Settings, never sent anywhere.
- The support bundle no longer includes a proxy user name or password.
- A copy of the program in another folder no longer removes the start-with-Windows entry of the first one.

## [0.1.0] - 2026-12-21
- First version: internet-evidence, netcheck, win-doctor, battery-scope, disk-lens, file-pilot, helpdesk-kit and log-lens combined in one program with its own window and interface.
- Eight health checks in one list; the probes run side by side and system errors are counted by the event log service.
- Sizes and percentages use a real decimal digit (the `:0.1` format printed 40.2 GB as 401 GB).
- Disk map with two folder levels; a full drive is scanned by several workers and every file is read once.
- The organizer uses Turkish folder names when the program is in Turkish.
- Proxy addresses in the network report no longer include a user name or password.
- New logo, with a thicker drawing for small sizes; tray states keep the same tile and change the mark.
- A stopped Windows service is reported only when it should be running.
- Local addresses and MAC addresses are masked in the network test and its report.
- The restore point confirmation shows exactly the command that runs.
