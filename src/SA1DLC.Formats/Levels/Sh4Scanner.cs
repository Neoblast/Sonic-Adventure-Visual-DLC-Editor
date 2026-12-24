// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Buffers.Binary;
namespace SA1DLC.Formats.Levels;

/// <summary>A block of game memory: bytes and the address they are loaded at on the console.</summary>
public sealed class MemoryImage
{
    public byte[] Data { get; }
    public uint Base { get; }
    public MemoryImage(byte[] data, uint baseAddress) { Data = data; Base = baseAddress; }
    public bool Contains(uint address, int size = 1) => address >= Base && (long)address - Base + size <= Data.Length;
    public bool TryU16(uint address, out ushort value)
    {
        value = 0;
        if (!Contains(address, 2)) return false;
        value = BinaryPrimitives.ReadUInt16LittleEndian(Data.AsSpan((int)(address - Base)));
        return true;
    }
    public bool TryU32(uint address, out uint value)
    {
        value = 0;
        if (!Contains(address, 4)) return false;
        value = BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan((int)(address - Base)));
        return true;
    }
}

/// <summary>
/// Minimal SH-4 decoder that follows one function and collects the 32-bit constants it loads with <c>mov.l @(disp,PC),Rn</c>
/// plus the targets of <c>bsr</c>. It is not a disassembler: it only needs the pointers a load function mentions (models, other
/// functions). The function ends at the first <c>rts</c>/<c>jmp @Rn</c>/<c>rte</c> that no earlier forward branch jumps past.
/// </summary>
public static class Sh4Scanner
{
    /// <summary>Upper bound on the bytes decoded for one function.</summary>
    public const int MaxFunctionBytes = 0x1000;

    public static List<uint> Constants(MemoryImage image, uint function)
    {
        var values = new List<uint>();
        uint maxTarget = function;
        for (uint pc = function; pc < function + MaxFunctionBytes && image.TryU16(pc, out ushort op); pc += 2)
        {
            int hi = op >> 12;
            if (hi == 0xD)
            {
                uint lit = ((pc & ~3u) + 4) + (uint)((op & 0xFF) * 4);
                if (image.TryU32(lit, out uint v) && !values.Contains(v)) values.Add(v);
            }
            else if (hi == 0xA || hi == 0xB)
            {
                int disp = (op & 0x800) != 0 ? (op & 0xFFF) - 0x1000 : op & 0xFFF;
                uint target = (uint)((int)pc + 4 + disp * 2);
                if (hi == 0xB && !values.Contains(target)) values.Add(target);
                if (hi == 0xA) maxTarget = Math.Max(maxTarget, target);
            }
            else if (hi == 0x8 && (op & 0x0F00) is 0x0900 or 0x0B00 or 0x0D00 or 0x0F00)
            {
                int disp = (sbyte)(op & 0xFF);
                maxTarget = Math.Max(maxTarget, (uint)((int)pc + 4 + disp * 2));
            }
            else if (op == 0x000B || op == 0x002B || (op & 0xF0FF) == 0x402B)
            {
                // Return or tail jump: the delay slot is the next instruction. Stop when no branch reaches beyond it.
                if (pc + 4 > maxTarget) { ScanSlot(image, pc + 2, values); break; }
            }
        }
        return values;
    }

    private static void ScanSlot(MemoryImage image, uint pc, List<uint> values)
    {
        if (image.TryU16(pc, out ushort op) && (op >> 12) == 0xD)
        {
            uint lit = ((pc & ~3u) + 4) + (uint)((op & 0xFF) * 4);
            if (image.TryU32(lit, out uint v) && !values.Contains(v)) values.Add(v);
        }
    }
}
