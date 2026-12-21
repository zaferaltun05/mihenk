# Administrator rights

Mihenk itself never runs elevated. Two things ask Windows for permission, each time for one action:

| Action | What is elevated |
|---|---|
| Switching a machine-wide startup item | `System32\reg.exe add` for one value under `StartupApproved` |
| Restore point, SFC, DISM | `System32\WindowsPowerShell\v1.0\powershell.exe` with a constant script |

## Choices

- **No elevated copy of Mihenk.** The program can be unpacked into any folder, and a single-file .NET program unpacks libraries into the user's TEMP folder. Another process could replace files there before they are loaded with administrator rights. Programs in the Windows folder do not have that problem.
- **Fixed operations.** `RepairOperation.All` holds the three repairs. The page sends an id; an unknown id is refused. Program and arguments are constants. For startup items the page sends an id that is looked up in a fresh list, and names that could break out of the quotes are refused.
- **One-way report.** The elevated script writes its output to a named pipe and reads nothing back. The pipe has a random 128-bit name, one instance, and access for the current user and administrators only. The script connects at Identification level, so the receiving side cannot act with its rights. Mihenk accepts only the process it just started.
- **Windows modules only.** The script sets `PSModulePath` to the Windows folder first, so a module of the same name in the user's profile is not loaded.
- **Restore points.** Windows silently skips a new point when one was created recently. The script compares the newest number before and after, so this is shown as skipped rather than done.

A program that already runs as the same user can still change that user's environment. As with every UAC prompt, this protects against mistakes and simple replacement, not against an account that is already taken over.
