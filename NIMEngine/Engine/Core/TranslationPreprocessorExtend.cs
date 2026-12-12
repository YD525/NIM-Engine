using System;
using System.Text;
using System.Text.RegularExpressions;
using NIM_Plugin.Link;
using NIM_Plugin.Translate;
using NIMEngine.Memory;
using NIMEngine.Translate;

namespace NIMEngine.Engine
{
    public class TranslationPreprocessorExtend
    {
        public static void UnifiedSymbols(I_LinkProvider<string, I_P_String> Link, string GetKey, string TransData)
        {
            string NewStr = TransData;

            new TranslationPreprocessor().NormalizePunctuation(ref NewStr);

            if (Regex.Replace(NewStr, @"\s+", "").Length > 0)
            {
                Link[GetKey] = new P_String(NewStr,0);
            }
            else
            {
                Link[GetKey] = new P_String(string.Empty,0);
            }
        }

        public string ReturnStr(string Str)
        {
            if (string.IsNullOrWhiteSpace(Str.Replace("　", "").Replace(" ", "")))
            {
                return string.Empty;
            }
            else
            {
                return Str;
            }
        }

        public bool IsProbablyString(string str)
        {
            if (string.IsNullOrEmpty(str))
                return false;

            int zeroCount = 0;
            foreach (char c in str)
            {
                if (c == '\0')
                    zeroCount++;
            }

            if (zeroCount > str.Length / 4)
                return false;

            int printable = 0;
            int scanned = 0;

            foreach (char c in str)
            {
                if (c == '\0') break;
                scanned++;

                if ((c >= 0x20 && c <= 0x7E) || c == '\n' || c == '\r' || c == '\t' || c >= 0x80)
                {
                    printable++;
                }
            }

            if (printable == 0)
                return false;

            if (printable * 2 < scanned)
                return false;

            bool IsHexChar(char c) =>
                char.IsDigit(c) || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');

            int hexLike = 0;
            foreach (char c in str.Substring(0, scanned))
            {
                if (IsHexChar(c) || c == '-')
                    hexLike++;
            }

            if (hexLike == scanned)
                return false;

            return true;
        }
        public bool HasUnicodeEscape(string Text)
        {
            return Regex.IsMatch(Text, @"\\u[0-9a-fA-F]{4}");
        }

        /// <summary>
        /// Remove invisible characters, convert full-width characters to half-width characters, and remove certain special symbols.
        /// </summary>
        /// <returns></returns>
        public void OptimizeStrings(ref string Input)
        {
            NormalizePunctuation(ref Input);
            RemoveInvisibleCharacters(ref Input);
            //ConditionalSplitCamelCase(ref Input);
            ProcessEscapeCharacters(ref Input);
            ProcessEmptyEndLine(ref Input);
        }

        public bool IsNumeric(string Input)
        {
            if (string.IsNullOrWhiteSpace(Input))
                return false;

            return double.TryParse(Input.Trim(), out _);
        }

        /// <summary>
        /// Removes common invisible Unicode characters from the input string.
        /// These include zero-width spaces, non-breaking spaces, and similar hidden characters
        /// that might interfere with text processing.
        /// </summary>
        /// <param name="Input">The string to be cleaned (passed by reference).</param>
        public void RemoveInvisibleCharacters(ref string Input)
        {
            if (string.IsNullOrEmpty(Input))
            {
                return;
            }
            //Remove common "invisible" characters
            var InvisibleChars = new[] { '\u200B', '\u200C', '\u200D', '\uFEFF', '\u00A0', '\u200b' };
            foreach (var Char in InvisibleChars)
            {
                Input = Input.Replace(Char.ToString(), "");
            }

            Input = Input.Replace(@"\t", "");
        }

        /// <summary>
        /// Trims trailing newline characters from the translated text.
        /// Removes either CRLF ("\r\n") or LF ("\n") at the end of the string.
        /// </summary>
        /// <param name="TransText">The translated text to process (passed by reference).</param>
        public void ProcessEmptyEndLine(ref string TransText)
        {
            TransText = Regex.Replace(TransText, @"((\r\n)|\n|\\n)+$", "");
        }

