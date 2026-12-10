using System.Collections.Generic;
using NIM_Plugin.Engine.Unit;
using NIMEngine.ADO;
using NIMEngine.Engine;
using NIMEngine.Language;
using NIMEngine.Memory;
using NIMEngine.P_Delegate;
using NIMEngine.Translate;
using NIMEngine.Unit;

namespace NIMEngine.Sequence
{
    public enum AggregationMode
    {
        Null = 0, Single = 1, Aggregation = 2
    }

    public class UnitSequence
    {
        public string Data = "";
        public bool CanSkip = false;//This indicates that the specified object can be skipped.
        public bool HasOuterQuotes = false;
        public bool CanSkipSleep = false;
        public bool HasPlaceholder = false;
        public int Step = 0;
        public bool CanUpdateDB = true;
        public TranslationPreprocessor Preprocessor = null;

        public UnitSequence(bool CanSkip)
        { 
            this.CanSkip = CanSkip;
        }
    }
    public static class UnitGroupUnitSequence
    {

        /// <summary>
        /// Strings at the beginning of the preprocessing translation stage
        /// </summary>
        /// <param name="Item"></param>
        /// <param name="Preprocessor"></param>
        public static void StartPreProcess(this UnitGroup Item,
            TranslationPreprocessor Preprocessor,
            P_Language From,P_Language To,
            out Dictionary<string,UnitSequence> Sequences)
        {
            Sequences = new Dictionary<string, UnitSequence>();

            for (int i = 0; i < Item.Units.Count; i++)
            { 
                var GetUnit = Item.Units[i];
                string Source = string.Copy(GetUnit.Original);

                Sequences.Add(GetUnit.Key,new UnitSequence(false));
                Sequences[GetUnit.Key].Step = 0;
                Sequences[GetUnit.Key].Preprocessor =TranslationPreprocessor.Clone(Preprocessor);

                if (Preprocessor.IsOnlySymbolsAndSpaces(Source))//Skip pure symbol content.
                {
                    Sequences[GetUnit.Key].Data = Source;
                    GetUnit.Translated = Sequences[GetUnit.Key].Data;
                    Sequences[GetUnit.Key].CanSkip = true;
                }
                else
                if (string.IsNullOrEmpty(Source))//SkipEmptyContent
                {
                    Sequences[GetUnit.Key].Data = Source;
                    GetUnit.Translated = Sequences[GetUnit.Key].Data;
                    Sequences[GetUnit.Key].CanSkip = true;
                }
                else
                if (Preprocessor.IsNumeric(Source))//Skip pure numbers
                {
                    Sequences[GetUnit.Key].Data = Source;
                    GetUnit.Translated = Sequences[GetUnit.Key].Data;
                    Sequences[GetUnit.Key].CanSkip = true;
                }

                if (!Sequences[GetUnit.Key].CanSkip)
                {
                    Sequences[GetUnit.Key].Step = 1;

                    string Content = Source;
                    Preprocessor.OptimizeStrings(ref Content);
                    Sequences[GetUnit.Key].HasOuterQuotes = Preprocessor.HasOuterQuotes(Content.Trim());

                    //Remove OuterQuotes
                    if (Sequences[GetUnit.Key].HasOuterQuotes)
                    {
                        Preprocessor.StripOuterQuotes(ref Content);
                    }

                    Sequences[GetUnit.Key].Data = Content;
                    GetUnit.Original = Sequences[GetUnit.Key].Data;
                }

            }
        }

