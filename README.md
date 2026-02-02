# BackupManagementSystem

This project implements an interactive console application for creating and maintaining directory backups.
After starting, the program waits for user commands and continues running even after incorrect input
(it prints an error message but does not terminate).

A backup is created as a full copy of the directory structure and files, and then continuously kept in sync
by monitoring changes in the source directory.

> **Note:** The program is intended to run on **Linux**.

---

## Features

- `add <source> <target1> <target2> ...`
  - Creates a backup of directory `source` into one or more target directories.
  - Each `target` is handled by a **separate worker process** (parallel execution).
  - Preflight is **atomic**: if any target is invalid, the backup is not started anywhere.
  - If a target directory already exists, it must be **completely empty** (including hidden files).
  - Relative paths are supported.

- `list`
  - Prints the mapping `source -> targets` along with statuses:
    - `Copying`, `Monitoring`, `Stopped`, `Error`, `InactiveSourceMissing`.

- `end <source> <target1> <target2> ...`
  - Stops backup/monitoring for the given targets (target contents remain intact).
  - If a target is not active, the command returns an error.

- `restore <source> <target>`
  - Blocking restore of directory `source` from backup `target`.
  - Copies only changed files (comparison by **SHA-256**).
  - Deletes from `source` any entries not present in the backup.
  - Preserves **permissions + mtime**; ownership is applied best-effort (when possible).
  - For safety: `restore` is refused if there is an active backup (copying/monitoring) for the given source.

- `exit`
  - Terminates the program, asks workers to shut down gracefully, and kills them if needed.

---

## Symlinks — rules

- Symlinks are copied as symlinks (not as the contents they point to).
- If a symlink has an **absolute** target pointing inside the source directory,
  it is rewritten in the backup to point to the corresponding path inside the target directory.
- In all other cases, the symlink target text is copied unchanged.