        /// <summary>
        /// Normalizes Chinese punctuation marks to their standard English equivalents.
        /// This ensures consistency in translated output, especially when targeting English text.
        /// </summary>
        /// <param name="Str">The string to normalize (passed by reference).</param>
        public void NormalizePunctuation(ref string Str)
        {
            Str = Str.Replace("（", "(");
            Str = Str.Replace("）", ")");
            Str = Str.Replace("【", "[");
            Str = Str.Replace("】", "]");
            Str = Str.Replace("《", "<");
            Str = Str.Replace("》", ">");
            Str = Str.Replace("｛", "{");
            Str = Str.Replace("｝", "}");
            Str = Str.Replace("［", "[");
            Str = Str.Replace("］", "]");
            Str = Str.Replace("‘", "'");
            Str = Str.Replace("’", "'");
            Str = Str.Replace("“", "\"");
            Str = Str.Replace("”", "\"");
            Str = Str.Replace("＂", "\"");
            Str = Str.Replace("。", ".");
            Str = Str.Replace("，", ",");
            Str = Str.Replace("：", ":");
            Str = Str.Replace("；", ";");
            Str = Str.Replace("？", "?");
            Str = Str.Replace("！", "!");
            Str = Str.Replace("、", ",");
            Str = Str.Replace("·", ".");
            Str = Str.Replace("——", "--");
            Str = Str.Replace("—", "-");
            Str = Str.Replace("…", "...");
            Str = Str.Replace("　", " ");
        }

        public void StripOuterQuotes(ref string Input)
        {
            if (Input.Trim().Length == 0)
            {
                return;
            }
            int Start = 0;
            while (Start < Input.Length && (Input[Start] == '\\' || Input[Start] == '/' || Input[Start] == '"' || Input[Start] == '“' || Input[Start] == '”'))
            {
                Start++;
            }

            int End = Input.Length - 1;
            while (End >= Start && (Input[End] == '"' || Input[End] == '“' || Input[End] == '”'))
            {
                End--;
            }

            Input = Input.Substring(Start, End - Start + 1);
        }

        public bool HasOuterQuotes(string Input)
        {
            if (string.IsNullOrEmpty(Input) || Input.Length < 2)
                return false;

            char First = Input[0];
            char Last = Input[Input.Length - 1];

            return (IsQuote(First) && IsQuote(Last));
        }

        public bool IsOnlySymbolsAndSpaces(string Input)
        {
            return Regex.IsMatch(Input, @"^[\p{P}\p{S}\s]+$");
        }

        static bool IsQuote(char c)
        {
            return c == '"' || c == '“' || c == '”';
        }

        //public static void ConditionalSplitCamelCase(ref string Input)
        //{
        //    if (string.IsNullOrWhiteSpace(Input))
        //        return;

        //    if (!Input.Contains(" "))
        //    {
        //        Input = Regex.Replace(Input, @"([a-z])([A-Z])", "$1 $2");
        //        Input = Regex.Replace(Input, @"([a-zA-Z])([0-9])", "$1 $2");
        //        Input = Regex.Replace(Input, @"\s+", " ");

        //        Input = Input.Trim();
        //    }

        //    return;
        //}

        public static void ProcessEscapeCharacters(ref string Input)
        {
            Input = Regex.Replace(Input, @"\\n", "\n");
            Input = Regex.Replace(Input, @"\\t", "\t");
            Input = Regex.Replace(Input, @"\\r", "\r");
            Input = Regex.Replace(Input, @"\\b", "\b");
            Input = Regex.Replace(Input, @"\\f", "\f");
            Input = Regex.Replace(Input, @"\\""", "\"");
            Input = Regex.Replace(Input, @"\\'", "'");
            Input = Regex.Replace(Input, @"\\\\", "\\");
        }


        private static readonly Regex SplitRegex = new Regex("(<[^<>]+>|\\[[^\\[\\]]+\\])", RegexOptions.Compiled);
        public static string ToFullWidthSymbols(string Value,bool Ja = false)
        {
            if (string.IsNullOrEmpty(Value))
                return Value;

            var Parts = SplitRegex.Split(Value);
            var NStringBuilder = new StringBuilder(Value.Length);

            foreach (var Part in Parts)
            {
                if (Part.Length > 1 &&
                   ((Part[0] == '<' && Part[Part.Length - 1] == '>') ||
                   (Part[0] == '[' && Part[Part.Length - 1] == ']')))
                {
                    NStringBuilder.Append(Part);
                }
                else
                {
                    if (!Ja)
                    {
                        NStringBuilder.Append(ReplaceWithFullWidthSymbols(Part));
                    }
                    else
                    {
                        NStringBuilder.Append(ReplaceWithFullWidthSymbolsJA(Part));
                    }
                }
            }

            return NStringBuilder.ToString();
        }

        private static string ReplaceWithFullWidthSymbols(string Text)
        {
            return Text
                .Replace(",", "，")
                .Replace(".", "。")
                .Replace(":", "：")
                .Replace(";", "；")
                .Replace("!", "！")
                .Replace("?", "？");
        }

        private static string ReplaceWithFullWidthSymbolsJA(string Text)
        {
            return Text
                .Replace(",", "、")  
                .Replace(".", "。")  
                .Replace(":", "：")  
                .Replace(";", "；")
                // Note: In formal Japanese writing, exclamation marks and question marks remain half-width
                .Replace("!", "!")  
                .Replace("?", "?");
        }
    }
}
