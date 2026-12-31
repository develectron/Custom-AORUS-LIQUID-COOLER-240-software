# Puts your own picture in place of the AORUS eagle on the AORUS LIQUID COOLER 240 screen.
#   .\logo.ps1 -Picture C:\path\logo.png     make the file and preview.png; the cooler is not touched
#   .\logo.ps1 -Upload                       send the file made above to the cooler (administrator)
#   .\logo.ps1 -Restore                      send Gigabyte's original pictures back (administrator)
# Three pictures change: 35 (layout 1, used for CPU: blue ring), 41 (layout 2, used for GPU: red ring) and
# 40 (the eagle in layout 1). The temperature tool must be installed with -Layouts: it sends a white filter,
# because the screen multiplies these pictures by the layout colour. The upload is done by Gigabyte's own FlashAIOImage.exe, which writes
# the picture storage only, not the firmware. Gigabyte's installed files are never modified.
param([string]$Picture, [switch]$Upload, [switch]$Restore, [ValidateSet(0,90,180)][int]$Angle = 90)
$ErrorActionPreference = 'Stop'
$aio  = 'C:\Program Files (x86)\GIGABYTE\AORUS ENGINE\AIO'
$work = Join-Path $PSScriptRoot 'upload'
$orig = Join-Path $aio "images\$Angle.bin"
$made = Join-Path $work "images\$Angle.bin"
if (@([bool]$Picture, [bool]$Upload, [bool]$Restore | Where-Object { $_ }).Count -ne 1) { throw 'Use exactly one of -Picture, -Upload or -Restore.' }
if ((Get-Item $orig).Length -ne 10485760) { throw "Unexpected size: $orig" }

