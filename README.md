# Compact PC Usage Bar

A small, always-on-top Windows bar for CPU, RAM, GPU, disk space and fan speeds. It uses the layout and tray controls of [Compact AI Usage Bar](https://github.com/goesmad/compact-ai-usage-bar) and runs alongside it.

![Compact PC Usage Bar with demo readings](assets/screenshot.png)

## Run

1. On 64-bit Windows 10 or 11 with .NET Framework 4.8, run `.\build.ps1`. The build fetches and verifies the Libre Hardware Monitor 0.9.6 release.
2. Run `.\register-app.ps1` to add the Start menu entry and register the executable for your Windows account.
3. Open **Compact PC Usage Bar** from Start or run `.\bin\CompactPcUsageBar.exe`.
4. For motherboard fan readings, install the signed [PawnIO driver](https://github.com/namazso/PawnIO.Setup/releases/latest), then close the bar and start it with **Run as administrator**. Windows prompts before granting access to the driver.

## Read the bar

1. **CPU, RAM and GPU** show usage. **Disk** shows used space as a percentage of the combined capacity of fixed local volumes.
2. **CPU fan**, **NZXT** and **GPU fan** show RPM. The NZXT numbers are channels 1, 2 and 3 in order. GPU fans show percentages if the driver exposes a percentage without a tachometer reading.
3. Click the bar for fan names, individual drives and combined disk read/write rates. A dot marks an unavailable reading. A zero is a reading reported by the sensor.
4. Drag the bar to move it. Right-click to hide it in the tray or exit. Double-click its green PC tray icon to bring it back.

The bar reads the three speed channels of supported NZXT Smart Device V2 and RGB & Fan Controller models, including USB `1E71:2006`. Keep NZXT CAM running to enable the controller’s telemetry stream. The controller reports one tachometer per channel. If multiple fans share a splitter, they share that channel's reading. Motherboard and GPU fan readings depend on the sensors each device exposes.

The NZXT telemetry format is documented by [liquidctl](https://github.com/liquidctl/liquidctl/blob/main/liquidctl/driver/smart_device.py). Motherboard and GPU readings use [Libre Hardware Monitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor). The bar reads the NZXT controller’s passive telemetry stream.
