using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NIM_Plugin.Data;
using NIM_Plugin.Engine.Unit;
using NIM_Plugin.Translate;
using NIMEngine.ADO;
using NIMEngine.Language;
using NIMEngine.Memory;
using NIMEngine.Translate;
using NIMEngine.Unit;

namespace NIMEngine.Engine.Translate
{
    public class P_Params
    {
        public static List<object> Set(params object[] Params)
        {
            return Params.ToList();
        }
    }
    public enum P_TranslatorState
    {
        Null = 0,
        Running = 1,
        Paused = 2,
        Cancelled = 3
    }
    public enum TranslatorCommand
    {
        Null = 0,
        Init,
        SetFrom,
        SetTo,
        GetFrom,
        GetTo,
        GetCount,
        SetAIParam,
        PrepareAsync,
        TranslateAsync,
        Batch_CheckControl,
        Batch_Control,
        Start,
        Pause,
        Resume,
        CancelAsync,
        Completed,
        Batch_DequeueTranslated,
        ClearLink,
        UnifiedSymbols,
        Close
    }
    public class DBQueryItem
    {
        public string Key = "";
        public string TransText = "";
        public bool FromCloud = false;
        public bool FromDictionary = false;
        public int State = 0;
    }
    public class TranslatorHub
    {
        private static I_TranslatorProvider CurrentTranslator = null;
        private static (string Name, Type Type) DefaultTranslator;

        public static event Action<string, string> OnError;
        public static event Action<TranslatorCommand,bool,object> OnCommandCompleted;

        public static void ClearOnError()
        {
            OnError = null;
        }
        public static void ClearOnCommandCompleted()
        {
            OnCommandCompleted = null;
        }

        private static ConcurrentDictionary<string, Type> CanUseTranslators = new ConcurrentDictionary<string, Type>();
        private static ConcurrentDictionary<string, List<string>> TranslatorMetadataMap = new ConcurrentDictionary<string, List<string>>();

        private static void ReportError(string Source, object Error)
        {
            try
            {
                OnError?.Invoke(Source, Error?.ToString() ?? "");
            }
            catch
            {
                // A throwing error subscriber has nowhere else to report to
            }
        }
        public static void Init((bool Executed, Dictionary<string, object[]> Results) PluginData)
        {
            CanUseTranslators.Clear();
            TranslatorMetadataMap.Clear();

            var DefaultInstance = new Translator();
            DefaultTranslator = (DefaultInstance.Name, typeof(Translator));
            AddTranslator(DefaultInstance, typeof(Translator));

            if (!PluginData.Executed) return;

            foreach (var GetTranslator in PluginData.Results)
            {
                if (GetTranslator.Value.Length < 1)
                {
                    continue;
                }

                try
                {
                    if (GetTranslator.Value[0] is Type TranslatorType
                        && typeof(I_TranslatorProvider).IsAssignableFrom(TranslatorType)
                        && !TranslatorType.IsInterface
                        && !TranslatorType.IsAbstract)
                    {
                        AddTranslator((I_TranslatorProvider)Activator.CreateInstance(TranslatorType), TranslatorType);
                    }
                }
                catch (Exception Ex)
                {
                    ReportError($"Init {GetTranslator.Key}", Ex);
                }
            }
        }
        private static void AddTranslator(I_TranslatorProvider Instance, Type TranslatorType)
        {
            var GetName = Instance.Name;

            List<string> Metadata = new List<string>
            {
                Instance.Description,
                Instance.Author,
                Instance.Version.ToString("F1", CultureInfo.InvariantCulture)
            };

            // The first registration wins, so plugins can never replace the default translator
            if (!CanUseTranslators.TryAdd(GetName, TranslatorType))
            {
                ReportError("Init", $"Duplicate translator name: {GetName}");
                return;
            }

            TranslatorMetadataMap[GetName] = Metadata;
        }
        public static bool CreateInstance(string TranslatorName = "")
        {
            try
            {
                try
                {
                    if (CurrentTranslator != null)
                    {
                        CurrentTranslator.Close();
                    }
                }
                catch { }

                Type TranslatorType = DefaultTranslator.Type;

                if (!string.IsNullOrEmpty(TranslatorName) && !CanUseTranslators.TryGetValue(TranslatorName, out TranslatorType))
                {
                    ReportError("CreateInstance", $"Translator not found: {TranslatorName}");
                    return false;
                }

                CurrentTranslator = (I_TranslatorProvider)Activator.CreateInstance(TranslatorType);
                return true;
            }
            catch (Exception Ex)
            {
                ReportError("CreateInstance", Ex);
                return false;
            }
        }
        public static List<string> GetTranslators()
        {
            return CanUseTranslators.Keys.ToList();
        }
        public static List<string> GetMetadata(string TranslatorName)
        {
            if (TranslatorName != null && TranslatorMetadataMap.TryGetValue(TranslatorName, out var Metadata))
            {
                return Metadata;
            }

            return null;
        }
        public class TranslatorCommandResult
        {
            public bool IsSuccess = false;
            public TranslatorCommand Command = TranslatorCommand.Null;
            public List<object> Values = new List<object>();

