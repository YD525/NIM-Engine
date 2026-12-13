using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NIM_Plugin;
using NIM_Plugin.DB;
using NIM_Plugin.Core;
using NIMEngine.Additional;
using NIMEngine.ADO;
using NIMEngine.Engine;
using NIMEngine.Engine.ADO;
using NIMEngine.Game;
using NIMEngine.Language;
using NIMEngine.Memory;
using NIMEngine.Platform;
using NIMEngine.Translate;
using NIMEngine.Common;
using NIM_Plugin.Translate;
using NIMEngine.Engine.Translate;

namespace NIMEngine
{
    public class NIM_Engine : Engine_Config
    {
        public static string Version = "3.3.9.7";

        /// <summary>
        /// Instance of the local SQLite database helper.
        /// Represents the pointer/reference to the current local database.
        /// </summary>
        public static P_SQLite LocalDB = new P_SQLite();

        private static void SetStep(Engine_Method Method, Action<string> StepAction)
        {
            StepAction?.Invoke(Method.ToString());
        }

        public static void Init(string StartupPath,Action<string> Step = null)
        {
            CurrentPath = StartupPath;

            SetStep(Engine_Method.LoadPlugins, Step);
            {          
                NIM_Engine.LoadConfig();
                ProxyHub.SetProxy();
            }
            {
                NIMPlugin.Init(StartupPath, NIM_Engine.Config.Plugins);
                PluginHub.Instance.Init();//Must be called first, before the first load.
            }

            List<I_Database> PluginDBCalls = new List<I_Database>();

            SetStep(Engine_Method.InitDatabase, Step);
            {
                string DBFilePath = GetFullPath(@"\Engine.db");
                if (!File.Exists(DBFilePath))
                {
                    P_SQLite.CreateDataBase(DBFilePath);
                }
                LocalDB.OpenSQL(DBFilePath);

                LocalDB.Vacuum();// Reclaim unused database space and optimize storage.

                var DBResults = PluginHub.Instance.Dispatch(0, Engine_Method.InitDatabase);
                if (DBResults.Executed)
                {
                    foreach (var GetPluginResult in DBResults.Results)
                    {
                        object[] Payload = GetPluginResult.Value;
                        if (Payload == null || Payload.Length < 1) continue;

                        try
                        {
                            var DBRef = ((I_Database)Payload[0]);
                            if (DBRef.Bind(
                            new DB_ExecuteQuery(
                            (SQL) =>
                            {
                                return NIM_Engine.LocalDB.ExecuteQuery(SQL);
                            }),
                            new DB_ExecuteNonQuery(
                            (SQL) =>
                            {
                                return NIM_Engine.LocalDB.ExecuteNonQuery(SQL);
                            }),
                            new DB_ExecuteScalar(
                            (SQL) =>
                            {
                                return NIM_Engine.LocalDB.ExecuteScalar(SQL);
                            })))
                            {
                                PluginDBCalls.Add(DBRef);
                            }
                        }
                        catch { }
                    }
                }
            }

            SetStep(Engine_Method.LoadNodes, Step);
            {
                PlatformHub.Init(
                   PluginHub.Instance.Dispatch(0, Engine_Method.LoadNodes)
                );

                ReSetApiKeyData();
            }

            SetStep(Engine_Method.LoadLanguages, Step);
            {
                LanguageHub.Init(
                   PluginHub.Instance.Dispatch(0, Engine_Method.LoadLanguages)
                );

                PluginApi.FindLanguageByNameHandler += LanguageHub.GetI_Lang;
            }

            SetStep(Engine_Method.LoadTextAutoComplete,Step);
            {
                WordAutoComplete.DatabaseDirectory = GetFullPath(NIMPlugin.PluginsPath);
                WordAutoComplete.Init();
                PluginHub.Instance.Dispatch(0, Engine_Method.LoadTextAutoComplete);
            }

            SetStep(Engine_Method.LoadReaders,Step);
            {
                ModReaderHub.Init(
                    PluginHub.Instance.Dispatch(0, Engine_Method.LoadReaders)
                );
            }

            SetStep(Engine_Method.LoadEngineData,Step);
            {
                AdvancedDictionary.Init();
                CloudDBCache.Init();
                LocalDBCache.Init();
                HistoryDBCache.Init();
                FontColorFinder.Init();
                UniqueKeyHelper.Init();

                foreach (var GetDBCall in PluginDBCalls)
                {
                    GetDBCall.OnBound();
                }

                PluginHub.Instance.Dispatch(0, Engine_Method.LoadEngineData);
            }

            SetStep(Engine_Method.LoadTranslators, Step);
            {
                PluginApi.FindDefaultLinkHandler += new PluginApi.FindDefaultLinkDelegate(() => { return new P_Dict<string, I_P_String>(); });
                PluginApi.CreatePStringHandler += new PluginApi.CreateStringDelegate((String, Type, RangeID) => 
                {
                    if (Type == (uint)P_StringType.System)
                    {
                        return new P_String(String, P_StringType.System, RangeID);
                    }
                    else
                    if (Type == (uint)P_StringType.App)
                    {
                        return new P_String(String, P_StringType.App, RangeID);
                    }
                    else
                    if (Type == (uint)P_StringType.User)
                    {
                        return new P_String(String, P_StringType.User, RangeID);
                    }

                    return new P_String(String, P_StringType.App, RangeID);
                });

                PluginHub.Instance.Dispatch(0, Engine_Method.LoadTranslators);

                TranslatorHub.Init(
                    PluginHub.Instance.Dispatch(0, Engine_Method.LoadTranslators)
                );
            }
        }

