using System.Collections.Generic;
using NIMEngine.ADO;
using NIMEngine.Language;
using NIMEngine.Memory;

namespace NIMEngine.Translate
{
    public static class TranslatorFunc
    {
        public class QueryTransItem
        {
            public string Key = "";
            public string TransText = "";
            public bool FromCloud = false;
            public bool FromDictionary = false;
            public int State = 0;
        }
        public static void SetLink(this Translator Translator, string Key, P_String Value)
        {
            lock (Translator.LinkSetLock)
            {
                var Link = Translator.GetLink();

                Link[Key] = Value;
            }
        }
        public static string GetLink(this Translator Translator, string Key)
        {
            var Link = Translator.GetLink();

            var Result = Link[Key];

            if (Result != null)
            {
                return Result.String;
            }
            else
            {
                return string.Empty;
            }
        }
        public static string GetOrAddTranslatorCache(this Translator Translator, string Key)
        {
            lock (Translator.LinkSetLock)
            {
                var Link = Translator.GetLink();
                var GetResult = Link[Key];
                if (GetResult != null)
                {
                    return GetResult.String;
                }
                else
                {
                    Link.Add(Key,new P_String(string.Empty,0));
                }
                return string.Empty;
            }
        }
        public static void ClearTranslationCache(this Translator Translator)
        {
            lock (Translator.LinkSetLock)
            {
                Translator.ClearCache();
            }
        }
        public static void UnifiedSymbols(this Translator Translator)
        {
            lock (Translator.LinkSetLock)
            {
                Translator.UnifiedSymbols();
            }
        }
        public static QueryTransItem QueryTransData(this Translator Translator, string Key,string Type,string Source,bool CanQueryAdvancedDictionary)
        {
            var From_Lang = LanguageHub.GetLang(Translator.GetFrom());
            var To_Lang = LanguageHub.GetLang(Translator.GetTo());

            int FileUniqueKey = Translator.GetFileUniqueKey();

            QueryTransItem NQueryTransItem = new QueryTransItem();

            string TransText = "";

            string GetRamSource = Translator.GetLink(Key);

            if (GetRamSource.Trim().Length == 0)
            {
                TransText = LocalDBCache.GetCacheText(FileUniqueKey, Key, To_Lang);

                if (TransText.Trim().Length > 0)
                {
                    NQueryTransItem.FromCloud = false;
                }
                else
                {
                    TransText = CloudDBCache.FindCache(FileUniqueKey, Key, To_Lang);

                    if (TransText.Trim().Length > 0)
                    {
                        NQueryTransItem.FromCloud = true;
                    }
                }

                if (TransText?.Length == 0 && CanQueryAdvancedDictionary)
                {
                    var Query = AdvancedDictionary.ExactMatch(From_Lang, To_Lang, Type, Source);
                    if (Query != null)
                    {
                        if (Query?.Result.Length > 0)
                        {
                            TransText = Query.Result;
                            NQueryTransItem.FromDictionary = true;
                        }
                    }
                }

                NQueryTransItem.State = 1;
            }
            else
            {
                var GetStr = CloudDBCache.FindCache(FileUniqueKey, Key, To_Lang);
                TransText = GetRamSource;

                if (GetStr.Equals(GetRamSource))
                {
                    NQueryTransItem.FromCloud = true;
                }
                else
                {
                    NQueryTransItem.FromCloud = false;
                }

                NQueryTransItem.State = 0;
            }


            NQueryTransItem.Key = Key;
            NQueryTransItem.TransText = TransText;
            return NQueryTransItem;
        }
        public static bool SyncLink(this Translator Translator, string Key, string Original, P_String Translated)
        {
            var To_Lang = LanguageHub.GetLang(Translator.GetTo());

            int FileUniqueKey = Translator.GetFileUniqueKey();

            var Link = Translator.GetLink();

            if (Translated.String.Trim().Length > 0)
            {
                Link[Key] = Translated;
            }
            else
            {
                Link[Key] = Translated;

                CloudDBCache.DeleteCache(FileUniqueKey, Key, To_Lang);
                LocalDBCache.DeleteCache(FileUniqueKey, Key, To_Lang);

                return true;
            }

            var GetState = LocalDBCache.UpdateLocalTransItem(FileUniqueKey, Key, To_Lang, Original, Translated.String, 0);

            return GetState;
        }

        public static void SyncTranslatedCount(this Translator Translator,int Addition)
        {
            Translator.GetAggregationTranslator().TranslatedCount = Translator.CalcTranslatedCount(Addition);
        }
        public static bool SetCloudData(this Translator Translator,int FileUniqueKey, string Key, string SourceText, string TransText,List<string>Models)
        {
            var To_Lang = LanguageHub.GetLang(Translator.GetTo());

            if (TransText.Trim().Length <= 0)
            {
                var Link = Translator.GetLink();

                Link.Remove(Key);

                CloudDBCache.DeleteCache(FileUniqueKey, Key, To_Lang);
                LocalDBCache.DeleteCache(FileUniqueKey, Key, To_Lang);

                return true;
            }

            var GetState = CloudDBCache.AddCache(FileUniqueKey, Key, To_Lang, SourceText, TransText,CloudDBCache.ModelsToLine(Models));

            Translator.CalcTranslatedCount(0);

            return GetState;
        }
    }
}
