# Recovering a project backup

Backups are UTF-8 JSON files under the project's local cache directory in `backups/`.
They contain a previous saved collaboration state and media identifiers, but no media
or project logo. The default limit is five; zero means unlimited. Backups are spaced
at least five minutes apart. The underlying collaboration journal still writes changes
as they happen so synchronization and crash recovery remain safe, even in manual mode.

To restore safely, keep the damaged project and backups untouched. Close the project,
choose a backup, and run the following PowerShell command from the Animastory source
folder. Use a new project ID and a destination that does not exist. Project cache
locations are under the application's data directory (`workspaces/<project-id>`).

```powershell
./scripts/recover-project-backup.ps1 -Backup 'C:\path\to\backups\backup-....json' -ProjectCache 'C:\path\to\workspaces\original-id' -Destination 'C:\path\to\recovered-folder' -NewId 'recovered-project'
```

Open the resulting folder using **Open folder** in Animastory. The script copies any
available referenced media from the original cache and reports missing files. Verify
the recovered project before deleting anything. Use a new ID that is not already in
use, and do not reconnect it to the original shared project: collaboration merges
histories and cannot roll back other participants by applying an older snapshot.
