using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NIM_Plugin.Language;

namespace NIMEngine.Language
{
    public class SimplifiedChineseHelper : I_Language
    {
        public string Code { get; } = "zh-CN";
        public string LanguageName { get; } = "SimplifiedChinese";
        public double PassScore { get; set; } = 0.5;

        public float Version { get; set; } = 1.2f;

        private static readonly HashSet<string> StopWords =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "我","你","他","她","它","我们","你们","他们","她们","它们","咱们",
            "自己","别人","大家","谁","什么","哪","哪儿","哪里","这","那","这些","那些",
            "和","与","及","或","或者","但","但是","可是","然而","不过","因为","所以",
            "如果","虽然","即使","既然","只要","只有","而且","并且","然后","接着","于是",
            "的","地","得","了","着","过","吗","呢","吧","啊","呀","嘛","哦","嗯",
            "是","不","没","没有","别","被","把","给","让","叫","对","向","从","到",
            "在","于","以","为","为了","关于","对于","按照","根据","通过","经过",
            "沿着","朝着","随着","除了","包括","除非","作为",
            "很","非常","太","更","最","都","也","还","又","再","才","就","只","仅",
            "已经","曾经","正在","将要","马上","立刻","刚","刚刚","常常","经常",
            "总是","一直","永远","从来","偶尔","有时","大概","也许","可能","一定",
            "一","二","三","四","五","六","七","八","九","十","百","千","万","亿",
            "些","个","位","名","件","条","只","张","本","次","回","遍","种","类"
        };

        private static readonly Regex CjkCharRegex = new Regex(@"[\u4E00-\u9FFF]", RegexOptions.Compiled);
        private static readonly Regex CjkExtARegex = new Regex(@"[\u3400-\u4DBF]", RegexOptions.Compiled);
        private static readonly Regex CjkCompatRegex = new Regex(@"[\uF900-\uFAFF]", RegexOptions.Compiled);

        private static readonly Regex ScriptLetterRegex = new Regex(@"[\p{L}]", RegexOptions.Compiled);

        private static readonly Regex SimplifiedOnlyRegex = new Regex(
            @"[这个们说时国会发对为与从东门马鸟龙见觉学习问题电话车买卖长开关头]",
            RegexOptions.Compiled);

        private static readonly Regex TraditionalOnlyRegex = new Regex(
            @"[這個們說時國會發對為與從東門馬鳥龍見覺學習問題電話車買賣長開關頭]",
            RegexOptions.Compiled);

        private static readonly Regex JapaneseKanaRegex = new Regex(@"[\u3040-\u30FF]", RegexOptions.Compiled);
        private static readonly Regex KoreanHangulRegex = new Regex(@"[\uAC00-\uD7AF\u1100-\u11FF]", RegexOptions.Compiled);

        public HashSet<string> GetStopWords()
        {
            return StopWords;
        }

        private static int CountCjkChars(string Input)
        {
            return CjkCharRegex.Matches(Input).Count
                 + CjkExtARegex.Matches(Input).Count
                 + CjkCompatRegex.Matches(Input).Count;
        }

        public bool IsProbablyMatch(string Input)
        {
            return GetProbability(Input) >= PassScore;
        }

        /// <summary>
        /// Returns a score from 0 to 1. A score of PassScore or higher is a match.
        /// </summary>
        /// <param name="Input">Input text</param>
        public double GetProbability(string Input)
        {
            const double MinCjkRatio = 0.3;
            const double StrictCjkRatio = 0.5;   // threshold for high-confidence Chinese
            const double MaxFailScore = 0.49;
            const double KeywordBonus = 0.1;
            const double VariantSignalScore = 0.65;
            const double DbHitBonus = 0.15;

            if (string.IsNullOrWhiteSpace(Input))
                return 0;

            int LetterCount = ScriptLetterRegex.Matches(Input).Count;
            if (LetterCount == 0)
                return 0;

            int CjkCount = CountCjkChars(Input);
            double CjkRatio = (double)CjkCount / LetterCount;

            // ---------- 1. Hard reject: non-CJK dominant ----------
            // Inputs dominated by Latin/Cyrillic/etc. have a low CJK ratio and are rejected
            // immediately, before any bonus logic can run.
            if (CjkRatio < MinCjkRatio)
                return Math.Min(MaxFailScore, MaxFailScore * CjkRatio / MinCjkRatio);

            // ---------- 2. Hard reject: Japanese kana / Korean hangul ----------
            if (JapaneseKanaRegex.IsMatch(Input) || KoreanHangulRegex.IsMatch(Input))
                return Math.Min(MaxFailScore, MaxFailScore * CjkRatio / MinCjkRatio);

            // ---------- 3. Hard reject: Traditional Chinese dominant ----------
            bool HasSimplified = SimplifiedOnlyRegex.IsMatch(Input);
            bool HasTraditional = TraditionalOnlyRegex.IsMatch(Input);

            if (!HasSimplified && HasTraditional)
                return MaxFailScore;

            // ---------- 4. Plugin verdict ----------
            bool? HasTraditionalByPlugin = null;
            if (bool.TryParse(NIM_Engine.InvokePluginMethod("IsTraditionalChinese", new object[1] { Input }), out bool IsTraditional))
            {
                HasTraditionalByPlugin = IsTraditional;
                // Plugin says "is Traditional" -> reject.
                if (IsTraditional)
                    return MaxFailScore;
                // Plugin says "not Traditional" is only a weak Simplified signal when the
                // CJK ratio is high enough; it never adds an unconditional DbHitBonus.
            }

            // ---------- 5. Base score driven by CJK ratio ----------
            double Score = PassScore + (1 - PassScore) * (CjkRatio - MinCjkRatio) / (1 - MinCjkRatio);

            // Simplified-only character hit -> strong signal.
            if (HasSimplified)
                Score = Math.Max(Score, VariantSignalScore);

            // Plugin confirms "not Traditional" AND CJK ratio is high -> Simplified signal.
            if (HasTraditionalByPlugin == false && CjkRatio >= StrictCjkRatio)
            {
                Score = Math.Max(Score, VariantSignalScore);
                Score = Math.Min(1.0, Score + DbHitBonus);
            }

            // ---------- 6. Stop-word bonus (CJK-dominant input only, multi-char words only) ----------
            int KeywordHits = StopWords.Count(w => w.Length >= 2 && Input.Contains(w));
            if (KeywordHits >= 1)
                Score = Math.Min(1.0, Math.Max(Score, PassScore) + KeywordBonus * KeywordHits);

            return Math.Min(1.0, Score);
        }
    }
}