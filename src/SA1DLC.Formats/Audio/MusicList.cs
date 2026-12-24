// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
namespace SA1DLC.Formats.Audio;
/// <summary>
/// Sound bank 15 of a DLC object: the game's ADX music. The id is the index in the game's music table (same order as SADX's
/// MusicIDs enum, ids 0-109; the file is SONICADV\&lt;name&gt;.ADX). Id 110 does not play anything: it stops the stage music
/// (SA Tools DLC Editor documentation). The samples agree: XMAS uses 68/70 (nights_a/nights_s), Y2K 84 (sonic_cd),
/// Samba 87 (ssracing), Kado and XMASJP 110. Id 69 (nights_k) has no file on the SA1 DC disc.
/// </summary>
public static class MusicList
{
    public const int Bank = 15;
    public const int StopMusicId = 110;
    public static readonly string[] Names = { "ADVAMY", "ADVBIG", "ADVE102", "ADVKNKLS", "ADVMILES", "ADVSONIC", "AMY", "BIG", "BOSSALL", "BOSSE101", "BOSSEVNT", "BOSSTRGT", "CASINO1", "CASINO2", "CASINO3", "CASINO4", "CHAO", "CHAOGOAL", "CHAOHALL", "CHAORACE", "CHAOS", "CHAOS_6", "CHAOS_P1", "CHAOS_P2", "CHARACTR", "CIRCUIT", "CONTINUE", "E102", "ECOAST1", "ECOAST2", "ECOAST3", "EGCARER1", "EGCARER2", "EGGMAN", "EGGMBL23", "EGGROBO", "EVTBGM00", "EVTBGM01", "EVTBGM02", "EVTBGM03", "EVTBGM04", "EVTBGM05", "FINALEG1", "FINALEG2", "FISHGET", "FISHING", "FISHMISS", "HAMMER", "HIGHWAY1", "HIGHWAY2", "HIGHWAY3", "HURRYUP", "ICECAP1", "ICECAP2", "ICECAP3", "INVNCIBL", "ITEM1", "JINGLE_1", "JINGLE_2", "JINGLE_3", "JINGLE_4", "JINGLE_5", "KNUCKLES", "LSTWRLD1", "LSTWRLD2", "LSTWRLD3", "MAINTHEM", "MSTCLN", "NIGHTS_A", "NIGHTS_K", "NIGHTS_S", "ONE_UP", "OPTION", "REDMNTN1", "REDMNTN2", "RNDCLEAR", "S_SQUARE", "SANDHILL", "SCRAMBLE", "SHELTER1", "SHELTER2", "SKYDECK1", "SKYDECK2", "SONIC", "SONIC_CD", "SPEEDUP", "SPRSONIC", "SSRACING", "TAILS", "THEAMY", "THEBIG", "THEE102", "THEKNKLS", "THEMILES", "THESONIC", "TICAL", "TIMER", "TITL_EGG", "TITL_MR1", "TITL_MR2", "TITL_SS", "TITLE", "TITLE2", "TRIAL", "TWNKLPK1", "TWNKLPK2", "TWNKLPK3", "WNDYVLY1", "WNDYVLY2", "WNDYVLY3" };
    /// <summary>ADX file name for a music id, or null when the id is outside the table.</summary>
    public static string? FileFor(int id) => id >= 0 && id < Names.Length ? Names[id] + ".ADX" : null;
}