            public TranslatorCommandResult(TranslatorCommand Command, bool IsSuccess)
            {
                this.Command = Command;
                this.IsSuccess = IsSuccess;
            }
            public TranslatorCommandResult(TranslatorCommand Command, bool IsSuccess, List<object> Values)
            {
                this.Command = Command;
                this.IsSuccess = IsSuccess;
                this.Values = Values;
            }
        }

        public static string GetCurrentID()
        {
            return CurrentTranslator?.ID;
        }
        public static string GetCurrentName()
        {
            return CurrentTranslator?.Name;
        }

        private static void Notify(TranslatorCommand Command, bool IsSuccess,object Data = null)
        {
            try
            {
                OnCommandCompleted?.Invoke(Command, IsSuccess, Data);
            }
            catch (Exception Ex)
            {
                ReportError($"OnCommandCompleted {Command}", Ex);
            }
        }
        private static void RunInBackground(TranslatorCommand Command, Func<Task> Work)
        {
            Task.Run(async () =>
            {
                bool IsSuccess = false;

                try
                {
                    await Work();
                    IsSuccess = true;
                }
                catch (Exception Ex)
                {
                    ReportError(Command.ToString(), Ex);
                }

                Notify(Command, IsSuccess);
            });
        }

        private static void RunInBackground<T>(TranslatorCommand Command, Func<Task<T>> Work)
        {
            Task.Run(async () =>
            {
                bool IsSuccess = false;
                object Data = null;

                try
                {
                    Data = await Work();

                    if (Data is UnitGroupProvider)
                    {
                        var GetUnitGroupProvider = (UnitGroupProvider)Data;
                        Data = (UnitGroup)GetUnitGroupProvider.GetUnitGroup();
                    }

                    IsSuccess = true;
                }
                catch (Exception Ex)
                {
                    ReportError(Command.ToString(), Ex);
                }

                Notify(Command, IsSuccess, Data);
            });
        }

        private static P_ControlCode ToControlCode(TranslatorCommand SubCommand)
        {
            switch (SubCommand)
            {
                case TranslatorCommand.Start: return P_ControlCode.Start;
                case TranslatorCommand.Pause: return P_ControlCode.Pause;
                case TranslatorCommand.Resume: return P_ControlCode.Resume;
                case TranslatorCommand.CancelAsync: return P_ControlCode.Cancel;
                default: throw new ArgumentException($"Invalid SubCommand: {SubCommand}");
            }
        }

        public static P_TranslatorState GetState()
        {
            var Translator = CurrentTranslator;
            if (Translator == null) throw new InvalidOperationException("CurrentTranslator is null");

            var State = Translator.GetTranslatorState();

            if (State == TranslatorState.Running)
            { 
               return P_TranslatorState.Running;
            }
            else
            if (State == TranslatorState.Paused)
            {
                return P_TranslatorState.Paused;
            }
            else
            if (State == TranslatorState.Cancelled)
            {
                return P_TranslatorState.Cancelled;
            }

            return P_TranslatorState.Null;
        }

