// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using SA1DLC.Core.Dlc;

namespace SA1DLC.Core.Export;

/// <summary>Bytes one part of the DLC file takes.</summary>
public sealed record BlockPart(string Name, int Bytes);

/// <summary>Size of a DLC as it would be exported: bytes per section and 512-byte VMU blocks.</summary>
public sealed record BlockUsage(IReadOnlyList<BlockPart> Parts, int TotalBytes, int Blocks)
{
    /// <summary>Capacity of a whole VMU in blocks (200 are user blocks of a standard memory card).</summary>
    public const int VmuBlocks = 200;
    /// <summary>The largest official DLC in the sample set (XMASJP) uses 88 blocks; larger files are untested territory.</summary>
    public const int LargestKnownSample = 88;
    public int FreeOnEmptyVmu => VmuBlocks - Blocks;
    public bool OverLimit => Blocks > VmuBlocks;
    public bool AboveKnownSamples => Blocks > LargestKnownSample;
}

/// <summary>Computes the VMS size of a <see cref="DlcFile"/> without writing it. The result equals <c>Write().Length / 512</c>.</summary>
public static class DlcBlockCounter
{
    public static BlockUsage Compute(DlcFile dlc)
    {
        int items = Align(DlcFile.ItemSectionHeaderSize + dlc.Items.Count * DlcObject.RecordSize, 32);
        int text = Math.Clamp(dlc.TextSlotCount, 0, 5 * DlcFile.MessagesPerLanguage) * DlcFile.TextSlotSize;
        var parts = new List<BlockPart>
        {
            new("Header and icon", DlcFile.ItemsOffset),   // 0x280 VMS header + icon, 0x40 section table
            new("Objects", items),
            new("Messages", text),
            new("Textures", dlc.TextureData.Length),
            new("Sound", dlc.SoundData.Length),
            new("Model", dlc.ModelData.Length),
        };        int total = Align(parts.Sum(p => p.Bytes), DlcFile.BlockSize);
        return new BlockUsage(parts, total, total / DlcFile.BlockSize);
    }

    private static int Align(int value, int alignment) => (value + alignment - 1) / alignment * alignment;
}