        public static bool FindTranslatedCache(Translator TranslatorRef,I_BaseUnit GetUnit,P_Language From,P_Language To,string Source, ref Dictionary<string, UnitSequence> Sequences)
        {
            CacheCall Call = new CacheCall();
            Call.SendString = Source;

            string GetCacheStr = CloudDBCache.FindCache(TranslatorRef.GetFileUniqueKey(), GetUnit.Key, To);

            if (GetCacheStr.Trim().Length > 0)
            {
                Call.ReceiveString = GetCacheStr;

                Call.Log = "Cache From Database";

                Call.Output();

                Sequences[GetUnit.Key].CanSkipSleep = true;

                //Update AI memory
                if (Source.Length > 0 && NIM_Engine.Config.ContextEnable)
                {
                    AITranslationMemory.Instance.AddTranslation(From, To, GetUnit.Original, GetCacheStr);
                }

                Sequences[GetUnit.Key].Data = GetCacheStr;
                GetUnit.Translated = Sequences[GetUnit.Key].Data;
                Sequences[GetUnit.Key].CanSkip = true;
                return true;
            }
            if (NIM_Engine.Config.EnableGlobalSearch)
            {
                var MatchItem = CloudDBCache.Match(To, Source);
                if (MatchItem != null)
                {
                    Call.ReceiveString = GetCacheStr;
                    try
                    {
                        Call.Log = "Data available for translation was retrieved from the database. File:" + UniqueKeyHelper.RowidToOriginalKey(MatchItem.FileUniqueKey);
                    }
                    catch { }

                    Call.Output();

                    Sequences[GetUnit.Key].CanSkipSleep = true;

                    if (Source.Length > 0 && NIM_Engine.Config.ContextEnable)
                    {
                        AITranslationMemory.Instance.AddTranslation(From, To, GetUnit.Original, MatchItem.Result);
                    }

                    Sequences[GetUnit.Key].Data = MatchItem.Result;
                    GetUnit.Translated = Sequences[GetUnit.Key].Data;
                    Sequences[GetUnit.Key].CanSkip = true;
                    return true;
                }
            }

            return false;
        }
        /// <summary>
        /// The second stage involves matching the database.
        /// </summary>
        /// <param name="Item"></param>
        /// <param name="Preprocessor"></param>
        /// <param name="From"></param>
        /// <param name="To"></param>
        /// <param name="Sequences"></param>
        /// <param name="CanSkipSleep"></param>
        public static void CenterPreProcess(this UnitGroup Item,
          Translator TranslatorRef,P_Language From, P_Language To,
          ref Dictionary<string, UnitSequence> Sequences)
        {
            for (int i = 0; i < Item.Units.Count; i++)
            {
                var GetUnit = Item.Units[i];

                string Source = Sequences[GetUnit.Key].Data;
                var Preprocessor = Sequences[GetUnit.Key].Preprocessor;

                Sequences[GetUnit.Key].Step = 2;

                if (!Sequences[GetUnit.Key].CanSkip)
                {
                    if (FindTranslatedCache(TranslatorRef, GetUnit, From, To, Source, ref Sequences))
                    {
                        continue;
                    }
                }
            }
        }

