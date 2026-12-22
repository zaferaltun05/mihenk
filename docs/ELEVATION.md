# Administrator rights

Mihenk itself never runs elevated. These ask Windows for permission, each time for one action:

| Action | What is elevated |
|---|---|
| Switching a machine-wide startup item | `System32\reg.exe add` for one value under `StartupApproved` |
| Clearing the DNS cache, restore point, SFC, DISM | `System32\WindowsPowerShell\v1.0\powershell.exe` with a constant script |
| Applying network settings | The same PowerShell, with `netsh` commands for one adapter |
| Closing a program that itself runs as administrator, after a normal attempt was refused | The same PowerShell, for one process number and start time |
| Switching firewall rules, blocking a program | The same PowerShell, with `Set-`, `New-` or `Remove-NetFirewallRule` |

## Choices

- **No elevated copy of Mihenk.** The program can be unpacked into any folder, and a single-file .NET program unpacks libraries into the user's TEMP folder. Another process could replace files there before they are loaded with administrator rights. Programs in the Windows folder do not have that problem.
- **Fixed operations.** `RepairOperation.All` holds the four repairs. The page sends an id; an unknown id is refused. Program and arguments are constants. For startup items the page sends an id that is looked up in a fresh list, and names that could break out of the quotes are refused.
- **Checked values only.** Network scripts are built from the adapter number and addresses that were parsed and written out again. Firewall scripts take rule ids from the list that was read, limited to letters, digits and a few signs; the path of a blocked program travels as Base64. The page cannot send script text.
- **Network settings that lock you out.** The script waits up to 20 seconds for the router. Without an answer it restores the settings read before the change.
- **Firewall limits.** Core networking rules cannot be turned off, only rules made by Mihenk can be deleted, and Windows system programs cannot be blocked.
- **One-way report.** The elevated script writes its output to a named pipe and reads nothing back. The pipe has a random 128-bit name, one instance, and access for the current user and administrators only. The script connects at Identification level, so the receiving side cannot act with its rights. Mihenk accepts only the process it just started.
- **Windows modules only.** The script sets `PSModulePath` to the Windows folder first, so a module of the same name in the user's profile is not loaded.
- **Restore points.** Windows silently skips a new point when one was created recently. The script compares the newest number before and after, so this is shown as skipped rather than done.

A program that already runs as the same user can still change that user's environment. As with every UAC prompt, this protects against mistakes and simple replacement, not against an account that is already taken over.
