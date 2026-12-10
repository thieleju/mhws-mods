using System;
using System.IO;
using System.IO.Compression;

namespace HunterSlice;

static class Png
{
    public static (uint[] Pixels, int Width, int Height) Load(string path)
    {
        var data = File.ReadAllBytes(path);
        int Int(int at) => (data[at] << 24) | (data[at + 1] << 16) | (data[at + 2] << 8) | data[at + 3];
        int width = 0, height = 0, channels = 0;
        using var idat = new MemoryStream();
        for (int at = 8; at + 8 <= data.Length;)
        {
            int length = Int(at);
            string type = System.Text.Encoding.ASCII.GetString(data, at + 4, 4);
            if (type == "IHDR")
            {
                width = Int(at + 8);
                height = Int(at + 12);
                byte depth = data[at + 16], color = data[at + 17], interlace = data[at + 20];
                if (depth != 8 || interlace != 0 || (color != 2 && color != 6)) throw new InvalidDataException("unsupported PNG format");
                channels = color == 6 ? 4 : 3;
            }
            else if (type == "IDAT") idat.Write(data, at + 8, length);
            else if (type == "IEND") break;
            at += 12 + length;
        }
        if (channels == 0) throw new InvalidDataException("no PNG header");

        idat.Position = 0;
        using var inflated = new MemoryStream();
        using (var zlib = new ZLibStream(idat, CompressionMode.Decompress)) zlib.CopyTo(inflated);
        var raw = inflated.GetBuffer();
        int stride = width * channels;
        if (inflated.Length < (long)(stride + 1) * height) throw new InvalidDataException("truncated PNG");
        var current = new byte[stride];
        var previous = new byte[stride];
        var pixels = new uint[width * height];
        for (int y = 0; y < height; y++)
        {
            int offset = y * (stride + 1);
            byte filter = raw[offset];
            for (int i = 0; i < stride; i++)
            {
                int a = i >= channels ? current[i - channels] : 0;
                int b = previous[i];
                int c = i >= channels ? previous[i - channels] : 0;
                current[i] = (byte)(raw[offset + 1 + i] + filter switch
                {
                    1 => a,
                    2 => b,
                    3 => (a + b) / 2,
                    4 => Paeth(a, b, c),
                    _ => 0,
                });
            }
            for (int x = 0; x < width; x++)
            {
                int i = x * channels;
                uint alpha = channels == 4 ? current[i + 3] : 255u;
                pixels[y * width + x] = (alpha << 24) | ((uint)current[i + 2] << 16) | ((uint)current[i + 1] << 8) | current[i];
            }
            (current, previous) = (previous, current);
        }
        return (pixels, width, height);
    }

    static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    public static uint[] Resize(uint[] source, int w, int h, int tw, int th)
    {
        var result = new uint[tw * th];
        double fx = (double)w / tw, fy = (double)h / th;
        for (int ty = 0; ty < th; ty++)
        {
            double y0 = ty * fy, y1 = y0 + fy;
            for (int tx = 0; tx < tw; tx++)
            {
                double x0 = tx * fx, x1 = x0 + fx;
                double r = 0, g = 0, b = 0, a = 0, area = 0;
                for (int sy = (int)y0; sy < Math.Min(h, (int)Math.Ceiling(y1)); sy++)
                {
                    double wy = Math.Min(y1, sy + 1) - Math.Max(y0, sy);
                    for (int sx = (int)x0; sx < Math.Min(w, (int)Math.Ceiling(x1)); sx++)
                    {
                        double weight = wy * (Math.Min(x1, sx + 1) - Math.Max(x0, sx));
                        uint p = source[sy * w + sx];
                        double pa = (p >> 24) / 255.0 * weight;
                        r += (p & 0xFF) * pa;
                        g += ((p >> 8) & 0xFF) * pa;
                        b += ((p >> 16) & 0xFF) * pa;
                        a += pa;
                        area += weight;
                    }
                }
                if (a <= 0) continue;
                uint Channel(double v) => (uint)Math.Clamp(Math.Round(v / a), 0, 255);
                uint alpha = (uint)Math.Clamp(Math.Round(a / area * 255), 0, 255);
                result[ty * tw + tx] = (alpha << 24) | (Channel(b) << 16) | (Channel(g) << 8) | Channel(r);
            }
        }
        return result;
    }
}
