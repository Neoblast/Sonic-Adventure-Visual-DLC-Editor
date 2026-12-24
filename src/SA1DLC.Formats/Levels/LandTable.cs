// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Numerics;
using SA1DLC.Formats.IO;
using SA1DLC.Formats.Models;
namespace SA1DLC.Formats.Levels;

/// <summary>One collision/visual entry of a landtable.</summary>
public sealed class LandEntry
{
    public Vector3 Center { get; init; }
    public float Radius { get; init; }
    public uint Flags { get; init; }
    public NjObject? Object { get; init; }
    /// <summary>Entry is drawn (the visible-surface flag, 0x80000000 in SA1).</summary>
    public bool Visible => (Flags & 0x80000000u) != 0;
}

/// <summary>A SA1 Dreamcast LandTable: array of <see cref="LandEntry"/> plus the texture file name.</summary>
public sealed class LandTable
{
    public const int Size = 0x24;
    public const int ColSize = 0x24;
    public List<LandEntry> Entries { get; } = new();
    public uint Flags { get; init; }
    /// <summary>Texture archive name without extension (for example BEACH01), or empty.</summary>
    public string TextureName { get; init; } = "";
    /// <summary>Names from the NJS_TEXLIST in order, when present.</summary>
    public List<string> TextureNames { get; } = new();
    public int EntryCount => Entries.Count;
    public int ParsedModelCount => Entries.Count(e => e.Object is not null);

    /// <summary>Per-entry parse failures (entry index and message). A failing entry never aborts the table.</summary>
    public List<(int Index, string Message)> Errors { get; } = new();

    public static LandTable Read(DataReader r, long offset)
    {
        int count = r.S16(offset);
        long colPtr = r.TryPtr(offset + 12), namePtr = r.TryPtr(offset + 20), texListPtr = r.TryPtr(offset + 24);
        if (count < 0 || count > 20000) throw new InvalidDataException($"Implausible landtable entry count {count}.");
        var table = new LandTable
        {
            Flags = r.U32(offset + 4),
            TextureName = namePtr >= 0 ? r.CString(namePtr, 32) : "",
        };
        if (texListPtr >= 0)
        {
            long arr = r.TryPtr(texListPtr);
            int n = (int)r.U32(texListPtr + 4);
            if (arr >= 0 && n >= 0 && n < 4096)
                for (int i = 0; i < n; i++)
                {
                    long np = r.TryPtr(arr + i * 12);
                    table.TextureNames.Add(np >= 0 ? r.CString(np, 32) : "");
                }
        }
        if (colPtr >= 0)
            for (int i = 0; i < count; i++)
            {
                long c = colPtr + i * ColSize;
                try
                {
                    long objPtr = r.TryPtr(c + 0x18);
                    table.Entries.Add(new LandEntry
                    {
                        Center = r.Vec3(c), Radius = r.F32(c + 12), Flags = r.U32(c + 0x20),
                        Object = objPtr >= 0 ? NjObject.Read(r, objPtr) : null,
                    });
                }
                catch (InvalidDataException ex)
                {
                    table.Errors.Add((i, ex.Message));
                    table.Entries.Add(new LandEntry());
                }
            }
        return table;
    }
}