        #region Engine Api
        private static string CurrentPath = "";
        public static string GetFullPath(string Path)
        {
            string GetShellPath = CurrentPath;

            if (Path.StartsWith(@"\"))
            {
                Path = Path.Substring(1);
            }

            return GetShellPath + Path;
        }
        public static string GetVersion()
        {
            return NIM_Engine.Version;
        }
        public static void SyncTrdCount()
        {
            if (Config.AutoSetThreadLimit)
            {
                Config.MaxThreadCount = NIM_Engine.AutoCalcThreadLimit();
            }
        }

        /// <summary>
        /// Automatically limit the number of concurrent threads
        /// </summary>
        /// <returns></returns>
        public static int AutoCalcThreadLimit()
        {
            int AutoThread = 0;

            bool LocalAIEnable = false;

            for (int i = 0; i < NIM_Engine.Config.PlatformConfigs.Count; i++)
            {
                string GetKey = NIM_Engine.Config.PlatformConfigs.ElementAt(i).Key;
                var GetConfig = NIM_Engine.Config.PlatformConfigs[GetKey];

                if (GetConfig.ApiKeys.Count > 0 && GetConfig.Enable && GetConfig.Name != "LocalAI")
                {
                    AutoThread++;
                }

                if (GetConfig.Name == "LocalAI" && GetConfig.Enable)
                {
                    LocalAIEnable = true;
                }
            }

            if (AutoThread <= 1 && LocalAIEnable)
            {
                AutoThread++;
            }

            return AutoThread;
        }
        public static void ReSetApiKeyData()
        {
            KeyManage.Instance = new KeyManage();
            KeyManage.Instance.Init();
        }

        private static int FileUniqueKey = 0;
        public static string LastLoadFileName = "";
        public static void LoadFile(string FilePath)
        {
            UniqueKeyItem NewKey = new UniqueKeyItem();
            FileUniqueKey = UniqueKeyHelper.AddItemByReturn(ref NewKey, FilePath);
            LastLoadFileName = NewKey.FileName;
        }

        public static void ClearLoadFile()
        {
            FileUniqueKey = 0;
            LastLoadFileName = string.Empty;
        }

        public static int CalcTranslatedCount(int Addition,P_Language To)
        {
            if (LastLoadFileName.Length == 0) return 0;
            const string SQLOrder = @"SELECT COUNT(*) AS TotalCount
FROM (
    SELECT Key
    FROM LocalTranslation
    WHERE FileUniqueKey = @fileUniqueKey AND [To] = @to
    
    UNION  
    SELECT Key
    FROM CloudTranslation
    WHERE FileUniqueKey = @fileUniqueKey AND [To] = @to
) AS Combined;";

            int GetCount = P_Convert.ObjToInt(NIM_Engine.LocalDB.ExecuteScalar(
                SQLOrder,
                SQLiteBuilder.Parameter("@fileUniqueKey", FileUniqueKey),
                SQLiteBuilder.Parameter("@to", To.Code)));

            return GetCount + Addition;
        }

        public static int GetFileUniqueKey()
        {
            return FileUniqueKey;
        }

        public static void AddAIMemory(P_Language From, P_Language To, string Original, string Translated)
        {
            AITranslationMemory.Instance.AddTranslation(From, To, Original, Translated);
        }
        public static void ClearAICache()
        {
            AITranslationMemory.Instance.Clear();
        }

        #endregion

        #region PluginApi
        public static string GetPluginFrameworkVersion()
        {
            return NIMPlugin.Version;
        }
        public static bool IsTrustedPlugin(string Key)
        {
            return PluginHub.Instance.IsTrustedPlugin(Key);
        }
        public static bool DisablePlugin(string Key)
        {
            return PluginHub.Instance.DisablePlugin(Key);
        }
        public static bool EnablePlugin(string Key)
        {
            return PluginHub.Instance.EnablePlugin(Key);
        }
        public static List<string[]> GetAllPlugins()
        {
            return PluginHub.Instance.GetPlugins();
        }
        public static string InvokePluginMethod(string Name, object[] Parameters)
        {
            return PluginApi.InvokeMethod(Name, Parameters);
        }
        public static string[] GetPluginByPath(string Path)
        {
            foreach (var Get in PluginHub.Instance.GetPlugins())
            {
                if (Get.Length == 9)
                {
                    if (Get[0].Equals(Path))
                    {
                        return Get;
                    }
                }
            }

            return null;
        }
        #endregion
    }
}
