using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using NIMEngine.Sequence;
using System.Text.RegularExpressions;
using NIMEngine.Events;
using NIMEngine.Translate;
using NIMEngine.Common;
using NIMEngine.Engine;
using System.Web;
using System.Text;

namespace NIMEngine.Unit
{
    public class NeedConfirm
    {
        public string Id = "";
        public string Result = "";
        public NeedConfirm(string Id, string Result)
        {
            this.Id = Id;
            this.Result = Result;
        }
    }

    /// <summary>
    /// Generates short, unique, shuffled hex IDs.
    /// - Length grows with the item count (e.g. 10 -> 3 chars, 1000 -> 4 chars, 5000 -> 5 chars).
    /// - The ID space is split into equal slots, one ID per slot, so IDs never collide
    ///   and adjacent IDs are always far apart numerically.
    /// - Output order is shuffled so the AI cannot infer or continue a sequence.
    /// - All IDs share the same length, so a truncated ID cannot match another valid one.
    /// </summary>
    public class HexIdAllocator
    {
        // Each item reserves at least this much of the ID space.
        private const long SpacingFactor = 32;
        private const int MinLength = 2;

        private readonly List<string> Pool = new List<string>();
        private int Cursor = 0;

        public HexIdAllocator(int Count)
        {
            if (Count < 1) Count = 1;

            using (RandomNumberGenerator Rng = RandomNumberGenerator.Create())
            {
                // Pick the shortest length whose space fits Count * SpacingFactor.
                int Length = MinLength;
                while (Pow16(Length) < Count * SpacingFactor) Length++;

                long Space = Pow16(Length);
                long Step = Space / Count;

                // Random offset only within the first half of each slot,
                // keeping the minimum gap between neighbours >= Step / 2.
                long Jitter = Math.Max(1, Step / 2);

                for (int i = 0; i < Count; i++)
                {
                    long Value = i * Step + NextLong(Rng, Jitter);
                    if (Value >= Space) Value = Space - 1;
                    Pool.Add(Value.ToString("x" + Length));
                }

                // Fisher-Yates shuffle.
                for (int i = Pool.Count - 1; i > 0; i--)
                {
                    int j = (int)NextLong(Rng, i + 1);
                    string Temp = Pool[i];
                    Pool[i] = Pool[j];
                    Pool[j] = Temp;
                }
            }
        }

        public string Next()
        {
            if (Cursor >= Pool.Count)
                throw new InvalidOperationException("HexIdAllocator pool exhausted.");
            return Pool[Cursor++];
        }

        /// <summary>
        /// Returns a uniformly distributed value in [0, MaxExclusive) using rejection sampling.
        /// </summary>
        private static long NextLong(RandomNumberGenerator Rng, long MaxExclusive)
        {
            if (MaxExclusive <= 1) return 0;

            ulong Max = (ulong)MaxExclusive;
            ulong Limit = ulong.MaxValue - (ulong.MaxValue % Max);
            byte[] Buffer = new byte[8];

            while (true)
            {
                Rng.GetBytes(Buffer);
                ulong Value = BitConverter.ToUInt64(Buffer, 0);
                if (Value < Limit)
                    return (long)(Value % Max);
            }
        }

        private static long Pow16(int N)
        {
            long R = 1;
            for (int i = 0; i < N; i++) R *= 16;
            return R;
        }
    }

    public class HTMLGenerator
    {
        public class GenerationResult
        {
            public string Html { get; set; }
            public Dictionary<string, List<int>> TagIdToUnitIndices { get; set; }
            public bool CanTrans { get; set; }
        }

