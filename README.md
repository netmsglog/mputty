# MuPuTTY

MuPuTTY is a lightweight Windows WinForms wrapper around PuTTY that embeds multiple PuTTY sessions into a single tabbed-style window.

## Features

- Load saved PuTTY sessions from the Windows Registry
- Open multiple PuTTY sessions inside one MuPuTTY window
- Switch between embedded PuTTY windows from the left-side window list
- Automatically focus the active PuTTY window when switching back to MuPuTTY
- Prefer an English input method when MuPuTTY re-activates the embedded PuTTY window
- Open a remote file browser for an SSH session
- Browse remote directories with a tree view and file list
- Navigate upward from the file list using a `..` parent entry
- Download a remote file or an entire remote directory
- Download a remote file locally and open it with the default Windows application
- Open Windows Explorer automatically after download
- Handle Chinese file and directory names in remote listings and downloaded local files
- Set a custom `putty.exe` path from the toolbar if PuTTY is not found automatically

## Requirements

- Windows
- .NET Framework 4.8
- `putty.exe`
- `psftp.exe`
- `pscp.exe`

MuPuTTY looks for PuTTY tools in:

1. The same directory as `muputty.exe`
2. The system `PATH`
3. A path manually selected from the UI for `putty.exe`

## Build

### Option 1: Build with `csc`

Use the .NET Framework C# compiler:

```powershell
C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe /nologo /target:winexe /out:muputty.exe /win32manifest:app.manifest /r:System.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll Program.cs MainForm.cs NativeMethods.cs PuTTYSessionManager.cs RemoteFileBrowserForm.cs
```

### Option 2: Build in Visual Studio

1. Open `MuPuTTY.csproj` in Visual Studio.
2. Restore the default .NET Framework developer tools if prompted.
3. Build the project in `Release` or `Debug`.

## Run

1. Make sure `putty.exe` is installed.
2. Start `muputty.exe`.
3. Double-click a saved session from the session tree to open it.
4. Select a saved SSH session and use `Open File Browser` to browse remote files.
5. In the browser:
6. Use the left directory tree or double-click folders in the right file list to navigate.
7. Use the `..` item in the right file list to go to the parent directory.
8. Right-click a file to download it or download and open it.
9. Right-click a directory to download the whole directory recursively.

## Notes

- Saved sessions are read from `HKCU\Software\SimonTatham\PuTTY\Sessions`
- The remote file browser uses saved PuTTY SSH sessions for authentication and host settings
- Remote directory browsing uses `psftp.exe`
- Directory download uses `pscp.exe`
- This project targets `.NET Framework 4.8`
