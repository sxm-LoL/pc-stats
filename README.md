# PC Stats

A small Windows dashboard for CPU and GPU temperature and usage, RAM usage and drive space.

## Get it

1. Open the repository's **Actions** tab, pick the latest successful **Build** run and download `PcStats-windows`.
2. Unzip it and run `PcStats.exe`. Windows asks for administrator rights, which reading temperatures requires.
3. If the CPU temperature is blank, install the [PawnIO driver](https://pawnio.eu) and restart the app.

The app is not code-signed, so SmartScreen may warn you: choose **More info → Run anyway**.

## Settings

Click **Settings**, right-click the window, or right-click the tray icon.

- **Theme:** Dark, Black, Slate or Light.
- **Accent colour:** preset colours or any custom one.
- **Transparency:** 10% to 50% see-through.
- **Update every:** 1, 2, 5 or 10 seconds. Longer uses less.
- **Run on startup:** starts at sign-in without an administrator prompt, optionally straight to the tray.
- Minimise or close to tray, and always on top.

Nothing is read or drawn while the window is minimised or in the tray.

Before turning on **Run on startup**, put `PcStats.exe` somewhere only administrators can change, such as
`C:\Program Files\PC Stats`. Windows starts it with administrator rights, so anything able to replace the file
would get those rights too. If you move the file, turn the option on again.

## Build it yourself

With the .NET 10 SDK installed:

```
dotnet publish src/PcStats -c Release --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist
```

## Troubleshooting

If a reading is missing or looks wrong, run `PcStats.exe --dump sensors.txt` from an administrator terminal.
The file lists every sensor the app can see.

Sensor access comes from [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor).
