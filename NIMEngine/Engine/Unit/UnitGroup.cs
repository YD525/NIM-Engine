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
using NIM_Plugin.Interface.Events;
using NIM_Plugin.Engine.Unit;
using NIMEngine.Memory;
using NIM_Plugin.Translate;
using NIMEngine.Engine.Translate;

namespace NIMEngine.Unit
{

    /// <summary>
    /// Buffered cryptographically secure random source.
    /// Pulls 4KB at a time instead of calling the CSPRNG for every value.
    /// </summary>
    internal sealed class SecureRandom : IDisposable
    {
        private const int BufferSize = 4096;

        private readonly RandomNumberGenerator Rng = RandomNumberGenerator.Create();
        private readonly byte[] Buffer = new byte[BufferSize];
        private int Offset = BufferSize;

        public ulong NextUInt64()
        {
            if (Offset + 8 > BufferSize)
            {
                Rng.GetBytes(Buffer);
                Offset = 0;
            }

            ulong Value = BitConverter.ToUInt64(Buffer, Offset);
            Offset += 8;
            return Value;
        }

        /// <summary>
        /// Uniform value in [0, MaxExclusive) via rejection sampling (no modulo bias).
        /// </summary>
        public long NextLong(long MaxExclusive)
        {
            if (MaxExclusive <= 1) return 0;

            ulong Max = (ulong)MaxExclusive;
            ulong Limit = ulong.MaxValue - (ulong.MaxValue % Max);

            while (true)
            {
                ulong Value = NextUInt64();
                if (Value < Limit)
                    return (long)(Value % Max);
            }
        }

        public void Dispose()
        {
            Rng.Dispose();
        }
    }

    /// <summary>
    /// Generates short, unique, shuffled hex IDs.
    /// - Length grows with the item count (<=7 -> 2 chars, <=120 -> 3, <=1920 -> 4, <=30720 -> 5).
    /// - Values are taken from [16^(L-1), 16^L), so every ID has exactly L chars
    ///   and never starts with '0' (models tend to drop leading zeros).
    /// - The usable range is split into equal slots, one ID per slot, with a random
    ///   offset inside the first half of the slot. Slots never overlap, so IDs are
    ///   guaranteed unique and neighbours stay at least Step / 2 apart.
    /// - Output order is shuffled so the model cannot infer or continue a sequence.
    /// </summary>
    public class HexIdAllocator
    {
        // Each item reserves at least this much of the ID space.
        private const long SpacingFactor = 32;
        private const int MinLength = 2;

        private readonly List<string> Pool;
        private int Cursor = 0;

        public int Length { get; private set; }