        public GenerationResult Generate(List<BaseUnit> Units, bool IsLink, bool ShowTranslated)
        {
            Dictionary<string, List<int>> TagIdToUnitIndices = new Dictionary<string, List<int>>();
            StringBuilder HtmlBuilder = new StringBuilder();
            Dictionary<string, string> Seen = new Dictionary<string, string>();
            HexIdAllocator IdAllocator = new HexIdAllocator(Units.Count);
            bool FillerMarkerInserted = false;
            bool CanTrans = false;

            for (int i = 0; i < Units.Count; i++)
            {
                var Unit = Units[i];

                if (Unit.Original.Length == 0)
                    continue;

                if (Unit.Translated.Length > 0)
                {
                    if (!ShowTranslated || !IsLink)
                    {
                        continue;
                    }

                    string TranslatedId = IdAllocator.Next();
                    TagIdToUnitIndices[TranslatedId] = new List<int> { i };

                    if (!string.IsNullOrEmpty(Unit.Emotion))
                    {
                        HtmlBuilder.AppendFormat("<li id='{0}' data-emotion='{1}' data-status='translated' data-original='{2}'>{3}</li>\n",
                            TranslatedId, Unit.Emotion, HttpUtility.HtmlAttributeEncode(Unit.Original), Unit.Translated);
                    }
                    else
                    {
                        HtmlBuilder.AppendFormat("<li id='{0}' data-status='translated' data-original='{1}'>{2}</li>\n",
                            TranslatedId, HttpUtility.HtmlAttributeEncode(Unit.Original), Unit.Translated);
                    }

                    continue;
                }

                string Key = Unit.Original;

                // Similarity buckets always use deduplication.
                // Relationship buckets require ForceContextDeduplication.
                bool EnableDeduplication = !IsLink || NIM_Engine.Config.ForceContextDeduplication;

                bool IsDuplicate = EnableDeduplication && Seen.ContainsKey(Key);

                if (!IsDuplicate)
                {
                    string TagId = IdAllocator.Next();

                    if (EnableDeduplication)
                    {
                        Seen[Key] = TagId;
                    }
                    TagIdToUnitIndices[TagId] = new List<int> { i };

                    if (!FillerMarkerInserted && Unit.IsFilled)
                    {
                        HtmlBuilder.Append("<!-- next content section -->\n");
                        FillerMarkerInserted = true;
                    }

                    if (!string.IsNullOrEmpty(Unit.Emotion))
                    {
                        HtmlBuilder.AppendFormat("<li id='{0}' data-emotion='{1}'>{2}</li>\n",
                            TagId, Unit.Emotion, Unit.Original);
                    }
                    else
                    {
                        HtmlBuilder.AppendFormat("<li id='{0}'>{1}</li>\n",
                            TagId, Unit.Original);
                    }

                    CanTrans = true;
                }
                else
                {
                    string ExistingTagId = Seen[Key];
                    TagIdToUnitIndices[ExistingTagId].Add(i);
                }
            }

            return new GenerationResult
            {
                Html = HtmlBuilder.ToString(),
                TagIdToUnitIndices = TagIdToUnitIndices,
                CanTrans = CanTrans
            };
        }
    }

    public class ConfirmPasser
    {
        private List<BaseUnit> ParentRef = new List<BaseUnit>();
        public List<BaseUnit> Units = new List<BaseUnit>();
        public List<NeedConfirm> NeedConfirms = new List<NeedConfirm>();

        public bool Empty = false;

        private Dictionary<string, List<int>> TagIdToUnitIndices = new Dictionary<string, List<int>>();

        public ConfirmPasser(List<BaseUnit> Units)
        {
            ParentRef = Units;
            this.Units.AddRange(Units);
        }

        public string GenContent(ref bool CanTrans, bool IsLink, bool ShowTranslated)
        {
            HTMLGenerator Generator = new HTMLGenerator();
            var Result = Generator.Generate(Units, IsLink, ShowTranslated);

            this.TagIdToUnitIndices = Result.TagIdToUnitIndices;
            CanTrans = Result.CanTrans;

            return Result.Html;
        }

        public bool TryPass(ref List<BaseUnit> NotPassUnits, ref List<BaseUnit> PassUnits, bool IsDeepL)
        {
            if (this.Empty)
            {
                return true;
            }

            foreach (var NeedConfirm in NeedConfirms)
            {
                if (TagIdToUnitIndices.TryGetValue(NeedConfirm.Id, out var UnitIndices))
                {
                    string Translated = NeedConfirm.Result;

                    if (IsDeepL)
                    {
                        Translated = Translated.TrimEnd('\r', '\n');
                    }

                    foreach (int UnitIndex in UnitIndices)
                    {
                        if (UnitIndex >= 0 && UnitIndex < Units.Count)
                        {
                            Units[UnitIndex].Translated = Translated;
                        }
                    }
                }
            }

            NotPassUnits = new List<BaseUnit>();
            PassUnits = new List<BaseUnit>();

            for (int i = 0; i < Units.Count; i++)
            {
                var GetUnit = Units[i];
                if (GetUnit.Original.Length > 0)
                {
                    if (GetUnit.Translated.Length == 0)
                    {
                        NotPassUnits.Add(GetUnit);
                    }
                    else
                    {
                        PassUnits.Add(GetUnit);
                    }
                }
            }

            if (NotPassUnits.Count > 0)
            {
                return false;
            }
            return true;
        }

