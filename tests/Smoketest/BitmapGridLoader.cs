// FILE: PpmGridLoader.cs (P6 loader, low-allocation)
using System;
using System.Buffers;
using System.IO;
using System.Text;
using KALEB.Pathfinding.Core;

public static class PpmGridLoader
{
    public sealed record Palette(
        (byte R, byte G, byte B) Empty,
        (byte R, byte G, byte B) Blocked,
        (byte R, byte G, byte B) StackAvailable,
        (byte R, byte G, byte B) Start,
        (byte R, byte G, byte B) Goal,
        int Tolerance = 0 // your PPMs are exact; set >0 if you want fuzzy matches
    );

    public static readonly Palette Default = new(
        Empty: (255,255,255),        // white
        Blocked: (0,0,0),            // black
        StackAvailable: (0,200,0),   // green
        Start: (255,0,0),            // red
        Goal: (0,0,255),             // blue
        Tolerance: 0
    );

    public static (GridMap map, PointI? start, PointI? goal) LoadP6(
        string path, Palette? palette = null, bool invertY = false)
    {
        palette ??= Default;

        using var fs = File.OpenRead(path);
        // read header tokens with minimal allocation
        string magic = ReadToken(fs);
        if (magic != "P6") throw new NotSupportedException($"Expected P6, got {magic}");

        int width  = int.Parse(ReadToken(fs));
        int height = int.Parse(ReadToken(fs));
        int maxval = int.Parse(ReadToken(fs));
        if (maxval != 255) throw new NotSupportedException("Only maxval=255 supported");

        // consume single whitespace after header before pixel data
        int b = fs.ReadByte();
        while (b == (int)' ' || b == (int)'\t' || b == (int)'\r' || b == (int)'\n') b = fs.ReadByte();
        if (b != -1) fs.Position--; // put back first pixel byte

        var map = new GridMap(width, height);
        PointI? start = null, goal = null;

        int nBytes = width * height * 3;
        byte[] buf = ArrayPool<byte>.Shared.Rent(nBytes);
        try
        {
            int read = 0;
            while (read < nBytes)
            {
                int r = fs.Read(buf, read, nBytes - read);
                if (r == 0) throw new EndOfStreamException("Unexpected EOF in pixel data");
                read += r;
            }

            int idx = 0;
            for (int y = 0; y < height; y++)
            {
                int gy = invertY ? (height - 1 - y) : y;
                for (int x = 0; x < width; x++)
                {
                    byte R = buf[idx++], G = buf[idx++], B = buf[idx++];
                    var p = new PointI(x, gy);

                    // Start/Goal markers (if present)
                    if (Near(R,G,B, palette.Start,  palette.Tolerance)) { start = p; map.SetState(p, GridCellState.Empty); continue; }
                    if (Near(R,G,B, palette.Goal,   palette.Tolerance)) { goal  = p; map.SetState(p, GridCellState.Empty); continue; }

                    if (Near(R,G,B, palette.Blocked,        palette.Tolerance)) map.SetState(p, GridCellState.Blocked);
                    else if (Near(R,G,B, palette.StackAvailable, palette.Tolerance)) map.SetState(p, GridCellState.StackAvailable);
                    else map.SetState(p, GridCellState.Empty);
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buf);
        }

        return (map, start, goal);
    }

    // --- helpers ---
    private static string ReadToken(Stream s)
    {
        // skip whitespace/comments
        int ch;
        do
        {
            ch = s.ReadByte();
            if (ch == -1) throw new EndOfStreamException();
            if (ch == '#')
            {
                // skip rest of line
                int c;
                while ((c = s.ReadByte()) != -1 && c != '\n') { }
                continue;
            }
        } while (char.IsWhiteSpace((char)ch));

        // read token
        var sb = new StringBuilder(16);
        while (ch != -1 && !char.IsWhiteSpace((char)ch) && ch != '#')
        {
            sb.Append((char)ch);
            ch = s.ReadByte();
        }
        if (ch == '#')
        {
            // consume comment line
            int c;
            while ((c = s.ReadByte()) != -1 && c != '\n') { }
        }
        return sb.ToString();
    }

    private static bool Near(byte r, byte g, byte b, (byte R,byte G,byte B) t, int tol)
        => Math.Abs(r - t.R) <= tol && Math.Abs(g - t.G) <= tol && Math.Abs(b - t.B) <= tol;
}
