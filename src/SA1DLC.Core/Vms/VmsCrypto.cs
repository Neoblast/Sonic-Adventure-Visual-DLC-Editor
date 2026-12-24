// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
namespace SA1DLC.Core.Vms;

/// <summary>
/// The rolling XOR/add scheme Sega applied to Sonic Adventure DLC and ranking data.
/// The transform is its own inverse (a XOR with a key stream), so one method serves both directions.
/// </summary>
public static class VmsCrypto
{
    private static readonly byte[] XorKey = { 0x41, 0x54, 0x45, 0x5A };
    private static readonly byte[] AddKey = { 0x41, 0x4E, 0x41, 0x4E };

    /// <summary>Transforms whole 4-byte words in place. A trailing partial word is left untouched.</summary>
    public static void Transform(Span<byte> data)
    {
        Span<byte> state = stackalloc byte[4];
        int words = data.Length / 4;
        for (int i = 0; i < words; i++)
        {
            int carry = 0;
            for (int j = 0; j < 4; j++)
            {
                int idx = i * 4 + j;
                data[idx] = (byte)(data[idx] ^ state[j] ^ XorKey[j]);
                int next = state[j] + AddKey[j] + carry;
                carry = next >> 8;
                state[j] = (byte)next;
            }
        }
    }

    public static void Decrypt(Span<byte> data) => Transform(data);

    public static void Encrypt(Span<byte> data) => Transform(data);
}
