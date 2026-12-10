using System.IO.Compression;

namespace DoW4Painter.Freehand;

/// <summary>8-bit grayscale PNG in plain .NET (no game calls): the masks on disk open in any image viewer.</summary>
internal static class Png
{
  static readonly uint[] Crc = MakeCrc();

  static uint[] MakeCrc()
  {
    var t = new uint[256];
    for (uint n = 0; n < 256; n++)
    {
      var c = n;
      for (var k = 0; k < 8; k++)
      {
        c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
      }
      t[n] = c;
    }
    return t;
  }

  static uint Checksum(byte[] type, byte[] data)
  {
    var c = 0xFFFFFFFFu;
    foreach (var b in type)
    {
      c = Crc[(c ^ b) & 0xFF] ^ (c >> 8);
    }
    foreach (var b in data)
    {
      c = Crc[(c ^ b) & 0xFF] ^ (c >> 8);
    }
    return c ^ 0xFFFFFFFFu;
  }

  static void BigEndian(Stream s, uint v)
  {
    s.WriteByte((byte)(v >> 24));
    s.WriteByte((byte)(v >> 16));
    s.WriteByte((byte)(v >> 8));
    s.WriteByte((byte)v);
  }

  static void Chunk(Stream s, string type, byte[] data)
  {
    var t = System.Text.Encoding.ASCII.GetBytes(type);
    BigEndian(s, (uint)data.Length);
    s.Write(t);
    s.Write(data);
    BigEndian(s, Checksum(t, data));
  }

  /// <summary>Rows top to bottom as given (row 0 = v 0 here, so the file shows the UV layout upside down).</summary>
  internal static void WriteGray(string path, byte[] pixels, int w, int h)
  {
    using var f = File.Create(path);
    WriteGray(f, pixels, w, h);
  }

  /// <summary>The same into any stream (paint packs are built in memory).</summary>
  internal static void WriteGray(Stream f, byte[] pixels, int w, int h)
  {
    f.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
    var ihdr = new MemoryStream();
    BigEndian(ihdr, (uint)w);
    BigEndian(ihdr, (uint)h);
    ihdr.Write(new byte[] { 8, 0, 0, 0, 0 });
    Chunk(f, "IHDR", ihdr.ToArray());
    var raw = new MemoryStream();
    using (var z = new ZLibStream(raw, CompressionLevel.Fastest, true))
    {
      for (var y = 0; y < h; y++)
      {
        z.WriteByte(0);
        z.Write(pixels, y * w, w);
      }
    }
    Chunk(f, "IDAT", raw.ToArray());
    Chunk(f, "IEND", Array.Empty<byte>());
  }

  /// <summary>Reads an 8-bit grayscale PNG (any filter); null for anything else.</summary>
  internal static byte[]? ReadGray(string path, out int w, out int h) => ReadGray(File.ReadAllBytes(path), out w, out h);

  /// <summary>The same from bytes in memory (a paint pack's entries); null for anything that isn't one.</summary>
  internal static byte[]? ReadGray(byte[] b, out int w, out int h)
  {
    w = h = 0;
    if (b.Length < 8 || b[0] != 0x89 || b[1] != 0x50 || b[2] != 0x4E || b[3] != 0x47)
    {
      return null;
    }
    var pos = 8;
    var idat = new MemoryStream();
    int depth = 0, type = -1;
    while (pos + 8 <= b.Length)
    {
      var len = (b[pos] << 24) | (b[pos + 1] << 16) | (b[pos + 2] << 8) | b[pos + 3];
      var name = System.Text.Encoding.ASCII.GetString(b, pos + 4, 4);
      var data = pos + 8;
      if (name == "IHDR")
      {
        w = (b[data] << 24) | (b[data + 1] << 16) | (b[data + 2] << 8) | b[data + 3];
        h = (b[data + 4] << 24) | (b[data + 5] << 16) | (b[data + 6] << 8) | b[data + 7];
        depth = b[data + 8];
        type = b[data + 9];
      }
      else if (name == "IDAT")
      {
        idat.Write(b, data, len);
      }
      else if (name == "IEND")
      {
        break;
      }
      pos = data + len + 4;
    }
    if (depth != 8 || type != 0 || w <= 0 || h <= 0 || w > 8192 || h > 8192)
    {
      return null;
    }
    idat.Position = 0;
    var rows = new byte[(w + 1) * h];
    using (var z = new ZLibStream(idat, CompressionMode.Decompress))
    {
      var read = 0;
      while (read < rows.Length)
      {
        var n = z.Read(rows, read, rows.Length - read);
        if (n <= 0)
        {
          break;
        }
        read += n;
      }
    }
    var px = new byte[w * h];
    for (var y = 0; y < h; y++)
    {
      var f = rows[y * (w + 1)];
      var src = y * (w + 1) + 1;
      var dst = y * w;
      for (var x = 0; x < w; x++)
      {
        int a = x > 0 ? px[dst + x - 1] : 0;
        int up = y > 0 ? px[dst - w + x] : 0;
        int c = x > 0 && y > 0 ? px[dst - w + x - 1] : 0;
        int v = rows[src + x];
        v += f switch
        {
          1 => a,
          2 => up,
          3 => (a + up) / 2,
          4 => Paeth(a, up, c),
          _ => 0,
        };
        px[dst + x] = (byte)v;
      }
    }
    return px;
  }

  static int Paeth(int a, int b, int c)
  {
    var p = a + b - c;
    int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
    return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
  }
}
