using System;
using System.Collections.Generic;
using System.Threading;
using NIM_Plugin.Engine.Unit;
using NIM_Plugin.Link;
using NIM_Plugin.Translate;
using NIMEngine.ADO;
using NIMEngine.Language;
using NIMEngine.Memory;
using NIMEngine.Sequence;
using NIMEngine.Translate;

namespace NIMEngine.Unit
{
    public static class UnitGroupExtend
    {
        /// <summary>
        /// Associating all objects with TranslatedLink is used to bridge the gap with the target program.
        /// </summary>
        /// <param name=""></param>
        public static void UpdateLink(this UnitGroup Item, I_LinkProvider<string, I_P_String> Link)
        {
            for (int i = 0; i < Item.Units.Count; i++)
            {
                BaseUnit GetUnit = Item.Units[i];

                Link[GetUnit.Key] = new P_String(GetUnit.Translated, 0);
            }
        }

        private static bool SetCloudData(P_Language To, object Link, int FileUniqueKey, string Key, string SourceText, string TransText, List<string> Models)
        {
            if (TransText.Trim().Length <= 0)
            {
                if (Link is I_LinkProvider<string, I_P_String> LinkA)
                {
                    LinkA.Remove(Key);
                }
                else if (Link is I_LinkProvider<string, P_String> LinkB)
                {
                    LinkB.Remove(Key);
                }

                CloudDBCache.DeleteCache(FileUniqueKey, Key, To);
                LocalDBCache.DeleteCache(FileUniqueKey, Key, To);

                return true;
            }

            var GetState = CloudDBCache.AddCache(FileUniqueKey, Key, To, SourceText, TransText, CloudDBCache.ModelsToLine(Models));

            return GetState;
        }
        /// <summary>
        /// Update all objects to the cloud translation list in the local database.
        /// </summary>
        /// <param name="Item"></param>
        /// <param name="TranslatorRef"></param>
        /// <param name="UnitGroups"></param>
        public static void UpdateCloudData(this UnitGroup Item, P_Language To,object Link, Dictionary<string, UnitSequence> Sequences,List<string>Models)
        {
            for (int i = 0; i < Item.Units.Count; i++)
            {
                var GetUnit = Item.Units[i];

                NextTry:
                try
                {
                    if (Sequences[GetUnit.Key].CanUpdateDB)
                    {
                        string Source = GetUnit.GetRealOriginal();

                        SetCloudData(To,Link,GetUnit.FileUniqueKey, GetUnit.Key, Source, GetUnit.Translated, Models);
                    }
                }
                catch
                {
                    Thread.Sleep(100);
                    goto NextTry;
                }
            }
        }

        public static void UpdateAIMemory(this UnitGroup Item,P_Language From,P_Language To,Dictionary<string, UnitSequence> Sequences)
        {
            var From_Lang = From;
            var To_Lang = To;

            Item.IsMemoryCreated = true;

            for (int i = 0; i < Item.Units.Count; i++)
            {
                var GetUnit = Item.Units[i];

                if (GetUnit.Translated.Trim().Length > 0)
                {
                    AITranslationMemory.Instance.AddTranslation(From_Lang, To_Lang, GetUnit.GetRealOriginal(), GetUnit.Translated);
                }
            }
        }

        public static int GetCount(this UnitGroup Item)
        {
            return Item.Units.Count;
        }

        public static void ReSet(this UnitGroup Item)
        {
            for (int i = 0; i < Item.Units.Count; i++)
            {
                Item.Units[i].ReSet();
            }
        }

        public static void ReSet(this UnitGroup Item,int Index)
        {
            Item.Units[Index].ReSet();
        }
    }
}
