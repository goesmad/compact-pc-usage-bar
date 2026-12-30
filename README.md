# Compact PC Usage Bar

A small, always-on-top Windows bar for CPU, RAM, GPU, disk activity, network traffic and fan speeds. It uses the layout and tray controls of [Compact AI Usage Bar](https://github.com/goesmad/compact-ai-usage-bar) and runs alongside it.

![Compact PC Usage Bar with demo readings](assets/screenshot.png)

## Run

1. On 64-bit Windows 10 or 11 with .NET Framework 4.8, run `.\build.ps1`. The build fetches and verifies the Libre Hardware Monitor 0.9.6 release.
2. Run `.\register-app.ps1` to add the Start menu entry and register the executable for your Windows account.
3. Open **Compact PC Usage Bar** from Start or run `.\bin\CompactPcUsageBar.exe`.
4. For motherboard fan readings, install the signed [PawnIO driver](https://github.com/namazso/PawnIO.Setup/releases/latest), then close the bar and start it with **Run as administrator**. Windows prompts before granting access to the driver.

## Read the bar

1. **CPU, RAM and GPU** show usage as percentages. **DISK** shows combined read/write rates and **NET** shows combined download/upload rates. Both use KB/s or MB/s based on the speed.
2. **FAN_CPU** shows the CPU fan. **FAN_1**, **FAN_2** and **FAN_3** are the NZXT channels. **FAN_GPU** lists the GPU fan speeds in order. Fan speeds are in RPM unless the driver reports a percentage. A fan appears when its sensor has a reading, including 0 RPM.
3. Click the bar for total disk space, individual drives, and fan details. NET counts active network interfaces, excluding loopback and tunnels.
4. Drag the bar to move it. Right-click to hide it in the tray or exit. Double-click its green PC tray icon to bring it back.

The bar reads the three speed channels of supported NZXT Smart Device V2 and RGB & Fan Controller models, including USB `1E71:2006`. Keep NZXT CAM running to enable the controller’s telemetry stream. The controller reports one tachometer per channel. If multiple fans share a splitter, they share that channel's reading. Motherboard and GPU fan readings depend on the sensors each device exposes.

The NZXT telemetry format is documented by [liquidctl](https://github.com/liquidctl/liquidctl/blob/main/liquidctl/driver/smart_device.py). Motherboard and GPU readings use [Libre Hardware Monitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor). The bar reads the NZXT controller’s passive telemetry stream.
