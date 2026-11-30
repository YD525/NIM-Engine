using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NIM_Plugin;
using NIM_Plugin.ADO;
using NIM_Plugin.Core;
using NIMEngine.Additional;
using NIMEngine.ADO;
using NIMEngine.Engine;
using NIMEngine.Engine.ADO;
using NIMEngine.Game;
using NIMEngine.Http;
using NIMEngine.Language;
using NIMEngine.Memory;
using NIMEngine.Platform;
using NIMEngine.Translate;

namespace NIMEngine
{
    public enum EngineEvent
    {
        LoadPlugins,
        LoadDatabase,
        LoadEngineData,
        LoadTranslationHistory,
        LoadAutocompleteFiles,
        LoadNodes,
        LoadLanguages,
        LoadReaders
    }
    public class NIM_Engine : ConfigExtend
    {
        //The engine allows the creation of multiple instances of the Translator, each capable of translating its own content, but sharing a single AIMemory. This improves context utilization.
        public static AITranslationMemory AIMemory = new AITranslationMemory();
        public static string Version = "3.3.9.5";

        public static object QueryPlatformDataLock = new object();

        /// <summary>
        /// Instance of the local SQLite database helper.
        /// Represents the pointer/reference to the current local database.
        /// </summary>
        public static P_SQLite LocalDB = new P_SQLite();
        public static KeyManage KeyData = new KeyManage();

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
        public static string GetVersion()
        {
            return NIM_Engine.Version;
        }

        public static string PluginVersion = "";
        private static string CurrentPath = "";
        public static void Init(string StartupPath,Action<EngineEvent> StepAction = null)
        {
            StepAction?.Invoke(EngineEvent.LoadPlugins);
            {
                CurrentPath = StartupPath;
                NIM_Engine.LoadConfig();
                ProxyCenter.UsingProxy();
            }
            {
                NIMPlugin.Init(StartupPath, NIM_Engine.Config.Plugins);
                PluginHub.Instance.Init();//Must be called first, before the first load.
                PluginVersion = NIMPlugin.Version;
            }

            List<I_Database> PluginDBCalls = new List<I_Database>();

            StepAction?.Invoke(EngineEvent.LoadDatabase);
            {
                string DBFilePath = GetFullPath(@"\Engine.db");
                if (!File.Exists(DBFilePath))
                {
                    P_SQLite.CreateDataBase(DBFilePath);
                }
                LocalDB.OpenSQL(DBFilePath);

                Vacuum();// Reclaim unused database space and optimize storage.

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

            StepAction?.Invoke(EngineEvent.LoadEngineData);
            {
                AdvancedDictionary.Init();
                CloudDBCache.Init();
                LocalDBCache.Init();
                HistoryDBCache.Init();
                FontColorFinder.Init();
                ChineseVariantMap.Init(); // I'll keep it for now, but plan to remove it in the future. The engine layer shouldn't contain language-specific optimizations. It should function more as a general-purpose orchestration layer. I plan to move this functionality into a NIM plugin.
                UniqueKeyHelper.Init();

                foreach (var GetDBCall in PluginDBCalls)
                {
                    GetDBCall.OnBound();
                }
            }
            
            StepAction?.Invoke(EngineEvent.LoadAutocompleteFiles);
            {
                WordAutoComplete.DatabaseDirectory = GetFullPath(NIMPlugin.PluginsPath);
                WordAutoComplete.Init();
                PluginHub.Instance.Dispatch(0, Engine_Method.LoadTextAutoComplete);
            }
           
            StepAction?.Invoke(EngineEvent.LoadNodes);
            {
                PlatformHub.Init(
                   PluginHub.Instance.Dispatch(0, Engine_Method.LoadNodes)
                );

                ReSetKeyData();
            }
           
            StepAction?.Invoke(EngineEvent.LoadLanguages);
            {
                LanguageHub.Init(
                   PluginHub.Instance.Dispatch(0, Engine_Method.LoadLanguages)
               );
            }
           
            StepAction?.Invoke(EngineEvent.LoadReaders);
            {
                P_ModReader.Init(
                    PluginHub.Instance.Dispatch(0, Engine_Method.LoadReaders)
                );
            }
        }

        public static void Vacuum()
        {
            LocalDB.ExecuteNonQuery("vacuum");
        }

        public static string GetFullPath(string Path)
        {
            string GetShellPath = CurrentPath;

            if (Path.StartsWith(@"\"))
            {
                Path = Path.Substring(1);
            }

            return GetShellPath + Path;
        }
        public static void ReSetKeyData()
        {
            KeyData = new KeyManage();
            KeyData.Init();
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
    }
}
