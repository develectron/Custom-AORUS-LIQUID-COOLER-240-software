# AORUS Liquid Cooler 240: custom logo and temperatures

Shows your own full-colour logo with the CPU and GPU temperature on the screen of an AORUS LIQUID COOLER 240, without
AORUS Engine running in the background.

![The cooler screen switching from the CPU temperature with a blue ring to the GPU temperature with a red ring](docs/demo.gif)

- **CPU:** blue ring, temperature below the logo
- **GPU:** red ring, temperature beside the text "GPU"

Unofficial project, not connected to Gigabyte. **Use it at your own risk**: the chip that drives the screen also runs the
fans and pump.

## Tested on

One system only: AORUS LIQUID COOLER 240 (USB `1044:7A46`), Windows 11, Ryzen 9 5900X, Radeon RX 7900 XTX and AORUS
Engine 2.3.1. Other coolers, including the 280 and 360, are untested. How the fans respond to the temperatures this tool
sends has not been verified, so check your cooling under load.

`Cores` and `Threads` in `CoolerTemp.cs` are fixed at 12 and 24; change them for another CPU.

## Needed

- AORUS Engine, installed in its default folder. `logo.ps1` uses its `FlashAIOImage.exe` and picture files, which are not
  included here.
- [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) 0.9.6 with its PawnIO driver. Copy
  all its `.dll` files to `aorus-cooler-temp\lib`.

## Your picture

**Best size: 150 x 140 pixels** (width x height), as a PNG or JPG with a black background.

Other sizes work too: the script scales the picture to fit that space and keeps its proportions, but small text and thin
lines stay sharpest at exactly 150 x 140.

## Use

Run the commands marked *admin* in an administrator terminal, and close AORUS Engine first.

```powershell
# 1. Make the pictures, then look at cooler-logo\preview.png
powershell -ExecutionPolicy Bypass -File cooler-logo\logo.ps1 -Picture C:\path\logo.png   # 150 x 140 pixels

# 2. Upload them (admin). Do not turn the PC off or let it sleep until the window closes.
powershell -ExecutionPolicy Bypass -File cooler-logo\logo.ps1 -Upload

# 3. Build the tool, then install it so that it starts when you sign in (admin)
powershell -ExecutionPolicy Bypass -File aorus-cooler-temp\build.ps1
powershell -ExecutionPolicy Bypass -File aorus-cooler-temp\install.ps1 -Layouts
```

The default screen rotation is 90. Add `-Angle 0` or `-Angle 180` to every `logo.ps1` command if yours differs.

To change the times, add `-CpuSeconds 15 -GpuSeconds 10` to the install command. At a CPU temperature of 70 °C or more,
only the CPU is shown.

## Undo

```powershell
powershell -ExecutionPolicy Bypass -File cooler-logo\logo.ps1 -Restore              # Gigabyte's pictures (admin)
powershell -ExecutionPolicy Bypass -File aorus-cooler-temp\install.ps1 -Uninstall   # remove the tool (admin)
```

## How it works

The cooler takes 8-byte HID feature reports (report ID 0):

| Bytes | Meaning |
|---|---|
| `E0 01 temp cores GHz tenths threads 00` | temperature and CPU details |
| `E4 layout brightness speed c1 c1 c2 c2` | layout and colours (RGB565) |

- `E4` alone appears to be temporary. Gigabyte's software follows it with `B6`, which seems to save it; this tool never
  sends `B6`.
- Pictures 35 (layout 1) and 41 (layout 2) are multiplied by colour 1. Sending white keeps their real colours, so the ring
  colour is part of each picture.
- The picture file starts with a 16-bit count, then 10 bytes per picture: the offset of its last byte (32-bit), width,
  height and format. The pixels are RGB565.
- The turning white segments are drawn by the cooler and only exist in layout 1.

This was worked out from Gigabyte's software and from testing, so details may be wrong. No firmware is changed.
