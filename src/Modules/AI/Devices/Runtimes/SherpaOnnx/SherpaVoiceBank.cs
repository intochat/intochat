using System.Collections.Frozen;

namespace IntoChat.OS.Modules.Devices.Runtimes.SherpaOnnx;

internal static partial class SherpaModels
{
    public static readonly FrozenDictionary<string, int> Speakers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
    {
        ["af_alloy"] = 0, ["af_aoede"] = 1, ["af_bella"] = 2, ["af_heart"] = 3, ["af_jessica"] = 4,
        ["af_kore"] = 5, ["af_nicole"] = 6, ["af_nova"] = 7, ["af_river"] = 8, ["af_sarah"] = 9,
        ["af_sky"] = 10, ["am_adam"] = 11, ["am_echo"] = 12, ["am_eric"] = 13, ["am_fenrir"] = 14,
        ["am_liam"] = 15, ["am_michael"] = 16, ["am_onyx"] = 17, ["am_puck"] = 18, ["am_santa"] = 19,
        ["bf_alice"] = 20, ["bf_emma"] = 21, ["bf_isabella"] = 22, ["bf_lily"] = 23, ["bm_daniel"] = 24,
        ["bm_fable"] = 25, ["bm_george"] = 26, ["bm_lewis"] = 27, ["ef_dora"] = 28, ["em_alex"] = 29,
        ["ff_siwis"] = 30, ["hf_alpha"] = 31, ["hf_beta"] = 32, ["hm_omega"] = 33, ["hm_psi"] = 34,
        ["if_sara"] = 35, ["im_nicola"] = 36, ["jf_alpha"] = 37, ["jf_gongitsune"] = 38, ["jf_nezumi"] = 39,
        ["jf_tebukuro"] = 40, ["jm_kumo"] = 41, ["pf_dora"] = 42, ["pm_alex"] = 43, ["pm_santa"] = 44,
        ["zf_xiaobei"] = 45, ["zf_xiaoni"] = 46, ["zf_xiaoxiao"] = 47, ["zf_xiaoyi"] = 48, ["zm_yunjian"] = 49,
        ["zm_yunxi"] = 50, ["zm_yunxia"] = 51, ["zm_yunyang"] = 52, ["em_santa"] = 53,
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    public static readonly FrozenDictionary<string, int> PersonaAliases = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
    {
        ["heart"] = 3, ["bella"] = 2, ["nicole"] = 6, ["nova"] = 7, ["sarah"] = 9, ["sky"] = 10,
        ["marin"] = 3, ["coral"] = 2, ["shimmer"] = 6, ["alloy"] = 0, ["aoede"] = 1, ["kore"] = 5,
        ["sage"] = 21, ["emma"] = 21, ["lily"] = 23, ["echo"] = 12, ["fenrir"] = 14, ["michael"] = 16,
        ["onyx"] = 17, ["puck"] = 18, ["cedar"] = 16, ["ash"] = 15, ["verse"] = 24, ["ballad"] = 26,
        ["fable"] = 25, ["charon"] = 26, ["daniel"] = 24, ["george"] = 26,
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    public static readonly FrozenDictionary<string, int> SupertonicSpeakers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
    {
        ["m1"] = 0, ["m2"] = 1, ["m3"] = 2, ["m4"] = 3, ["m5"] = 4,
        ["f1"] = 5, ["f2"] = 6, ["f3"] = 7, ["f4"] = 8, ["f5"] = 9,
        ["af_heart"] = 5, ["heart"] = 5, ["marin"] = 5, ["af_bella"] = 6, ["bella"] = 6, ["coral"] = 6,
        ["bf_emma"] = 7, ["emma"] = 7, ["sage"] = 7, ["af_nova"] = 8, ["nova"] = 8, ["kore"] = 8,
        ["af_kore"] = 8, ["aoede"] = 9, ["af_aoede"] = 9, ["alloy"] = 5, ["af_alloy"] = 5,
        ["am_fenrir"] = 0, ["fenrir"] = 0, ["am_michael"] = 1, ["michael"] = 1, ["cedar"] = 1,
        ["bm_george"] = 2, ["george"] = 2, ["charon"] = 2, ["onyx"] = 2, ["am_onyx"] = 2,
        ["bm_daniel"] = 3, ["daniel"] = 3, ["verse"] = 3, ["puck"] = 4, ["am_puck"] = 4,
        ["echo"] = 4, ["am_echo"] = 4,
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
}