        public static void StartGeneratePlaceholder(this UnitGroup Item,Translator TranslatorRef,P_Language From, P_Language To, ref Dictionary<string, UnitSequence> Sequences, 
         bool ForceReplace, bool ForceReplaceProtected)
        {
            for (int i = 0; i < Item.Units.Count; i++)
            {
                var GetUnit = Item.Units[i];
                var Preprocessor = Sequences[GetUnit.Key].Preprocessor;

                List<ReplaceTag> CustomWords = new List<ReplaceTag>();

                bool CanTrans = false;

                string Source = string.Copy(Sequences[GetUnit.Key].Data);

                if (NIM_Engine.Config.PreTranslateEnable)
                {
                    PreTranslateCall NPreTranslateCall = new PreTranslateCall();
                    NPreTranslateCall.Name = "Local Engine";
                    NPreTranslateCall.FromAI = false;
                    NPreTranslateCall.Key = Item.Key;

                    NPreTranslateCall.SendString = Source;

                    Source = Preprocessor.GeneratePlaceholderText(TranslatorRef.LastLoadFileName, From, To, Source, GetUnit.Type, out CanTrans, ForceReplace, ForceReplaceProtected);

                    CustomWords.Clear();
                    foreach (var GetWord in Preprocessor.ReplaceTags)
                    {
                        CustomWords.Add(GetWord);
                    }

                    NPreTranslateCall.ReceiveString = Source;

                    NPreTranslateCall.ReplaceTags = Preprocessor.ReplaceTags;

                    NPreTranslateCall.Output();

                    Sequences[GetUnit.Key].Data = Source;

                    GetUnit.Original = Sequences[GetUnit.Key].Data;

                    Sequences[GetUnit.Key].HasPlaceholder = Preprocessor.HasPlaceholder;

                    if (!CanTrans)
                    {
                        GetUnit.Original = GetUnit.GetRealOriginal();
                        Sequences[GetUnit.Key].Data = Preprocessor.RestoreFromPlaceholder(Source, To, true);
                        Sequences[GetUnit.Key].HasPlaceholder = false;
                        Sequences[GetUnit.Key].CanUpdateDB = false;

                        GetUnit.Translated = Sequences[GetUnit.Key].Data;
                        Sequences[GetUnit.Key].CanSkip = true;

                        TranslatorRef.AddAIMemory(GetUnit.GetRealOriginal(), Sequences[GetUnit.Key].Data);
                    }
                    else
                    {
                        Sequences[GetUnit.Key].CanSkip = false;
                    }
                }
                else
                {
                    Sequences[GetUnit.Key].CanSkip = false;
                    CanTrans = true;
                }
            }

            // In sequential dialogue mode (Type == 1), we must preserve the conversation order.
            // If a later dialogue cannot be skipped (i.e., it requires AI translation),
            // all preceding dialogues that were marked as skippable must be reverted and sent to AI as well.
            // Skipping earlier dialogues while keeping later ones would break the conversation flow and context continuity.
            // Therefore, once we encounter the first non-skippable unit, all previous units are forced to be processed by AI.
            if (Item.Bucket != null && Item.Bucket.Type == 1)
            {
                for (int i = 0; i < Item.Units.Count; i++)
                {
                    var GetUnit = Item.Units[i];
                    var CurrentSequence = Sequences[GetUnit.Key];

                    if (!CurrentSequence.CanSkip)
                    {
                        for (int j = 0; j < i; j++)
                        {
                            var PrevUnit = Item.Units[j];
                            var PrevSequence = Sequences[PrevUnit.Key];

                            if (PrevSequence.CanSkip)
                            {
                                PrevSequence.CanSkip = false;
                                PrevSequence.HasPlaceholder = true;
                                PrevSequence.CanUpdateDB = false;

                                PrevUnit.Original = PrevUnit.GetRealOriginal();
                                PrevUnit.Translated = "";

                                PrevSequence.Data = PrevUnit.GetRealOriginal();
                            }
                        }

                        break;
                    }
                }
            }
        }

        public static void EndGeneratePlaceholder(this UnitGroup Item,P_Language From, P_Language To,ref Dictionary<string, UnitSequence> Sequences)
        {
            for (int i = 0; i < Item.Units.Count; i++)
            {
                var GetUnit = Item.Units[i];
                var Preprocessor = Sequences[GetUnit.Key].Preprocessor;
                Sequences[GetUnit.Key].Step = 8;

                if (Sequences[GetUnit.Key].HasPlaceholder)
                {
                    GetUnit.Translated = Preprocessor.RestoreFromPlaceholder(Sequences[GetUnit.Key].Data, To);
                    Sequences[GetUnit.Key].Data = GetUnit.Translated;
                    Sequences[GetUnit.Key].HasPlaceholder = false;
                }
            }
        }
        /// <summary>
        /// The string is processed again after translation.
        /// </summary>
        /// <param name="Item"></param>
        /// <param name="Preprocessor"></param>
        /// <param name="From"></param>
        /// <param name="To"></param>
        /// <param name="Sequences"></param>
        public static void EndPreProcess(this UnitGroup Item,
            P_Language From, P_Language To,
            ref Dictionary<string, UnitSequence> Sequences)
        {
            for (int i = 0; i < Item.Units.Count; i++)
            {
                var GetUnit = Item.Units[i];

                string Translated = GetUnit.Translated;

                Sequences[GetUnit.Key].Step = 7;
                var Preprocessor = Sequences[GetUnit.Key].Preprocessor;

                Preprocessor.OptimizeStrings(ref Translated);
                Translated = Translated.Trim();

                if (Sequences[GetUnit.Key].HasOuterQuotes)
                {
                    Translated = "\"" + Translated + "\"";
                }

                Translated = Preprocessor.ReturnStr(Translated);
                Sequences[GetUnit.Key].Data = Translated;

                GetUnit.Translated = Translated;
            }
        }
    }
}
