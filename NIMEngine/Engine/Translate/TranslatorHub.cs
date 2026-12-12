using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NIM_Plugin.Data;
using NIM_Plugin.Engine.Unit;
using NIM_Plugin.Translate;
using NIMEngine.Translate;
using NIMEngine.Unit;

namespace NIMEngine.Engine.Translate
{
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
        Cancel,
        Completed,
        Batch_DequeueTranslated,
        ClearLink,
        UnifiedSymbols,
        Close
    }

    public class TranslatorHub
    {
        public static I_TranslatorProvider CurrentTranslator = null;
        public static (string Name, Type Type) DefaultTranslator;

        public static event Action<string, string> OnError;
        public static event Action<TranslatorCommand, bool> OnCommandCompleted;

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
        private static void Notify(TranslatorCommand Command, bool IsSuccess)
        {
            try
            {
                OnCommandCompleted?.Invoke(Command, IsSuccess);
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
        private static P_ControlCode ToControlCode(TranslatorCommand SubCommand)
        {
            switch (SubCommand)
            {
                case TranslatorCommand.Start: return P_ControlCode.Start;
                case TranslatorCommand.Pause: return P_ControlCode.Pause;
                case TranslatorCommand.Resume: return P_ControlCode.Resume;
                case TranslatorCommand.Cancel: return P_ControlCode.Cancel;
                default: throw new ArgumentException($"Invalid SubCommand: {SubCommand}");
            }
        }
        public static TranslatorCommandResult Execute(TranslatorCommand Command, List<object> Params, TranslatorCommand SubCommand = TranslatorCommand.Null)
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
                        Values.Add(Translator.GetFrom());
                        break;
                    case TranslatorCommand.GetTo:
                        Values.Add(Translator.GetTo());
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

                            RunInBackground(Command, () => Translator.TranslateAsync(new EngineRequestProvider(Request), Token));

                            return new TranslatorCommandResult(Command, true);
                        }
                    case TranslatorCommand.Batch_CheckControl:
                        Values.Add(Translator.Batch_CheckControl(ToControlCode(SubCommand)));
                        break;
                    case TranslatorCommand.Batch_Control:
                        Values.Add(Translator.Batch_Control(ToControlCode(SubCommand)));
                        break;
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
    }
}