        public static TranslatorCommandResult Execute(TranslatorCommand Command, List<object> Params)
        {
            return Execute(Command, TranslatorCommand.Null, Params);
        }
        public static TranslatorCommandResult Execute(TranslatorCommand Command, TranslatorCommand SubCommand = TranslatorCommand.Null, List<object> Params = null)
        {
            bool CallSuccess = false;
            List<object> Values = new List<object>();

            try
            {
                var Translator = CurrentTranslator;
                if (Translator == null) throw new InvalidOperationException("CurrentTranslator is null");

                switch (Command)
                {
                    case TranslatorCommand.Init:
                        {
                            var ID = (string)Params[0];
                            var Units = (List<BaseUnit>)Params[1];

                            Translator.Init(ID, Units.Cast<I_BaseUnit>().ToList());
                            break;
                        }
                    case TranslatorCommand.SetFrom:
                        Translator.SetFrom((string)Params[0]);
                        break;
                    case TranslatorCommand.SetTo:
                        Translator.SetTo((string)Params[0], (int)Params[1]);
                        break;
                    case TranslatorCommand.GetFrom:
                        Values.Add(LanguageHub.GetLang(Translator.GetFrom()));
                        break;
                    case TranslatorCommand.GetTo:
                        Values.Add(LanguageHub.GetLang(Translator.GetTo()));
                        break;
                    case TranslatorCommand.GetCount:
                        {
                            Translator.GetCount(out int TranslatedCount, out int TotalCount);

                            Values.Add(TranslatedCount);
                            Values.Add(TotalCount);
                            break;
                        }
                    case TranslatorCommand.PrepareAsync:
                        {
                            var ResolveLinksFunc = (Func<List<string>, string, List<string>>)Params[0];
                            if (ResolveLinksFunc == null) throw new ArgumentException("ResolveLinksFunc is null");

                            RunInBackground(Command, () => Translator.PrepareAsync(new ResolveModLinksEvent(ResolveLinksFunc)));

                            return new TranslatorCommandResult(Command, true);
                        }
                    case TranslatorCommand.TranslateAsync:
                        {
                            var Request = (EngineRequest)Params[0];
                            var Token = Params.Count > 1 && Params[1] is CancellationToken Value ? Value : CancellationToken.None;

                            RunInBackground<UnitGroupProvider>(Command, () => Translator.TranslateAsync(new EngineRequestProvider(Request), Token));

                            return new TranslatorCommandResult(Command, true);
                        }
                    case TranslatorCommand.Batch_CheckControl:
                        Values.Add(Translator.Batch_CheckControl(ToControlCode(SubCommand)));
                        break;
                    case TranslatorCommand.Batch_Control:
                        Values.Add(Translator.Batch_Control(ToControlCode(SubCommand)));
                        break;
                    case TranslatorCommand.CancelAsync:
                        {
                            RunInBackground(Command, () => Translator.CancelAsync());
                            return new TranslatorCommandResult(Command, true);
                        }
                    case TranslatorCommand.Batch_DequeueTranslated:
                        {
                            BaseUnit GetUnit = (BaseUnit)Translator.Batch_DequeueTranslated(out bool IsEnd);

                            Values.Add(IsEnd);
                            Values.Add(GetUnit);
                            break;
                        }
                    case TranslatorCommand.ClearLink:
                        Translator.ClearLink();
                        break;
                    case TranslatorCommand.UnifiedSymbols:
                        Translator.UnifiedSymbols();
                        break;
                    case TranslatorCommand.Close:
                        Translator.Close();
                        CurrentTranslator = null;
                        break;
                    default:
                        throw new NotSupportedException($"Unsupported command: {Command}");
                }

                CallSuccess = true;
            }
            catch (Exception Ex)
            {
                ReportError(Command.ToString(), Ex);
            }

            Notify(Command, CallSuccess);
            return new TranslatorCommandResult(Command, CallSuccess, Values);
        }
        public static void SetLink(string Key, P_String Value)
        {
            var Translator = CurrentTranslator;
            if (Translator == null) throw new InvalidOperationException("CurrentTranslator is null");

            var Link = Translator.GetLink();
            Link[Key] = Value;
        }
        public static P_String GetLink(string Key)
        {
            var Translator = CurrentTranslator;
            if (Translator == null) throw new InvalidOperationException("CurrentTranslator is null");

            var Link = Translator.GetLink();

            var Result = Link[Key];

            if (Result != null)
            {
                return P_String.ToPString(Result);
            }
            else
            {
                return null;
            }
        }
        public static string GetOrAddLink(string Key)
        {
            var Translator = CurrentTranslator;
            if (Translator == null) throw new InvalidOperationException("CurrentTranslator is null");

            var Link = Translator.GetLink();
            var GetResult = Link[Key];
            if (GetResult != null)
            {
                return GetResult.String;
            }
            else
            {
                Link.Add(Key, new P_String(string.Empty, 0));
            }
            return string.Empty;
        }
        public static void ClearLink()
        {
            var Translator = CurrentTranslator;
            if (Translator == null) throw new InvalidOperationException("CurrentTranslator is null");

            Translator.ClearLink();
        }
        public static bool DB_SyncLink(string Key, string Original, P_String Translated)
        {
            var Translator = CurrentTranslator;
            if (Translator == null) throw new InvalidOperationException("CurrentTranslator is null");

            var To_Lang = LanguageHub.GetLang(Translator.GetTo());

            int FileUniqueKey = NIM_Engine.GetFileUniqueKey();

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
        public static DBQueryItem DB_QueryData(string Key, string Type, string Source, bool CanQueryAdvancedDictionary)
        {
            var Translator = CurrentTranslator;
            if (Translator == null) throw new InvalidOperationException("CurrentTranslator is null");

            var From_Lang = LanguageHub.GetLang(Translator.GetFrom());
            var To_Lang = LanguageHub.GetLang(Translator.GetTo());

            int FileUniqueKey = NIM_Engine.GetFileUniqueKey();

            DBQueryItem NDBQueryItem = new DBQueryItem();

            string TransText = "";

            var Link = Translator.GetLink();

            if (Link.ContainsKey(Key))
            {
                string GetRamSource = Link[Key].String;

                if (GetRamSource.Trim().Length == 0)
                {
                    TransText = LocalDBCache.GetCacheText(FileUniqueKey, Key, To_Lang);

                    if (TransText.Trim().Length > 0)
                    {
                        NDBQueryItem.FromCloud = false;
                    }
                    else
                    {
                        TransText = CloudDBCache.FindCache(FileUniqueKey, Key, To_Lang);

                        if (TransText.Trim().Length > 0)
                        {
                            NDBQueryItem.FromCloud = true;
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
                                NDBQueryItem.FromDictionary = true;
                            }
                        }
                    }

                    NDBQueryItem.State = 1;
                }
                else
                {
                    var GetStr = CloudDBCache.FindCache(FileUniqueKey, Key, To_Lang);
                    TransText = GetRamSource;

                    if (GetStr.Equals(GetRamSource))
                    {
                        NDBQueryItem.FromCloud = true;
                    }
                    else
                    {
                        NDBQueryItem.FromCloud = false;
                    }

                    NDBQueryItem.State = 0;
                }


                NDBQueryItem.Key = Key;
                NDBQueryItem.TransText = TransText;
                return NDBQueryItem;
            }

            return null;
        }
        public static bool DB_SetCloudData(int FileUniqueKey, string Key, string SourceText, string TransText, List<string> Models)
        {
            var Translator = CurrentTranslator;
            if (Translator == null) throw new InvalidOperationException("CurrentTranslator is null");

            var To_Lang = LanguageHub.GetLang(Translator.GetTo());

            if (TransText.Trim().Length <= 0)
            {
                var Link = Translator.GetLink();

                Link.Remove(Key);

                CloudDBCache.DeleteCache(FileUniqueKey, Key, To_Lang);
                LocalDBCache.DeleteCache(FileUniqueKey, Key, To_Lang);

                return true;
            }

            var GetState = CloudDBCache.AddCache(FileUniqueKey, Key, To_Lang, SourceText, TransText, CloudDBCache.ModelsToLine(Models));

            return GetState;
        }


