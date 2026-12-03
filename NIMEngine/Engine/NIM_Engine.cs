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
    public class NIM_Engine : Engine_Config
    {
        public static string Version = "3.3.9.6";

        /// <summary>
        /// Instance of the local SQLite database helper.
        /// Represents the pointer/reference to the current local database.
        /// </summary>
        public static P_SQLite LocalDB = new P_SQLite();

        public static void Init(string StartupPath,Action<EngineEvent> StepAction = null)
        {
            CurrentPath = StartupPath;

            StepAction?.Invoke(EngineEvent.LoadPlugins);
            {          
                NIM_Engine.LoadConfig();
                ProxyCenter.SetProxy();
            }
            {
                NIMPlugin.Init(StartupPath, NIM_Engine.Config.Plugins);
                PluginHub.Instance.Init();//Must be called first, before the first load.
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
            
            StepAction?.Invoke(EngineEvent.LoadNodes);
            {
                PlatformHub.Init(
                   PluginHub.Instance.Dispatch(0, Engine_Method.LoadNodes)
                );

                ReSetApiKeyData();
            }
           
            StepAction?.Invoke(EngineEvent.LoadLanguages);
            {
                LanguageHub.Init(
                   PluginHub.Instance.Dispatch(0, Engine_Method.LoadLanguages)
                );

                PluginApi.FindLanguageByNameHandler += LanguageHub.GetI_Lang;
            }

            StepAction?.Invoke(EngineEvent.LoadAutocompleteFiles);
            {
                WordAutoComplete.DatabaseDirectory = GetFullPath(NIMPlugin.PluginsPath);
                WordAutoComplete.Init();
                PluginHub.Instance.Dispatch(0, Engine_Method.LoadTextAutoComplete);
            }

            StepAction?.Invoke(EngineEvent.LoadReaders);
            {
                P_ModReader.Init(
                    PluginHub.Instance.Dispatch(0, Engine_Method.LoadReaders)
                );
            }

            StepAction?.Invoke(EngineEvent.LoadEngineData);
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
