using System.Drawing;
using System.IO.Compression;
using System.Runtime.InteropServices;

namespace DoW4Painter.InGame;

/// <summary>
/// "Take screenshot from the game" on the in-game Upload page: copies the game view to the right of the panel (the
/// model, without the Painter's menus) from the screen and encodes it as PNG. Runs on the browser thread.
/// </summary>
internal static class GameShot
{
  [StructLayout(LayoutKind.Sequential)]
  struct BITMAPINFOHEADER
  {
    public uint biSize;
    public int biWidth, biHeight;
    public ushort biPlanes, biBitCount;
    public uint biCompression, biSizeImage;
    public int biXPelsPerMeter, biYPelsPerMeter;
    public uint biClrUsed, biClrImportant;
  }

  [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
  [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
  [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
  [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
  [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
  [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
  [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER bmi, uint usage);
  [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
  [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);

  const uint SRCCOPY = 0x00CC0020;

  /// <summary>PNG of the given screen rectangle.</summary>
  internal static byte[] Capture(Rectangle r)
  {
    var screen = GetDC(IntPtr.Zero);
    var mem = CreateCompatibleDC(screen);
    var bmp = CreateCompatibleBitmap(screen, r.Width, r.Height);
    var old = SelectObject(mem, bmp);
    try
    {
      BitBlt(mem, 0, 0, r.Width, r.Height, screen, r.X, r.Y, SRCCOPY);
      var bmi = new BITMAPINFOHEADER
      {
        biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
        biWidth = r.Width,
        biHeight = -r.Height, // top-down rows
        biPlanes = 1,
        biBitCount = 32,
      };
      var bgra = new byte[r.Width * r.Height * 4];
      GetDIBits(mem, bmp, 0, (uint)r.Height, bgra, ref bmi, 0);
      return Png(bgra, r.Width, r.Height);
    }
    finally
    {
      SelectObject(mem, old);
      DeleteObject(bmp);
      DeleteDC(mem);
      ReleaseDC(IntPtr.Zero, screen);
    }
  }

  /// <summary>Minimal PNG writer: 8-bit RGB, no filtering, zlib-compressed.</summary>
  static byte[] Png(byte[] bgra, int w, int h)
  {
    using var idat = new MemoryStream();
    using (var z = new ZLibStream(idat, CompressionLevel.Fastest, true))
    {
      var row = new byte[1 + w * 3];
      for (var y = 0; y < h; y++)
      {
        row[0] = 0;
        for (int x = 0, s = y * w * 4, d = 1; x < w; x++, s += 4, d += 3)
        {
          row[d] = bgra[s + 2];
          row[d + 1] = bgra[s + 1];
          row[d + 2] = bgra[s];
        }
        z.Write(row, 0, row.Length);
      }
    }
    using var png = new MemoryStream();
    png.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
    var header = new byte[13];
    BigEndian(header, 0, (uint)w);
    BigEndian(header, 4, (uint)h);
    header[8] = 8; // bit depth
    header[9] = 2; // RGB
    Chunk(png, "IHDR", header);
    Chunk(png, "IDAT", idat.ToArray());
    Chunk(png, "IEND", Array.Empty<byte>());
    return png.ToArray();
  }

  static void Chunk(Stream s, string type, byte[] data)
  {
    var len = new byte[4];
    BigEndian(len, 0, (uint)data.Length);
    s.Write(len);
    var typed = new byte[4 + data.Length];
    for (var i = 0; i < 4; i++)
    {
      typed[i] = (byte)type[i];
    }
    Buffer.BlockCopy(data, 0, typed, 4, data.Length);
    s.Write(typed);
    var crc = new byte[4];
    BigEndian(crc, 0, Crc32(typed));
    s.Write(crc);
  }

  static void BigEndian(byte[] b, int at, uint v)
  {
    b[at] = (byte)(v >> 24);
    b[at + 1] = (byte)(v >> 16);
    b[at + 2] = (byte)(v >> 8);
    b[at + 3] = (byte)v;
  }

  static uint[]? _table;

  static uint Crc32(byte[] data)
  {
    _table ??= Enumerable.Range(0, 256).Select(n =>
    {
      var c = (uint)n;
      for (var k = 0; k < 8; k++)
      {
        c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
      }
      return c;
    }).ToArray();
    var crc = 0xFFFFFFFFu;
    foreach (var b in data)
    {
      crc = _table[(crc ^ b) & 0xFF] ^ (crc >> 8);
    }
    return crc ^ 0xFFFFFFFFu;
  }
}
