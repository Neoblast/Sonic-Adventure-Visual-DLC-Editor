// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
namespace SA1DLC.Core.Vms;

public static class VmsChecksum
{
    /// <summary>
    /// DLC payload checksum stored at 0x2AC: the bitwise NOT of the sum of all bytes treated as signed
    /// (sbyte), accumulated in 32 bits. Trailing zero padding does not change the value.
    /// </summary>
    public static uint ComputeSignedSum(ReadOnlySpan<byte> data)
    {
        uint sum = 0;
        foreach (byte b in data) sum += (uint)(int)(sbyte)b;
        return ~sum;
    }
}
