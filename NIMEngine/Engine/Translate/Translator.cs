using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NIM_Plugin.Engine.Unit;
using NIM_Plugin.Language;
using NIM_Plugin.Link;
using NIM_Plugin.Translate;
using NIMEngine.ADO;
using NIMEngine.Common;
using NIMEngine.Engine;
using NIMEngine.Engine.Core;
using NIMEngine.Game;
using NIMEngine.Language;
using NIMEngine.Memory;
using NIMEngine.Sequence;
using NIMEngine.Unit;

namespace NIMEngine.Translate
{

    internal class Translator : I_TranslatorProvider
    {
        #region InFo
        public string Name { get; } = "Aggregated Translator";
        public string Author { get; } = "NIM Engine";
        public string Description { get; } = "A general-purpose text translator developed by the NIM creators, with a focus on translation speed, quality and consistency.";
        public float Version { get; } = 1.0f;

        #endregion

        #region UniqueID
        public string ID { get { return _ID; } }

        private string _ID = "";

        #endregion

        #region Params
        public string CustomAIParam { get; set; } = null;
        #endregion

        #region Lang Get Set
        private P_Language _From { get; set; } = new P_Language();
        public string GetFrom()
        {
            if (_From != null)
            {
                return _From?.Name;
            }

            return null;
        }
        public bool SetFrom(string LanguageName)
        {
            var Lang = LanguageHub.GetLang(LanguageName);

            if (Lang != null)
            {
                _From = Lang;
                return true;
            }

            return false;
        }

        private P_Language _To { get; set; } = new P_Language();
        public string GetTo()
        {
            if (_To != null)
            {
                return _To?.Name;
            }

            return null;
        }
        public bool SetTo(string LanguageName,int TranslatedCount)
        {
            var Lang = LanguageHub.GetLang(LanguageName);

            if (Lang != null)
            {
                _To = Lang;

                if (this.BatchCore != null)
                {
                    this.BatchCore.TranslatedCount = NIM_Engine.CalcTranslatedCount(TranslatedCount, this._To);
                }
               
                return true;
            }

            return false;
        }

        #endregion

        #region Units

        public P_BucketContainer Container = null;
        public List<BaseUnit> Units = new List<BaseUnit>();

        #endregion

        #region Pipeline

        public TranslationPreprocessor Preprocessor = new TranslationPreprocessor();
        public Batch_Core BatchCore;
        public Engine_Core EngineCore = new Engine_Core();

        #region Link

        private I_LinkProvider<string, P_String> DataLink { get; } = new P_Dict<string, P_String>();
        public object GetLink()
        {
            return this.DataLink;
        }

        #endregion

        //PrepareAsync
        //     ↓
        //BatchCore(Wait BucketsCreated Sign)
        //     ↓
        //   Ready

        //EngineRequest
        //     ↓
        //Preprocessor
        //     ↓
        //EngineCore
        //     ↓
        //DataLink
        //     ↓ ←→

        #endregion

        // These should preferably not be exposed here, because users can now implement
        // their own Translators and define their own translation workflows.
        // Providing pipeline components here would therefore be inappropriate.
        //
        // The default Translator is implemented by us. If users want to customize its
        // translation workflow, they can work directly with EngineCore.
        //
        // In the future, I plan to introduce an interface-based mechanism for controlling
        // the translation workflow at the EngineCore level. This will allow plugins to
        // modify the workflow of EngineCore, which will also affect the default Translator
        // since it relies on EngineCore.
        //
        // If users choose to implement their own Translator, they must implement the entire
        // translation workflow themselves and cannot reuse the existing EngineCore.
        //↓
        #region Old
        // <summary>Gets or sets the provider used to translate domain requests.</summary>
        public ITranslationProvider TranslationProvider { get; set; }

        // <summary>Gets or sets the provider-neutral translation store.</summary>
        public ITranslationStore TranslationStore { get; set; }

        // <summary>Gets or sets the execution and cancellation policy.</summary>
        public ITranslationScheduler TranslationScheduler { get; set; }

        #endregion

        #region Init API
        public void Init(string UniqueID, List<I_BaseUnit> BaseUnits)
        {
            this._ID = UniqueID;

            TranslationProvider = new LegacyTranslationProvider(this);
            TranslationStore = new NullTranslationStore();
            TranslationScheduler = new SequentialTranslationScheduler();

            _From = _To = P_Language.English;

            List<BaseUnit> TempBaseUnits = new List<BaseUnit>();

            for (int i = 0; i < BaseUnits.Count; i++)
            {
                TempBaseUnits.Add(BaseUnit.ToBaseUnit(BaseUnits[i]));
            }

            Units = TempBaseUnits;
        }
        public List<string> HeadKeys { get; private set; } = new List<string>();
        public async Task PrepareAsync(ResolveModLinksEvent GetLinkCall)
        {
            if (Container == null)
            {
                if (NIM_Engine.Config.MaxThreadCount <= 0)
                {
                    NIM_Engine.Config.MaxThreadCount = 1;
                }

                Container = new P_BucketContainer(this, this.Units, GetLinkCall);

                if (BatchCore == null)
                {
                    BatchCore = new Batch_Core(this, true);
                }

                BatchCore.SetStage(TranslationStage.PreparingBuckets);

                BatchCore.Init();

                HeadKeys = await Task.Run(() => Container.Build());

                BatchCore.SetStage(TranslationStage.BucketsCreated);
            }
        }

        #endregion

        #region Translate API 

