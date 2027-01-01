# PC Stats

A small Windows dashboard for CPU and GPU temperature and usage, RAM usage and drive space.

## Install

1. Open the repository's **Actions** tab, pick the latest successful **Build** run and download `PcStats-Setup`.
2. Unzip it and run `PcStats-Setup.exe`. It installs to Program Files and adds a Start menu entry.
3. If the CPU temperature is blank, install the [PawnIO driver](https://pawnio.eu) and restart the app.

The installer is not code-signed, so SmartScreen may warn you: choose **More info → Run anyway**.
Running a newer installer updates the app and keeps your settings.
To remove it, use **Settings → Apps → Installed apps**.

## Settings

Click **Settings**, right-click the window, or right-click the tray icon.

- **Theme:** Dark, Black, Slate or Light.
- **Accent colour:** preset colours or any custom one.
- **Transparency:** 10% to 50% see-through.
- **Update every:** 1, 2, 5 or 10 seconds. Longer uses less.
- **Run on startup:** starts at sign-in without an administrator prompt, optionally straight to the tray.
- Minimise or close to tray, and always on top.

Nothing is read or drawn while the window is minimised or in the tray.

## Build it yourself

With the .NET 10 SDK installed:

```
dotnet publish src/PcStats -c Release --self-contained -o dist
```

Then compile `installer/PcStats.iss` with [Inno Setup](https://jrsoftware.org/isinfo.php) to make the installer.

## Troubleshooting

If a reading is missing or looks wrong, run `"C:\Program Files\PC Stats\PcStats.exe" --dump "%USERPROFILE%\sensors.txt"` from an administrator Command Prompt.
The file lists every sensor the app can see.

Sensor access comes from [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor).