if ($Picture) {
    Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System; using System.Drawing; using System.Drawing.Drawing2D; using System.Drawing.Imaging; using System.IO;
public static class CoolerLogo {
  const int S = 320;
  static readonly Rectangle Area = new Rectangle(84, 42, 150, 142); // above both temperatures
  static int Start(byte[] b, int i) {
    int e = 2 + 10 * i, start = (int)BitConverter.ToUInt32(b, e - 10) + 1, end = (int)BitConverter.ToUInt32(b, e);
    if (BitConverter.ToUInt16(b, 0) != 129 || BitConverter.ToUInt16(b, e + 4) != S || BitConverter.ToUInt16(b, e + 6) != S || end - start + 1 != S * S * 2)
      throw new Exception("Unexpected file layout, nothing was made.");
    return start;
  }
  // Position in the file of the upright pixel x, y (the 90 and 180 files hold the pictures turned clockwise).
  static int At(int start, int x, int y, int angle) {
    int X = angle == 90 ? S - 1 - y : angle == 180 ? S - 1 - x : x, Y = angle == 90 ? x : angle == 180 ? S - 1 - y : y;
    return start + (Y * S + X) * 2;
  }
  static void Put(byte[] b, int p, int r, int g, int bl) { int v = (r >> 3) << 11 | (g >> 2) << 5 | bl >> 3; b[p] = (byte)v; b[p + 1] = (byte)(v >> 8); }
  static Bitmap Screen(string picture, Color ring, string label, Rectangle labelArea, bool full, bool segments) {
    Bitmap c = new Bitmap(S, S, PixelFormat.Format24bppRgb);
    using (Image img = Image.FromFile(picture)) using (Graphics g = Graphics.FromImage(c)) {
      g.Clear(Color.Black); g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.SmoothingMode = SmoothingMode.AntiAlias;
      double k = Math.Min((double)Area.Width / img.Width, (double)Area.Height / img.Height);
      int w = Math.Max(1, (int)(img.Width * k)), h = Math.Max(1, (int)(img.Height * k));
      g.DrawImage(img, new Rectangle(Area.X + (Area.Width - w) / 2, Area.Y + (Area.Height - h) / 2, w, h));
      if (full) {
        using (Pen p = new Pen(ring, 26)) g.DrawEllipse(p, 20.5f, 20.5f, 278, 278); // radius 126 to 152
        if (segments) { // still copy of the segments that the cooler draws and turns itself in layout 1
          using (Pen p = new Pen(Color.Black, 9)) g.DrawEllipse(p, 21.5f, 21.5f, 276, 276);
          using (Pen p = new Pen(Color.White, 6)) foreach (int[] a in new[] { new[] { -92, 32 }, new[] { -42, 40 }, new[] { 12, 26 }, new[] { 50, 34 }, new[] { 102, 44 }, new[] { 166, 36 }, new[] { 222, 30 } })
            g.DrawArc(p, 21.5f, 21.5f, 276, 276, a[0], a[1]);
        }
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using (Font f = new Font("Arial", 27, FontStyle.Bold, GraphicsUnit.Pixel)) using (StringFormat m = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
          g.DrawString(label, f, Brushes.White, labelArea, m);
      }
    }
    return c;
  }
  static void Store(byte[] b, int index, Bitmap c, int angle) {
    int start = Start(b, index);
    for (int y = 0; y < S; y++) for (int x = 0; x < S; x++) { Color q = c.GetPixel(x, y); if (Math.Max(q.R, Math.Max(q.G, q.B)) < 24) q = Color.Black; Put(b, At(start, x, y, angle), q.R, q.G, q.B); }
  }
  public static string Make(string picture, string orig, string dest, string preview, int angle) {
    byte[] b = File.ReadAllBytes(orig);
    using (Bitmap cpu = Screen(picture, Color.FromArgb(0, 150, 255), "CPU", new Rectangle(110, 176, 100, 34), true, false))
    using (Bitmap gpu = Screen(picture, Color.FromArgb(255, 0, 0), "GPU", new Rectangle(76, 175, 84, 36), true, true))
    using (Bitmap plain = Screen(picture, Color.Black, "", Rectangle.Empty, false, false))
    using (Bitmap view = new Bitmap(S * 2, S, PixelFormat.Format24bppRgb)) {
      Store(b, 35, cpu, angle); Store(b, 41, gpu, angle); Store(b, 40, plain, angle);
      using (Graphics g = Graphics.FromImage(view)) using (Font f = new Font("Consolas", 40, FontStyle.Bold, GraphicsUnit.Pixel)) {
        g.DrawImage(cpu, 0, 0, S, S); g.DrawImage(gpu, S, 0, S, S);
        g.DrawString("48\u00b0C", f, Brushes.White, 109, 210); g.DrawString("35\u00b0C", f, Brushes.White, S + 160, 170); // example, drawn by the cooler itself
      }
      view.Save(preview, ImageFormat.Png);
    }
    File.WriteAllBytes(dest, b);
    return "pictures 35, 40 and 41";
  }
}
'@
    New-Item -ItemType Directory -Force (Join-Path $work 'images') | Out-Null
    $preview = Join-Path $PSScriptRoot 'preview.png'
    $range = [CoolerLogo]::Make((Resolve-Path $Picture).Path, $orig, $made, $preview, $Angle)
    "Made $made (only $range differ from the original)."
    "Check $preview first. The cooler has not been changed."
    return
}

$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole('Administrators')
if (-not $admin) { throw 'Run this in an administrator terminal.' }
if (Get-Process AORUS -ErrorAction SilentlyContinue) { throw 'Close AORUS Engine first.' }
$dir = if ($Restore) { Join-Path $PSScriptRoot 'restore' } else { $work }
if ($Upload -and -not (Test-Path $made)) { throw 'Make a logo first with -Picture.' }
if ($Restore) { New-Item -ItemType Directory -Force (Join-Path $dir 'images') | Out-Null; Copy-Item $orig (Join-Path $dir 'images') -Force }
Copy-Item (Join-Path $aio 'FlashAIOImage.exe') $dir -Force
# When it closes, FlashAIOImage starts ..\Aorus.exe and shows an error if that is missing. Give it one that does nothing.
$stub = Join-Path $PSScriptRoot 'Aorus.exe'
if (-not (Test-Path $stub)) { Add-Type -TypeDefinition 'public static class Nothing { public static void Main() { } }' -OutputAssembly $stub -OutputType WindowsApplication }
$task = Get-ScheduledTask -TaskName 'AORUS Cooler Temperature' -ErrorAction SilentlyContinue
if ($task) { $task | Stop-ScheduledTask }
try {
    'Uploading. Do not shut down, restart, sleep or unplug the PC until the window closes.'
    Start-Process (Join-Path $dir 'FlashAIOImage.exe') -ArgumentList $Angle -WorkingDirectory $dir -Wait
    Start-Sleep 5
} finally { if ($task) { $task | Start-ScheduledTask } }
'The upload window has closed. Look at the cooler screen to see whether it worked.'