        public HexIdAllocator(int Count)
        {
            if (Count < 1) Count = 1;

            Pool = new List<string>(Count);

            // Shortest length whose usable range (no leading zero) fits Count * SpacingFactor.
            int Len = MinLength;
            while (Pow16(Len) - Pow16(Len - 1) < Count * SpacingFactor) Len++;
            Length = Len;

            long Base = Pow16(Len - 1);
            long Usable = Pow16(Len) - Base;
            long Step = Usable / Count;   // >= SpacingFactor
            long Jitter = Step / 2;       // offset stays inside the first half of the slot

            using (SecureRandom Rand = new SecureRandom())
            {
                for (int i = 0; i < Count; i++)
                {
                    long Value = Base + i * Step + Rand.NextLong(Jitter);
                    Pool.Add(Value.ToString("x"));
                }

                // Fisher-Yates shuffle.
                for (int i = Pool.Count - 1; i > 0; i--)
                {
                    int j = (int)Rand.NextLong(i + 1);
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

        /// <summary>
        /// Attribute-safe encoding for single-quoted attributes.
        /// HtmlAttributeEncode leaves '>' as-is, which lets a model-echoed tag
        /// end early inside the attribute value and corrupts the parsed result.
        /// </summary>
        private static string EncodeAttr(string Value)
        {
            if (string.IsNullOrEmpty(Value)) return "";
            return HttpUtility.HtmlAttributeEncode(Value).Replace(">", "&gt;").Replace("'", "&#39;");
        }

        /// <summary>
        /// Counts how many tag IDs Generate will actually emit,
        /// so the allocator is sized exactly and IDs stay as short as possible.
        /// </summary>
        private static int CountRequiredIds(List<BaseUnit> Units, bool IsLink, bool ShowTranslated, bool EnableDeduplication)
        {
            int Count = 0;
            HashSet<string> Seen = new HashSet<string>();

            for (int i = 0; i < Units.Count; i++)
            {
                var Unit = Units[i];

                if (Unit.Original.Length == 0)
                    continue;

                if (Unit.Translated.Length > 0)
                {
                    if (ShowTranslated && IsLink)
                        Count++;
                    continue;
                }

                if (EnableDeduplication)
                {
                    if (Seen.Add(Unit.Original))
                        Count++;
                }
                else
                {
                    Count++;
                }
            }

            return Count;
        }

        public GenerationResult Generate(List<BaseUnit> Units, bool IsLink, bool ShowTranslated)
        {
            Dictionary<string, List<int>> TagIdToUnitIndices = new Dictionary<string, List<int>>();
            StringBuilder HtmlBuilder = new StringBuilder();
            Dictionary<string, string> Seen = new Dictionary<string, string>();
            bool FillerMarkerInserted = false;
            bool CanTrans = false;

            // Similarity buckets always use deduplication.
            // Relationship buckets require ForceContextDeduplication.
            bool EnableDeduplication = !IsLink || NIM_Engine.Config.ForceContextDeduplication;

            HexIdAllocator IdAllocator = new HexIdAllocator(
                CountRequiredIds(Units, IsLink, ShowTranslated, EnableDeduplication));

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

                    // Translated items stay writable: the model may refine them.
                    string TranslatedId = IdAllocator.Next();
                    TagIdToUnitIndices[TranslatedId] = new List<int> { i };

                    if (!string.IsNullOrEmpty(Unit.Emotion))
                    {
                        HtmlBuilder.AppendFormat("<li id='{0}' data-emotion='{1}' data-status='translated' data-original='{2}'>{3}</li>\n",
                            TranslatedId, EncodeAttr(Unit.Emotion), EncodeAttr(Unit.Original), Unit.Translated);
                    }
                    else
                    {
                        HtmlBuilder.AppendFormat("<li id='{0}' data-status='translated' data-original='{1}'>{2}</li>\n",
                            TranslatedId, EncodeAttr(Unit.Original), Unit.Translated);
                    }

                    continue;
                }

                string Key = Unit.Original;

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
                            TagId, EncodeAttr(Unit.Emotion), Unit.Original);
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

    public class NeedConfirm
    {
        public string Id { get; set; } = "";
        public string Result { get; set; } = "";
        public NeedConfirm(string Id, string Result)
        {
            this.Id = Id;
            this.Result = Result;
        }
    }

    public class ConfirmPasser
    {
        private List<BaseUnit> ParentRef = new List<BaseUnit>();
        public List<BaseUnit> Units { get; } = new List<BaseUnit>();
        public List<NeedConfirm> NeedConfirms { get; } = new List<NeedConfirm>();

        public bool Empty { get; set; } = false;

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

        public UnitGroup(BaseUnit SingleUnit)
        {
            Init(0, SingleUnit, AggregationMode.Single);
        }

        public BaseUnit GetFirst()
        {
            if (Units.Count > 0)
            {
                return Units[0];
            }
            return null;
        }

        public void Init(int Key, BaseUnit First, AggregationMode SetMode)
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

        public I_GroupEvents ApplyStateChange(string ID, UnitTranslationState State)
        {
            GroupEvents GenContent = new GroupEvents();

            if (EngineEvents<BaseUnit>.GetInstance().SetBaseUnitStateChangedCallback != null)
                for (int i = 0; i < this.Units.Count; i++)
                {
                    I_UnitEvent<I_BaseUnit> Data = this.Units[i].ApplyStateChange(ID, State);
                    if (Data != null)
                    {
                        GenContent.AddSign(Data.Key, Data.ControlSignal);
                    }
                }

            return GenContent;
        }

        public void UpdateLink(I_TranslatorProvider TranslatorRef)
        {
            for (int i = 0; i < this.Units.Count; i++)
            {
                BaseUnit GetUnit = this.Units[i];

                TranslatorHub.TryGetLink(out P_Dict<string, P_String> Link, TranslatorRef.GetLink());
              
                Link[GetUnit.Key] = new P_String(GetUnit.Translated, 0);
            }
        }

        public UnitGroup ToUnitGroup(I_BaseUnit Unit)
        {
            return new UnitGroup(BaseUnit.ToBaseUnit(Unit));
        }

        public bool ReSetTranslatedByKey(string Key)
        {
            if (this.Units != null)
                for (int i = 0; i < this.Units.Count; i++)
                {
                    if (this.Units[i].Key.Equals(Key))
                    {
                        this.Units[i].Translated = string.Empty;
                        return true;
                    }
                }
            return false;
        }
    }
}