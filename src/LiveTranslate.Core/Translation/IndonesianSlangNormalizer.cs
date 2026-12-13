using System.Text.Json;
using System.Text.RegularExpressions;

namespace LiveTranslate.Core.Translation;

/// <summary>
/// Local pre-processor that expands Indonesian casual/gaming abbreviations and maps
/// target-language gaming slang without softening raw tone.
/// </summary>
public static class IndonesianSlangNormalizer
{
    private static readonly Dictionary<string, string> BaseIndonesianMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["gw"] = "aku",
        ["gue"] = "aku",
        ["gua"] = "aku",
        ["aq"] = "aku",
        ["lu"] = "kamu",
        ["lo"] = "kamu",
        ["elu"] = "kamu",
        ["elo"] = "kamu",
        ["km"] = "kamu",
        ["kmu"] = "kamu",
        ["yg"] = "yang",
        ["dg"] = "dengan",
        ["dgn"] = "dengan",
        ["utk"] = "untuk",
        ["sm"] = "sama",
        ["dr"] = "dari",
        ["tp"] = "tapi",
        ["kl"] = "kalau",
        ["klo"] = "kalau",
        ["kalo"] = "kalau",
        ["krn"] = "karena",
        ["karna"] = "karena",
        ["jd"] = "jadi",
        ["jg"] = "juga",
        ["aj"] = "saja",
        ["aja"] = "saja",
        ["doang"] = "cuma",
        ["bs"] = "bisa",
        ["trs"] = "terus",
        ["trus"] = "terus",
        ["ntar"] = "nanti",
        ["tar"] = "nanti",
        ["skrg"] = "sekarang",
        ["skg"] = "sekarang",
        ["bntr"] = "sebentar",
        ["bentar"] = "sebentar",
        ["org"] = "orang",
        ["byk"] = "banyak",
        ["bnyak"] = "banyak",
        ["dkt"] = "dekat",
        ["msh"] = "masih",
        ["sdh"] = "sudah",
        ["udh"] = "sudah",
        ["udah"] = "sudah",
        ["dah"] = "sudah",
        ["blm"] = "belum",
        ["belom"] = "belum",
        ["tdk"] = "tidak",
        ["gk"] = "tidak",
        ["ga"] = "tidak",
        ["gak"] = "tidak",
        ["ngga"] = "tidak",
        ["nggak"] = "tidak",
        ["kagak"] = "tidak",
        ["kgk"] = "tidak",
        ["g"] = "tidak",
        ["bkn"] = "bukan",
        ["bgt"] = "banget",
        ["bngt"] = "banget",
        ["emg"] = "memang",
        ["emang"] = "memang",
        ["knp"] = "kenapa",
        ["gmn"] = "gimana",
        ["gt"] = "begitu",
        ["gitu"] = "begitu",
        ["gni"] = "begini",
        ["gini"] = "begini",
        ["kyk"] = "kayak",
        ["kek"] = "kayak",
        ["bnr"] = "benar",
        ["bener"] = "benar",
        ["beneran"] = "serius",
        ["smua"] = "semua",
        ["dpt"] = "dapat",
        ["pny"] = "punya",
        ["tw"] = "tahu",
        ["tau"] = "tahu",
        ["ttg"] = "tentang",
        ["plis"] = "tolong",
        ["pls"] = "tolong",
        ["makasih"] = "terima kasih",
        ["mksh"] = "terima kasih",
        ["maap"] = "maaf",
        ["gpp"] = "tidak apa-apa",
        ["gapapa"] = "tidak apa-apa",
        ["mager"] = "malas",
        ["gabut"] = "bosan",
        ["santuy"] = "santai",
        ["sabi"] = "bisa",
        ["ngakak"] = "ketawa",
        ["wkwk"] = "haha",
        ["wkwkwk"] = "haha",
        ["kwkw"] = "haha",
        ["kocak"] = "lucu banget",
        ["gokil"] = "gila keren",
        ["mantul"] = "mantap",
        ["kepo"] = "ingin tahu",
        ["otw"] = "di jalan",
        ["btw"] = "ngomong-ngomong",
        ["nyesel"] = "menyesal",
        ["capek"] = "lelah",
        ["cape"] = "lelah",
        ["bete"] = "kesal",
        ["bt"] = "kesal",
        ["males"] = "malas",
        ["laper"] = "lapar",
        ["bikin"] = "buat",
        ["bilang"] = "katakan",
        ["liat"] = "lihat",
        ["denger"] = "dengar",
        ["pake"] = "pakai",
        ["ngapain"] = "lagi apa",
        ["ngomong"] = "bicara",
        ["cabut"] = "pergi",
        ["nyari"] = "cari",
        ["ketemu"] = "bertemu",
        ["tolongin"] = "tolong",
        ["temenin"] = "temani",