        public void Apply(List<BaseUnit> PassUnits)
        {
            for (int i = 0; i < ParentRef.Count; i++)
            {
                if (i < PassUnits.Count)
                {
                    ParentRef[i].Translated = PassUnits[i].Translated;
                }
            }
        }

        public ConfirmPasser AnalysisContent(string Content)
        {
            ConfirmPasser WaitConfirm = this;

            if (Content == "<empty>")
            {
                WaitConfirm.Empty = true;
                return WaitConfirm;
            }

            // Matches only a standalone "id" attribute (not data-id / data-unit-id).
            string Pattern = @"<li\b[^>]*?(?<![\w-])id\s*=\s*['""]?([0-9a-fA-F]+)['""]?[^>]*>\s*([\s\S]*?)(?=\s*</li>|\s*<li\b|\z)";
            var Matches = Regex.Matches(Content, Pattern, RegexOptions.IgnoreCase);

            HashSet<string> Taken = new HashSet<string>();

            foreach (Match Match in Matches)
            {
                string Id = Match.Groups[1].Value.ToLowerInvariant();
                string Result = Match.Groups[2].Value.Trim();

                // Drop unknown IDs; for duplicated IDs keep only the first occurrence.
                if (!TagIdToUnitIndices.ContainsKey(Id))
                    continue;
                if (!Taken.Add(Id))
                    continue;

                WaitConfirm.NeedConfirms.Add(new NeedConfirm(Id, Result));
            }

            return WaitConfirm;
        }
    }

    public class UnitGroup
    {
        public string Key = "";
        public List<BaseUnit> Units = new List<BaseUnit>();
        public AggregationMode Mode = AggregationMode.Null;
        public bool IsLink = false;

        public P_Bucket Bucket = null;

        public bool IsUnrelated = false;
        public volatile bool IsMemoryCreated = false;

        public ConfirmPasser ConfirmPasser = null;

        public void BatchProc(int State)
        {
            if (State == 0)
            {
                for (int i = 0; i < Units.Count; i++)
                {
                    var GetUnit = Units[i];
                }
            }
            else
            {
                for (int i = 0; i < Units.Count; i++)
                {
                    var GetUnit = Units[i];
                }
            }
        }

        public UnitGroup()
        {

        }

        public UnitGroup(Translator TranslatorRef, BaseUnit SingleUnit)
        {
            Init(TranslatorRef, 0, SingleUnit, AggregationMode.Single);
        }

        public BaseUnit GetFrist()
        {
            if (Units.Count > 0)
            {
                return Units[0];
            }
            return null;
        }

        public void Init(Translator TranslatorRef, int Key, BaseUnit First, AggregationMode SetMode)
        {
            this.Mode = SetMode;

            if (SetMode == AggregationMode.Aggregation)
            {
                this.Key = Key.ToString();
                Units.Add(First);
            }
            else
            if (SetMode == AggregationMode.Single)
            {
                this.Key = First.Key;
                Units.Add(First);
            }
        }

        public void AddUnit(BaseUnit Unit)
        {
            Units.Add(Unit);
        }

        private void SetConfirmPasser()
        {
            this.ConfirmPasser = new ConfirmPasser(this.Units);
        }

        public string GenContent(ref bool CanTrans)
        {
            SetConfirmPasser();
            return ConfirmPasser.GenContent(ref CanTrans, this.IsLink, NIM_Engine.Config.PreserveConversationContext);
        }

        public ConfirmPasser AnalysisContent(string Content)
        {
            return ConfirmPasser.AnalysisContent(Content);
        }

        public GroupContext ApplyStateChange(string TranslatorID, UnitTranslationState State)
        {
            GroupContext GenContent = new GroupContext();

            if (EngineEvents.SetBaseUnitStateChangedCallback != null)
                for (int i = 0; i < this.Units.Count; i++)
                {
                    UnitContext<BaseUnit> Data = this.Units[i].ApplyStateChange(TranslatorID, State);
                    if (Data != null)
                    {
                        GenContent.AddSign(Data.Key, Data.ControlSignal);
                    }
                }

            return GenContent;
        }
    }
}