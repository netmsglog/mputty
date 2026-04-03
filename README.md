# MuPuTTY

MuPuTTY is a lightweight Windows WinForms wrapper around PuTTY that embeds multiple PuTTY sessions into a single tabbed-style window.

## Features

- Load saved PuTTY sessions from the Windows Registry
- Open multiple PuTTY sessions inside one MuPuTTY window
- Switch between embedded PuTTY windows from the left-side window list
- Automatically focus the active PuTTY window when switching back to MuPuTTY
- Prefer an English input method when MuPuTTY re-activates the embedded PuTTY window
- Set a custom `putty.exe` path from the toolbar if PuTTY is not found automatically

## Requirements

- Windows
- .NET Framework 4.8
- `putty.exe`

MuPuTTY looks for `putty.exe` in:

1. The same directory as `muputty.exe`
2. The system `PATH`
3. A path manually selected from the UI

## Build

### Option 1: Build with `csc`

Use the .NET Framework C# compiler:

```powershell
C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe /nologo /target:winexe /out:muputty.exe /win32manifest:app.manifest /r:System.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll Program.cs MainForm.cs NativeMethods.cs PuTTYSessionManager.cs
```

### Option 2: Build in Visual Studio

1. Open `MuPuTTY.csproj` in Visual Studio.
2. Restore the default .NET Framework developer tools if prompted.
3. Build the project in `Release` or `Debug`.

## Run

1. Make sure `putty.exe` is installed.
2. Start `muputty.exe`.
3. Double-click a saved session from the session tree to open it.

## Notes

- Saved sessions are read from `HKCU\Software\SimonTatham\PuTTY\Sessions`
- This project targets `.NET Framework 4.8`