        // Swear and trash-talk abbreviations kept raw.
        ["gblk"] = "goblok",
        ["tll"] = "tolol",
        ["bgst"] = "bangsat",
        ["anjg"] = "anjing",
        ["ajg"] = "anjing",
        ["anj"] = "anjing",
        ["bct"] = "bacot",
        ["kntl"] = "kontol",
        ["mmk"] = "memek",
        ["ngntd"] = "ngentot",
        ["jncok"] = "jancok",
        ["jancuk"] = "jancok",
        ["cok"] = "sialan",
        ["cuk"] = "sialan",
        ["bjir"] = "anjir",
        ["njir"] = "anjir",
        ["anjrit"] = "anjir",
        ["woy"] = "woi",
        ["cuy"] = "bro",
        ["coy"] = "bro",
        ["bre"] = "bro"
    };

    private static readonly Dictionary<string, Dictionary<string, string>> TargetGamingMaps = new(StringComparer.OrdinalIgnoreCase)
    {
        // Tagalog
        ["tl"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["goblok"] = "bobo", ["bego"] = "bobo", ["oon"] = "bobo",
            ["tolol"] = "tanga", ["bangsat"] = "gago", ["bajingan"] = "gago",
            ["anjing"] = "putangina", ["asu"] = "putangina", ["jancok"] = "putangina",
            ["anjir"] = "tangina", ["anjay"] = "tangina", ["kontol"] = "tite", ["ngentot"] = "putangina",
            ["bacot"] = "daldal", ["cupu"] = "bano", ["culun"] = "bano",
            ["beban"] = "pabuhat", ["ampas"] = "basura", ["sampah"] = "basura",
            ["hoki"] = "swerte lang", ["baper"] = "iyakin", ["mampus"] = "buti nga",
            ["cemen"] = "duwag", ["bocil"] = "bata", ["kuy"] = "tara", ["gaskeun"] = "tara", ["bro"] = "pre"
        },

        // Malay
        ["ms"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["goblok"] = "bodoh", ["bego"] = "bodoh", ["oon"] = "bodoh", ["tolol"] = "bodoh",
            ["bangsat"] = "celaka", ["bajingan"] = "celaka",
            ["anjing"] = "pukimak", ["asu"] = "pukimak", ["jancok"] = "pukimak", ["ngentot"] = "pukimak",
            ["anjir"] = "sial", ["anjay"] = "sial",
            ["bacot"] = "bising", ["cupu"] = "noob", ["culun"] = "noob",
            ["beban"] = "menyusahkan", ["ampas"] = "sampah", ["sampah"] = "sampah",
            ["hoki"] = "nasib je", ["baper"] = "koyak", ["mampus"] = "padan muka",
            ["cemen"] = "pengecut", ["bocil"] = "budak", ["kuy"] = "jom", ["gaskeun"] = "jom", ["bro"] = "bro"
        },

        // Thai
        ["th"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["goblok"] = "โง่", ["bego"] = "โง่", ["oon"] = "โง่", ["tolol"] = "โง่",
            ["bangsat"] = "เหี้ย", ["bajingan"] = "เหี้ย",
            ["anjing"] = "ไอ้เหี้ย", ["asu"] = "ไอ้เหี้ย", ["jancok"] = "ไอ้เหี้ย", ["ngentot"] = "ไอ้เหี้ย",
            ["anjir"] = "เชี่ย", ["anjay"] = "เชี่ย",
            ["bacot"] = "พูดมาก", ["cupu"] = "กาก", ["culun"] = "กาก",
            ["beban"] = "ตัวถ่วง", ["ampas"] = "ขยะ", ["sampah"] = "ขยะ",
            ["hoki"] = "ฟลุ๊ค", ["baper"] = "หัวร้อน", ["mampus"] = "สมน้ำหน้า",
            ["cemen"] = "ป๊อด", ["bocil"] = "เด็กน้อย", ["kuy"] = "ไปกัน", ["gaskeun"] = "ไปกัน", ["bro"] = "เพื่อน"
        },

        // Vietnamese
        ["vi"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["goblok"] = "ngu", ["bego"] = "ngu", ["oon"] = "ngu", ["tolol"] = "ngu",
            ["bangsat"] = "khốn nạn", ["bajingan"] = "khốn nạn",
            ["anjing"] = "đm", ["asu"] = "đm", ["jancok"] = "đm", ["ngentot"] = "đm",
            ["anjir"] = "vãi", ["anjay"] = "vãi",
            ["bacot"] = "nói nhiều", ["cupu"] = "gà", ["culun"] = "gà",
            ["beban"] = "tạ", ["ampas"] = "rác", ["sampah"] = "rác",
            ["hoki"] = "ăn may", ["baper"] = "cay cú", ["mampus"] = "đáng đời",
            ["cemen"] = "hèn", ["bocil"] = "trẻ trâu", ["kuy"] = "đi thôi", ["gaskeun"] = "đi thôi", ["bro"] = "ông"
        },

        // Japanese
        ["ja"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["goblok"] = "バカ", ["bego"] = "バカ", ["oon"] = "バカ", ["tolol"] = "アホ",
            ["bangsat"] = "クソ野郎", ["bajingan"] = "クソ野郎",
            ["anjing"] = "クソ", ["asu"] = "クソ", ["jancok"] = "クソ", ["ngentot"] = "クソ",
            ["anjir"] = "やばい", ["anjay"] = "やばい",
            ["bacot"] = "うるさい", ["cupu"] = "雑魚", ["culun"] = "雑魚",
            ["beban"] = "足手まとい", ["ampas"] = "ゴミ", ["sampah"] = "ゴミ",
            ["hoki"] = "運だけ", ["baper"] = "キレすぎ", ["mampus"] = "ざまあ",
            ["cemen"] = "ビビり", ["bocil"] = "ガキ", ["kuy"] = "行こう", ["gaskeun"] = "行こう", ["bro"] = "おい"
        },

        // Korean
        ["ko"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["goblok"] = "병신", ["bego"] = "바보", ["oon"] = "바보", ["tolol"] = "병신",
            ["bangsat"] = "개새끼", ["bajingan"] = "개새끼",
            ["anjing"] = "씨발", ["asu"] = "씨발", ["jancok"] = "씨발", ["ngentot"] = "씨발",
            ["anjir"] = "미친", ["anjay"] = "미친",
            ["bacot"] = "닥쳐", ["cupu"] = "허접", ["culun"] = "허접",
            ["beban"] = "트롤", ["ampas"] = "쓰레기", ["sampah"] = "쓰레기",
            ["hoki"] = "운빨", ["baper"] = "부들부들", ["mampus"] = "꼬시다",
            ["cemen"] = "쫄보", ["bocil"] = "급식", ["kuy"] = "가자", ["gaskeun"] = "가자", ["bro"] = "야"
        },

        // Chinese Simplified
        ["zh-CN"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["goblok"] = "傻逼", ["bego"] = "傻逼", ["oon"] = "傻逼", ["tolol"] = "白痴",
            ["bangsat"] = "混蛋", ["bajingan"] = "混蛋",
            ["anjing"] = "操", ["asu"] = "操", ["jancok"] = "操", ["ngentot"] = "操",
            ["anjir"] = "卧槽", ["anjay"] = "卧槽",
            ["bacot"] = "闭嘴", ["cupu"] = "菜鸟", ["culun"] = "菜鸟",
            ["beban"] = "坑货", ["ampas"] = "垃圾", ["sampah"] = "垃圾",
            ["hoki"] = "纯属运气", ["baper"] = "破防", ["mampus"] = "活该",
            ["cemen"] = "怂货", ["bocil"] = "小学生", ["kuy"] = "走起", ["gaskeun"] = "走起", ["bro"] = "兄弟"
        },

        // Chinese Traditional
        ["zh-TW"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["goblok"] = "白痴", ["bego"] = "白痴", ["oon"] = "白痴", ["tolol"] = "智障",
            ["bangsat"] = "混帳", ["bajingan"] = "混帳",
            ["anjing"] = "幹", ["asu"] = "幹", ["jancok"] = "幹", ["ngentot"] = "幹",
            ["anjir"] = "靠", ["anjay"] = "靠",
            ["bacot"] = "閉嘴", ["cupu"] = "菜雞", ["culun"] = "菜雞",
            ["beban"] = "雷包", ["ampas"] = "垃圾", ["sampah"] = "垃圾",
            ["hoki"] = "純運氣", ["baper"] = "破防", ["mampus"] = "活該",
            ["cemen"] = "俗辣", ["bocil"] = "屁孩", ["kuy"] = "走起", ["gaskeun"] = "走起", ["bro"] = "兄弟"
        },

        // English
        ["en"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["goblok"] = "dumbass", ["tolol"] = "idiot", ["bego"] = "stupid", ["oon"] = "stupid",
            ["bangsat"] = "bastard", ["bajingan"] = "bastard",
            ["anjing"] = "fuck", ["asu"] = "fuck", ["jancok"] = "fuck", ["ngentot"] = "fuck",
            ["anjir"] = "damn", ["anjay"] = "damn",
            ["bacot"] = "all talk", ["cupu"] = "trash", ["culun"] = "noob",
            ["beban"] = "deadweight", ["ampas"] = "dogshit", ["sampah"] = "trash",
            ["hoki"] = "pure luck", ["baper"] = "salty", ["mampus"] = "get wrecked",
            ["cemen"] = "coward", ["bocil"] = "kid", ["kuy"] = "let's go", ["gaskeun"] = "let's go"
        }
    };

    private static readonly Regex WordTokenRegex = new(@"\b[a-zA-Z]+\b", RegexOptions.Compiled);
    private static readonly Regex PlaceholderRegex = new(@"[\[\【]\s*(\d+)\s*[\]\】]", RegexOptions.Compiled);
    private static Dictionary<string, string>? _customMapCache;
    private static DateTime _customMapLastWriteUtc;

    public sealed record ShieldedText(string TextForMt, IReadOnlyList<string> Replacements);

    /// <summary>
    /// Expands Indonesian abbreviations and shields target-specific slang behind [0], [1], ...
    /// placeholders so MT providers do not censor or drop them; pair with RestoreShield().
    /// </summary>
    public static ShieldedText PrepareWithShield(string text, string? targetLang = null, string? customSlangFilePath = null)
    {
        if (string.IsNullOrWhiteSpace(text))
            return new ShieldedText(text, []);

        var customMap = LoadCustomMap(customSlangFilePath);
        Dictionary<string, string>? targetGamingMap = null;
        if (!string.IsNullOrWhiteSpace(targetLang))
        {
            TargetGamingMaps.TryGetValue(targetLang, out targetGamingMap);
        }

        var replacements = new List<string>();

        string shielded = WordTokenRegex.Replace(text, match =>
        {
            string token = match.Value;

            if (customMap is not null && customMap.TryGetValue(token, out string? customReplacement))
            {
                int idx = replacements.Count;
                replacements.Add(MatchCase(token, customReplacement));
                return $"[{idx}]";
            }

            string expanded = BaseIndonesianMap.TryGetValue(token, out string? baseRep) ? baseRep : token;

            if (targetGamingMap is not null)
            {
                if (targetGamingMap.TryGetValue(token, out string? directGaming))
                {
                    int idx = replacements.Count;
                    replacements.Add(MatchCase(token, directGaming));
                    return $"[{idx}]";
                }
                if (targetGamingMap.TryGetValue(expanded, out string? expandedGaming))
                {
                    int idx = replacements.Count;
                    replacements.Add(MatchCase(token, expandedGaming));
                    return $"[{idx}]";
                }
            }

            if (!string.Equals(expanded, token, StringComparison.Ordinal))
                return MatchCase(token, expanded);

            if (token.Length >= 4 && token.StartsWith("wkwk", StringComparison.OrdinalIgnoreCase))
                return MatchCase(token, "haha");

            return token;
        });

        return new ShieldedText(shielded, replacements);
    }

    public static string RestoreShield(string translatedText, IReadOnlyList<string> replacements)
    {
        if (string.IsNullOrEmpty(translatedText) || replacements.Count == 0)
            return translatedText;

        return PlaceholderRegex.Replace(translatedText, match =>
        {
            if (int.TryParse(match.Groups[1].Value, out int idx) && idx >= 0 && idx < replacements.Count)
                return replacements[idx];
            return match.Value;
        });
    }

    public static string Normalize(string text, string? targetLang = null, string? customSlangFilePath = null)
    {
        var shielded = PrepareWithShield(text, targetLang, customSlangFilePath);
        return RestoreShield(shielded.TextForMt, shielded.Replacements);
    }

    private static string MatchCase(string original, string replacement)
    {
        if (string.IsNullOrEmpty(replacement))
            return replacement;

        if (original.Length > 1 && original.All(char.IsUpper))
            return replacement.ToUpperInvariant();

        if (char.IsUpper(original[0]))
            return char.ToUpperInvariant(replacement[0]) + replacement[1..];

        return replacement;
    }

    private static Dictionary<string, string>? LoadCustomMap(string? customPath)
    {
        try
        {
            string path = string.IsNullOrWhiteSpace(customPath)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LiveTranslate", "slang.json")
                : customPath;

            if (!File.Exists(path))
                return null;

            DateTime lastWrite = File.GetLastWriteTimeUtc(path);
            if (_customMapCache is not null && lastWrite == _customMapLastWriteUtc)
                return _customMapCache;

            string json = File.ReadAllText(path);
            var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            if (parsed is null)
                return null;

            _customMapCache = new Dictionary<string, string>(parsed, StringComparer.OrdinalIgnoreCase);
            _customMapLastWriteUtc = lastWrite;
            return _customMapCache;
        }
        catch
        {
            return null;
        }
    }
}