        public void GetCount(out int TranslatedCount, out int TotalCount)
        {
            TranslatedCount = BatchCore?.TranslatedCount ?? 0;
            TotalCount = Units?.Count ?? 0;
        }

        /// <summary>
        /// Translates the provided units asynchronously.
        /// Automatically selects the translation strategy based on the number of units.
        /// Single-unit translation uses its corresponding pre-built bucket to preserve
        /// contextual relationships and maintain consistency with batch translation.
        /// </summary>
        /// <param name="parameters">The engine request containing the units and translation options.</param>
        /// <param name="cancellationToken">The token that cancels the translation.</param>
        /// <returns>
        /// A task containing the translated unit group, or null if the request contains no valid units.
        /// </returns>
        public Task<UnitGroupProvider> TranslateAsync(EngineRequestProvider parameters, CancellationToken cancellationToken)
        {
            var setParameters = parameters.GetRequest<EngineRequest>();

            if (setParameters.Preprocessor == null)
            {
                setParameters.Preprocessor = this.Preprocessor;
            }

            if (setParameters.Data != null && setParameters.Data.Units != null && setParameters.Data.Units.Count > 0)
            {
                if (setParameters.Data.Units.Count == 1)
                {
                    if (this.Container != null)
                    {
                        var CurrentKey = setParameters.Data.GetFirst().Key;

                        var CurrentBucket = this.Container.FindBucketByKey(CurrentKey);
                        CurrentBucket.ReSetTranslatedByKey(CurrentKey);

                        setParameters.Data = CurrentBucket;

                        var pipeline = new TranslationPipeline(
                         TranslationProvider,
                         TranslationStore,
                         TranslationScheduler);

                        return pipeline.TranslateAsync(setParameters, cancellationToken);
                    }
                }
                else
                if (setParameters.Data.Units.Count > 1)
                {
                    var pipeline = new TranslationPipeline(
                        TranslationProvider,
                        TranslationStore,
                        TranslationScheduler);
                    return pipeline.TranslateAsync(parameters.GetRequest<EngineRequest>(), cancellationToken);
                }
            }

            return Task.FromResult<UnitGroupProvider>(null);
        }

        public Task<bool> CancelAsync()
        {
            if (this.BatchCore == null)
            {
                return Task.FromResult(true);
            }

            return this.BatchCore.CancelAsync();
        }

        #region BatchTranslate API
        public bool Batch_CheckControl(P_ControlCode ControlCode)
        {
            if (this.BatchCore != null)
            {
                this.BatchCore.CheckControl(ControlCode);

                return true;
            }

            return false;
        }
        public bool Batch_Control(P_ControlCode ControlCode)
        {
            if (this.BatchCore != null)
            {
                this.BatchCore.ControlTranslation(ControlCode);

                return true;
            }

            return false;
        }
        public I_BaseUnit Batch_DequeueTranslated(out bool IsEnd)
        {
            if (this.BatchCore != null)
            {
                return this.BatchCore.DequeueTranslated(out IsEnd);
            }

            IsEnd = true;
            return null;
        }

        public TranslatorState GetTranslatorState()
        {
            if (this.BatchCore != null)
            {
                var State = this.BatchCore.GetState();

                if (State == TranslationRunState.Running)
                {
                    return TranslatorState.Running;
                }
                else
                if (State == TranslationRunState.Paused)
                {
                    return TranslatorState.Paused;
                }
                else
                if (State == TranslationRunState.Cancelling)
                {
                    return TranslatorState.Cancelled;//...... <- As long as the cancellation process does not fail, just translate it as cancelled here.
                }
            }

            return TranslatorState.Null;
        }
        #endregion

        #endregion

        #region Link API
        public void ClearLink()
        {
            DataLink.Clear();
        }
        public void UnifiedSymbols()
        {
            try
            {
                DataLink.CheckLinks(new Action<string, I_P_String, bool>((Key, Value, Unique) =>
                {
                    var SetValue = Value.String.Trim();
                    try
                    {
                        if (SetValue.Length > 0)
                        {
                            TranslationPreprocessor.UnifiedSymbols(this.DataLink, Key, SetValue);
                        }
                    }
                    catch { }
                }));
            }
            catch (System.Exception ex)
            {
                System.Console.WriteLine($"Error in WriteAllMemoryData: {ex.Message}");
            }
        }
        #endregion

        #region Dispose API
        public void Close()
        {
            this.Container?.Clear();
            this.BatchCore?.Close();

            var Link = GetLink();
            if (Link != null)
            {
                ((P_Dict<string, P_String>)Link).Clear();
            }
        }

        #endregion

        #region SelfFunc
        public double GetBucketPercent()
        {
            if (this.Container != null)
            {
                return this.Container.MarkHeadsPercent;
            }

            return -1;
        }
        public List<string> GetHeads()
        {
            return HeadKeys;
        }

        /// <summary>
        /// Entry point for batch translation.
        /// Called by Batch_Core to execute the batch translation request through the translation pipeline.
        /// </summary>
        /// <param name="parameters">The translation request containing the units and translation options.</param>
        /// <param name="cancellationToken">The token that cancels the translation.</param>
        /// <returns>A task containing the translated unit group.</returns>
        public Task<UnitGroupProvider> TranslateBatchAsync(EngineRequestProvider parameters, CancellationToken cancellationToken)
        {
            var pipeline = new TranslationPipeline(
                        TranslationProvider,
                        TranslationStore,
                        TranslationScheduler);
            return pipeline.TranslateAsync(parameters.GetRequest<EngineRequest>(), cancellationToken);
        }

        #endregion
    }
}
