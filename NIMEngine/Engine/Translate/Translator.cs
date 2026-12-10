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
    public class Translator : I_TranslatorProvider
    {
        #region UniqueID
        public string ID { get { return _ID; } }

        private string _ID = "";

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
        public bool SetTo(string LanguageName)
        {
            var Lang = LanguageHub.GetLang(LanguageName);

            if (Lang != null)
            {
                _To = Lang;
                return true;
            }

            return false;
        }

        #endregion

        #region Pipeline

        public TranslationPreprocessor Preprocessor = new TranslationPreprocessor();

        public Engine_Core EngineCore = new Engine_Core();

        private Aggregation_Core AggregationCore = null;

        #region Link

        private I_LinkProvider<string, I_P_String> DataLink { get; } = new P_Dict<string, I_P_String>();
        public I_LinkProvider<string, I_P_String> GetLink()
        {
            return this.DataLink;
        }

        #endregion

        //Preprocessor
        //     ↓
        //AggregationCore
        //     ↓
        //EngineCore
        //     ↓
        //DataLink
        //     ↓ ←→

        #endregion

        public string CustomAIParam { get; set; } = null;

        //TranslationProvider Now is Translator Provider From TranslatorHub
        #region A
        /// <summary>Gets or sets the provider used to translate domain requests.</summary>
        public ITranslationProvider TranslationProvider { get; set; }

        /// <summary>Gets or sets the provider-neutral translation store.</summary>
        public ITranslationStore TranslationStore { get; set; }

        /// <summary>Gets or sets the execution and cancellation policy.</summary>
        public ITranslationScheduler TranslationScheduler { get; set; }

        #endregion
        
        public Translator(string UniqueID, bool ClearCache)
        {
            this._ID = UniqueID;

            if (AggregationCore == null)
            {
                AggregationCore = new Aggregation_Core(this, ClearCache);
            }

            TranslationProvider = new LegacyTranslationProvider(this);
            TranslationStore = new NullTranslationStore();
            TranslationScheduler = new SequentialTranslationScheduler();

            SetFrom(P_Language.English.Name);
            SetTo(P_Language.English.Name);
        }

        public UnitGroup ToUnitGroup(BaseUnit Unit)
        {
            return new UnitGroup(this,Unit);
        }

        public void Init(List<I_BaseUnit> BaseUnits,int Addition,CheckLinks CheckLinksEvent)
        {
            if (this.AggregationCore != null)
            {
                this.AggregationCore.Close();

                if (this.AggregationCore.Container != null)
                {
                    this.AggregationCore.Container.Clear();
                }
            }

            if (AggregationCore != null)
            {
                if (!AggregationCore.Init(BaseUnits,Addition, CheckLinksEvent))
                {
                    throw (new Exception("Translator->Attempting to initialize at the wrong stage."));
                }
            }
            else
            {
                throw (new Exception("Translator->Error: Null pointer."));
            }
        }

        public Aggregation_Core GetAggregationTranslator()
        {
            return this.AggregationCore;
        }

        public void ClearCache()
        {
            DataLink.Clear();
        }

        public void ClearAICache()
        {
            AITranslationMemory.Instance.Clear();
        }
        public List<I_BaseUnit> ChunkTranslationUnit(I_BaseUnit Unit, ref List<UnitChunk> Chunks)
        {
            Chunks = new P_Skyrim().ChunkBook(Unit);

            List<I_BaseUnit> Units = new List<I_BaseUnit>();
            foreach (UnitChunk Chunk in Chunks)
            {
                if (!Chunk.IsCode)
                {
                    Units.Add(
                    new BaseUnit(
                       Unit.FileUniqueKey,
                       Chunk.Key,
                       Unit.Type,
                       Chunk.Data,
                       string.Empty,
                       Unit.Emotion,
                       Unit.Score
                   ));
                }
            }

            return Units;
        }
        public UnitGroup Translate(BaseUnit Unit, CancellationToken CancelToken, bool CanSleep = true)
        {
            if (AggregationCore.State == TranslationRunState.Running)
            {
                this.EngineCore.ResetEngineHealth();
            }
            P_Game SetGameType = new P_Game();
            bool IsBook = false;

            if (P_Skyrim.IsBookContent(Unit, ref SetGameType))
            {
                IsBook = true;
            }

            UnitGroup SetGroup = ToUnitGroup(Unit);

            return Translate(new TranslationContext(SetGroup, IsBook, CanSleep), CancelToken);
        }
        /// <summary>
        /// Translates a parameter set through the configured provider, store, and scheduler.
        /// </summary>
        /// <param name="Params">The units and preprocessing options to translate.</param>
        /// <param name="CancelToken">The token that cancels the translation.</param>
        /// <returns>The translated unit group.</returns>
        public UnitGroup Translate(TranslationContext Params, CancellationToken CancelToken)
        {
            return TranslateAsync(Params, CancelToken).GetAwaiter().GetResult();
        }

        /// <summary>
        /// Translates a parameter set asynchronously through the configured boundaries.
        /// </summary>
        /// <param name="parameters">The units and preprocessing options to translate.</param>
        /// <param name="cancellationToken">The token that cancels the translation.</param>
        /// <returns>A task containing the translated unit group.</returns>
        public Task<UnitGroup> TranslateAsync(TranslationContext parameters, CancellationToken cancellationToken)
        {
            var request = new TranslationRequest(parameters, _From, _To, CustomAIParam);
            var pipeline = new TranslationPipeline(
                TranslationProvider,
                TranslationStore,
                TranslationScheduler);
            return pipeline.TranslateAsync(request, cancellationToken);
        }

        internal UnitGroup TranslateSingle(TranslationContext Params, CancellationToken CancelToken,ref List<string>Models)
        {
            if (this._From == this._To)
            {
                return Params.Data;
            }

            UnitGroup SetUnitGroup = Params.Data;

            if (Params.Preprocessor == null)
            {
                Params.Preprocessor = this.Preprocessor;
            }

            if (Params.IsBook)
            {
                List<UnitChunk> Chunks = new List<UnitChunk>();
                List<I_BaseUnit> Units = new List<I_BaseUnit>();

                var GetFrist = SetUnitGroup.GetFrist();
                List<string> UseModels = new List<string>();

                Units.AddRange(ChunkTranslationUnit(GetFrist, ref Chunks));

                string MergeLine = "";

                if (Chunks.Count > 0)
                {
                    //It is necessary to prevent the preceding lines of code from being lost.
                    foreach (var GetChunk in Chunks)
                    {
                        if (GetChunk.IsCode)
                        {
                            MergeLine += GetChunk.Data;
                        }
                        else
                        {
                            break;
                        }
                    }
                }

                List<UnitGroup> UnitGroups = new List<UnitGroup>();
                int SetLength = 0;

                UnitGroup NewUnitGroup = new UnitGroup();

                for (int i = 0; i < Units.Count; i++)
                {
                    int UnitTokenLen = P_Bucket_Core.CalcTextTokenEstimate(Units[i].Original);

                    if (SetLength + UnitTokenLen < NIM_Engine.Config.BucketLengthLimit)
                    {
                        SetLength += UnitTokenLen;
                        NewUnitGroup.Units.Add(Units[i]);
                    }
                    else
                    {
                        if (NewUnitGroup.Units.Count > 0)
                        UnitGroups.Add(NewUnitGroup);
                        NewUnitGroup = new UnitGroup();
                        SetLength = UnitTokenLen;
                        NewUnitGroup.Units.Add(Units[i]);
                    }
                }
                if (NewUnitGroup.Units.Count > 0)
                {
                    UnitGroups.Add(NewUnitGroup);
                    NewUnitGroup = null;
                }

                List<TranslatedGroup> TranslatedGroups = new List<TranslatedGroup>();

                foreach (var GetGroup in UnitGroups)
                {
                    string UseModel = "";
                    var Result = EngineCore.CallOnce(CancelToken, this,
                       Params.Preprocessor, GetGroup, _From, _To, CustomAIParam, Params.CanSleep, false, false,ref UseModel);

                    TranslatedGroups.Add(new TranslatedGroup(UseModel,Result.Units));
                }

                if (Chunks.Count > 0)
                {
                    for (int i = 0; i < Chunks.Count; i++)
                    {
                        foreach (var GetGroup in TranslatedGroups)
                        {
                            foreach (var GetUnit in GetGroup.Units)
                            {
                                if (Chunks[i].Key.Equals(GetUnit.Key))
                                {
                                    MergeLine += GetUnit.Translated + "\n";

                                    for (int j = i + 1; j < Chunks.Count; j++)
                                    {
                                        if (Chunks[j].IsCode)
                                        {
                                            MergeLine += Chunks[j].Data;
                                        }
                                        else
                                        {
                                            break;
                                        }
                                    }

                                    break;
                                }
                            }

                            if (!UseModels.Contains(GetGroup.Model))
                            { 
                              UseModels.Add(GetGroup.Model);
                            }
                        }
                    }
                }
                else
                {
                    foreach (var GetGroup in TranslatedGroups)
                    {
                        foreach (var GetUnit in GetGroup.Units)
                        {
                            MergeLine += GetUnit.Translated;
                        }

                        if (!UseModels.Contains(GetGroup.Model))
                        {
                            UseModels.Add(GetGroup.Model);
                        }
                    }
                }
                UnitGroup ReturnItem = new UnitGroup();
                BaseUnit SingleUnit = new BaseUnit(GetFrist.FileUniqueKey, GetFrist.Key, GetFrist.Type, GetFrist.Original, MergeLine,GetFrist.Emotion, 100);

                ReturnItem.Units.Add(SingleUnit);

                CloudDBCache.AddCache(SingleUnit.FileUniqueKey, SingleUnit.Key, _To, SingleUnit.Original, SingleUnit.Translated, CloudDBCache.ModelsToLine(UseModels));

                Models = UseModels;

                return ReturnItem;
            }
            else
            {
                string UseModel = "";
                Models = new List<string>();

                var Result = EngineCore.CallOnce(CancelToken, this,
                    Params.Preprocessor, SetUnitGroup, _From, _To, CustomAIParam, Params.CanSleep, true, true,ref UseModel);

                Models.Add(UseModel);

                return Result;
            }
        }

        public void UnifiedSymbols()
        {
            try
            {
                DataLink.CheckLinks(new Action<string, I_P_String, bool>((Key,Value,Unique) =>
                {
                    var SetValue = Value.String.Trim();
                    try
                    {
                        if (SetValue.Length > 0)
                        {
                            TranslationPreprocessor.UnifiedSymbols(this, Key, SetValue);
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

        public void AddAIMemory(string Original, string Translated)
        {
            AITranslationMemory.Instance.AddTranslation(this._From, this._To, Original, Translated);
        }
        public int CalcTranslatedCount(int Addition)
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
                SQLiteBuilder.Parameter("@to", _To.Code)));

            return GetCount + Addition;
        }

        private int FileUniqueKey = 0;
        public string LastLoadFileName = "";
        public void LoadFile(string FilePath)
        {
            UniqueKeyItem NewKey = new UniqueKeyItem();
            FileUniqueKey = UniqueKeyHelper.AddItemByReturn(ref NewKey, FilePath);
            LastLoadFileName = NewKey.FileName;
        }

        public void Close()
        {
            GetAggregationTranslator()?.Close();
            GetLink()?.Clear();
            FileUniqueKey = 0;
        }
        public int GetFileUniqueKey()
        {
            return FileUniqueKey;
        }
    }


    public class TranslationContext
    {
        public bool CanSleep; //A thread can be suspended for a certain period of time.
        public bool IsBook;//Book type requires special handling.
        public TranslationPreprocessor Preprocessor = null;//Allows passing custom preprocessors.
        public P_Game GameType = P_Game.Null;//Specify the game type; currently, this feature is only for identification.
        public UnitGroup Data;//Data that needs to be translated.

        public TranslationContext(UnitGroup Data, bool IsBook, bool CanSleep, TranslationPreprocessor SetPreprocessor = null, P_Game GameType = P_Game.Null)
        {
            this.CanSleep = CanSleep;
            this.IsBook = IsBook;
            this.Data = Data;
            this.Preprocessor = SetPreprocessor;
            this.GameType = GameType;
        }
    }
}