        /// <summary>
        /// Attempts to retrieve the link as a P_Dict<string, I_P_String> instance.
        /// Returns false if the link uses an incompatible implementation.
        /// </summary>
        /// <param name="Link">The retrieved link instance.</param>
        /// <returns>True if the link is compatible; otherwise, false.</returns>
        public static bool TryGetLink(out P_Dict<string, P_String> Link)
        {
            var SetLink = CurrentTranslator.GetLink();

            if (SetLink is P_Dict<string, P_String>)
            {
                Link = (P_Dict<string, P_String>)SetLink;
                return true;
            }

            Link = null;
            return false;
        }

        public static bool TryGetBucketHeads(out List<string> Keys)
        {
            if (CurrentTranslator is Translator)
            {
                var Translator = (Translator)CurrentTranslator;
                Keys = Translator.GetHeads();
                return true;
            }

            Keys = null;
            return false;
        }

        public static bool TryGetBucketPercent(out double Percent)
        {
            if (CurrentTranslator is Translator)
            {
                var Translator = (Translator)CurrentTranslator;
                Percent = Translator.GetBucketPercent();
                return true;
            }

            Percent = -2;
            return false;
        }

        public static bool IsNull()
        {
            if (CurrentTranslator == null)
            {
                return true;
            }

            return false;
        }
        public static bool IsDefault()
        {
            if (CurrentTranslator is Translator)
            {
                return true;
            }

            return false;
        }
    }
}