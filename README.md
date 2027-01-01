# PC Stats

A small Windows dashboard for CPU and GPU temperature and usage, RAM usage and drive space.

## Get it

1. Open the repository's **Actions** tab, pick the latest successful **Build** run and download `PcStats-windows`.
2. Unzip it and run `PcStats.exe`. Windows asks for administrator rights, which reading temperatures requires.
3. If the CPU temperature is blank, install the [PawnIO driver](https://pawnio.eu) and restart the app.

The app is not code-signed, so SmartScreen may warn you: choose **More info → Run anyway**.
It uses the Microsoft Edge WebView2 Runtime, which Windows 11 already includes.

## Build it yourself

With the .NET 10 SDK installed:

```
dotnet publish src/PcStats -c Release --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist
```

## Troubleshooting

If a reading is missing or looks wrong, run `PcStats.exe --dump sensors.txt` from an administrator terminal.
The file lists every sensor the app can see.

Sensor access comes from [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor).
