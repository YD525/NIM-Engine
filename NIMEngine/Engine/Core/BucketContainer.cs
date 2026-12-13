using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NIM_Plugin.Engine.Unit;
using NIM_Plugin.Translate;
using NIMEngine.Engine.Core;
using NIMEngine.Language;
using NIMEngine.Translate;
using NIMEngine.Unit;

namespace NIMEngine.Engine
{
    public class P_BucketContainer
    {
        public HashSet<string> AddedKeys = new HashSet<string>();

        public Dictionary<string, BaseUnit> Heads = new Dictionary<string, BaseUnit>();

        public List<BaseUnit> TempUnits = new List<BaseUnit>();
        public List<P_Bucket> UnitBuckets = new List<P_Bucket>();
        public List<P_Bucket> BookBuckets = new List<P_Bucket>();

        public List<UnitGroup> Units = new List<UnitGroup>();
        public List<UnitGroup> Books = new List<UnitGroup>();

        public UnitGroup FindBucketByKey(string UniqueKey)
        {
            for (int i = 0; i < this.Units.Count; i++)
            {
                for (int ir = 0; ir < this.Units[i].Units.Count; ir++)
                {
                    if (this.Units[i].Units[ir].Key.Equals(UniqueKey))
                    {
                        return this.Units[i];
                    }
                }
            }

            for (int i = 0; i < this.Books.Count; i++)
            {
                for (int ir = 0; ir < this.Books[i].Units.Count; ir++)
                {
                    if (this.Books[i].Units[ir].Key.Equals(UniqueKey))
                    {
                        return this.Books[i];
                    }
                }
            }

            return null;
        }

        public void Clear()
        {
            TempUnits.Clear();
            UnitBuckets.Clear();
            BookBuckets.Clear();

            Heads.Clear();
            Units.Clear();
            Books.Clear();
        }
        public int GetUnitsCount()
        {
            int Count = 0;
            for (int i = 0; i < this.Units.Count; i++)
            {
                Count += this.Units[i].GetCount();
            }
            return Count;
        }
        public int GetBookCount()
        {
            int Count = 0;
            for (int i = 0; i < this.Books.Count; i++)
            {
                Count += this.Books[i].GetCount();
            }
            return Count;
        }

        public int GetCount()
        {
            return GetUnitsCount() + GetBookCount();
        }

        private List<string> ToKeys(List<BaseUnit> Units)
        {
            List<string> Keys = new List<string>();

            foreach (var GetBaseUnit in Units)
            {
                Keys.Add(GetBaseUnit.Key);
            }

            return Keys;
        }

        private List<BaseUnit> GetTempUnitsByKeys(Dictionary<string, BaseUnit> DictTempUnits, List<string> Keys)
        {
            List<BaseUnit> Units = new List<BaseUnit>();

            foreach (var GetKey in Keys)
            {
                Units.Add(DictTempUnits[GetKey]);
            }

            return Units;
        }

        #region Progress

        // Stage ranges, weighted by computation cost. Build() sets 100.
        private const double LinksEnd = 10;    // 0~10   ChooseLinks
        private const double TokenEnd = 14;    // 10~14  ChooseHeads: tokenize
        private const double HeadsEnd = 15;    // 14~15  ChooseHeads: pick
        private const double HeadInitEnd = 16; // 15~16  BuildBuckets: head buckets
        private const double AssignEnd = 55;   // 16~55  BuildBuckets: similarity assign
        private const double OrphanEnd = 75;   // 55~75  MergeBuckets: orphans
        private const double MergeEnd = 98;    // 75~98  MergeBuckets: merge
        private const double FinalEnd = 99;    // 98~99  MergeBuckets: unplaced

        private void ReportProgress(double Start, double End, int Done, int Total)
        {
            double Ratio = Total > 0 ? Math.Min(Done, Total) / (double)Total : 1.0;
            double Value = Math.Round(Start + (End - Start) * Ratio, 2);

            if (Value > MarkHeadsPercent)
            {
                MarkHeadsPercent = Value;
            }
        }

        #endregion

        public void ChooseLinks()
        {
            MarkHeadsPercent = 0;

            List<BaseUnit> WaitDeletes = new List<BaseUnit>();
            HashSet<string> HandledInThisStage = new HashSet<string>();
            Dictionary<string, BaseUnit> DictTempUnits = new Dictionary<string, BaseUnit>();

            foreach (var GetTempUnit in TempUnits)
            {
                DictTempUnits[GetTempUnit.Key] = GetTempUnit;
            }

            int TotalToProcess = TempUnits.Count;
            int ProcessedCount = 0;
            var ITempKeys = ToKeys(TempUnits);

            foreach (var GetItem in TempUnits)
            {
                ReportProgress(0, LinksEnd, ProcessedCount, TotalToProcess);
                ProcessedCount++;

                if (HandledInThisStage.Contains(GetItem.Key))
                {
                    continue;
                }

                if (GetItem.Type.ToUpper() == "BOOK")
                {
                    List<string> GetLinkKeys = null;

                    if (this.GetLinksEvent != null)
                    {
                        GetLinkKeys = this.GetLinksEvent.Invoke(ITempKeys, GetItem.Key);
                    }

                    if (GetLinkKeys != null)
                    {
                        var GetLinks = GetTempUnitsByKeys(DictTempUnits, GetLinkKeys);

                        var DistinctLinks = GetLinks.GroupBy(Link => Link.Key).Select(L => L.First()).ToList();
                        var FilteredLinks = DistinctLinks.Where(Link => !HandledInThisStage.Contains(Link.Key)).ToList();
                        if (FilteredLinks.Count == 0)
                        {
                            continue;
                        }

                        foreach (var Link in FilteredLinks)
                        {
                            HandledInThisStage.Add(Link.Key);
                        }

                        var Bucket = new P_Bucket(this.AddedKeys, null, 9999, 0, 1);
                        Bucket.Add(FilteredLinks, 0);
                        this.BookBuckets.Add(Bucket);

                        WaitDeletes.AddRange(FilteredLinks);
                    }
                    else
                    {
                        var Bucket = new P_Bucket(this.AddedKeys, null, 9999, 0, 0);
                        Bucket.Add(GetItem, 0);
                        this.BookBuckets.Add(Bucket);

                        WaitDeletes.Add(GetItem);
                        HandledInThisStage.Add(GetItem.Key);
                    }
                }
                else
                {
                    List<string> GetLinkKeys = null;

                    if (this.GetLinksEvent != null)
                    {
                        GetLinkKeys = this.GetLinksEvent.Invoke(ITempKeys, GetItem.Key);
                    }

                    if (GetLinkKeys != null)
                    {
                        if (GetLinkKeys.Count > 1)//Only projects with more than one item can establish a sequence
                        {
                            var GetLinks = GetTempUnitsByKeys(DictTempUnits, GetLinkKeys);

                            var DistinctLinks = GetLinks.GroupBy(Link => Link.Key).Select(L => L.First()).ToList();
                            var FilteredLinks = DistinctLinks.Where(Link => !HandledInThisStage.Contains(Link.Key)).ToList();
                            if (FilteredLinks.Count == 0)
                            {
                                continue;
                            }

                            var BucketIndex = 0;
                            List<P_Bucket> Buckets = new List<P_Bucket>();
                            Buckets.Add(new P_Bucket(this.AddedKeys, null, NIM_Engine.Config.BucketLengthLimit, 0, 1));

                            foreach (var Link in FilteredLinks)
                            {
                                if (!Buckets[BucketIndex].TryAdd(Link))
                                {
                                    var NewBucket = new P_Bucket(this.AddedKeys, null, NIM_Engine.Config.BucketLengthLimit, 0, 1);
                                    NewBucket.Next = null;

                                    Buckets[BucketIndex].Next = NewBucket;

                                    Buckets.Add(NewBucket);

                                    BucketIndex++;

                                    Buckets[BucketIndex].Add(Link, 0);
                                }

                                HandledInThisStage.Add(Link.Key);
                            }

                            foreach (var GetBucket in Buckets)
                            {
                                this.UnitBuckets.Add(GetBucket);
                            }

                            WaitDeletes.AddRange(FilteredLinks);
                        }
                    }
                }
            }

            var Deleted = new HashSet<BaseUnit>(WaitDeletes);
            TempUnits.RemoveAll(U => Deleted.Contains(U));

            MarkHeadsPercent = LinksEnd;
        }

        private ResolveModLinksEvent GetLinksEvent = null;
        public I_TranslatorProvider TranslatorRef = null;
        public P_BucketContainer(I_TranslatorProvider TranslatorRef, List<BaseUnit> BaseUnits, ResolveModLinksEvent GetLinkCall)
        {
            this.TranslatorRef = TranslatorRef;

            this.TempUnits.AddRange(BaseUnits);

            this.GetLinksEvent = GetLinkCall;
        }

        public P_Language G_From = null;
        public P_BucketContainer(P_Language From, List<BaseUnit> BaseUnits)
        {
            this.G_From = From;

            this.TempUnits.AddRange(BaseUnits);
        }

        public List<string> Build()
        {
            ChooseLinks();//0~10
            ChooseHeads();//10~15
            BuildBuckets();//15~99

            Units = UnitBuckets.Select((Bucket, Index) => P_Bucket_Core.ConvertToUnitGroup(Bucket, Index, Bucket.Type == 1)).ToList();
            Books = BookBuckets.Select((Bucket, Index) => P_Bucket_Core.ConvertToUnitGroup(Bucket, Index, false)).ToList();

            UnitBuckets.Clear();
            BookBuckets.Clear();
            TempUnits.Clear();

            MarkHeadsPercent = 100;//100

            return Heads.Keys.ToList();
        }

        public bool CheckKey(string Key)
        {
            if (AddedKeys.Contains(Key))
            {
                return true;
            }

            return false;
        }

        public double MarkHeadsPercent = 0;

        #region ChooseHeads (10~15)

        public void ChooseHeads()
        {
            int N = TempUnits.Count;
            if (N == 0)
            {
                MarkHeadsPercent = HeadsEnd;
                return;
            }

            Heads.Clear();

            var Leftover = new List<BaseUnit>(N);
            int MaxChars = NIM_Engine.Config.ContextLimit;

            P_Language From = G_From;

            if (TranslatorRef != null)
            {
                From = LanguageHub.GetLang(TranslatorRef?.GetFrom());
            }

            var TokenCounts = new int[N];
            var PrefixBuckets = new Dictionary<string, List<int>>();

            for (int i = 0; i < N; i++)
            {
                ReportProgress(LinksEnd, TokenEnd, i, N);

                var Item = TempUnits[i];
                Item.TempSim = 0;

                Item.Head = false;

                var Original = Item.Original;
                if (!string.IsNullOrEmpty(Original) && Original.Length > MaxChars)
                {
                    Leftover.Add(Item);
                    continue;
                }

                TokenCounts[i] = Math.Min(10, TextTokenizer.BuildTokenSignature(From, Original).Count);

                var Prefix = BuildPrefixKey(Original, 3);
                if (!PrefixBuckets.TryGetValue(Prefix, out var List))
                {
                    List = new List<int>();
                    PrefixBuckets[Prefix] = List;
                }
                List.Add(i);
            }

            if (PrefixBuckets.Count == 0)
            {
                TempUnits = Leftover;
                MarkHeadsPercent = HeadsEnd;
                return;
            }

            int Processed = Leftover.Count;

            var Prefix2Winner = new Dictionary<string, BaseUnit>();
            var Demoted = new List<BaseUnit>();

            foreach (var KV in PrefixBuckets)
            {
                var Group = KV.Value;

                if (Group.Count == 1)
                {
                    Leftover.Add(TempUnits[Group[0]]);
                    Processed++;
                }
                else
                {
                    int HeadIndex = PickHead(Group, TokenCounts);
                    var HeadItem = TempUnits[HeadIndex];
                    HeadItem.TempSim = Group.Count - 1;

                    bool Accepted = false;

                    if (!string.IsNullOrEmpty(HeadItem.Key) && !Heads.ContainsKey(HeadItem.Key))
                    {
                        var Key2 = Cut2Words(KV.Key);

                        if (!Prefix2Winner.TryGetValue(Key2, out var Current))
                        {
                            Prefix2Winner[Key2] = HeadItem;
                            Accepted = true;
                        }
                        else if (HeadItem.TempSim > Current.TempSim)
                        {
                            Prefix2Winner[Key2] = HeadItem;
                            Demoted.Add(Current);
                            Accepted = true;
                        }
                    }

                    if (Accepted)
                    {
                        HeadItem.Head = true;
                        Heads[HeadItem.Key] = HeadItem;
                    }
                    else
                    {
                        Leftover.Add(HeadItem);
                    }
                    Processed++;

                    for (int k = 0; k < Group.Count; k++)
                    {
                        if (Group[k] == HeadIndex) continue;
                        Leftover.Add(TempUnits[Group[k]]);
                        Processed++;
                    }
                }

                ReportProgress(TokenEnd, HeadsEnd, Processed, N);
            }

            foreach (var Item in Demoted)
            {
                Item.Head = false;
                Heads.Remove(Item.Key);
                Leftover.Add(Item);
            }

            TempUnits = Leftover;
            MarkHeadsPercent = HeadsEnd;
        }

        private int PickHead(List<int> Group, int[] TokenCounts)
        {
            int Best = -1;
            int BestWords = int.MaxValue;
            bool BestDigit = true;
            int BestTokens = -1;
            int BestLen = int.MaxValue;

            for (int g = 0; g < Group.Count; g++)
            {
                int Index = Group[g];
                var Text = TempUnits[Index].Original ?? string.Empty;

                int Words = 0;
                bool InWord = false;
                bool HasDigit = false;

                for (int c = 0; c < Text.Length; c++)
                {
                    char Ch = Text[c];
                    if (Ch == ' ' || Ch == '\t')
                    {
                        InWord = false;
                    }
                    else
                    {
                        if (!InWord) { Words++; InWord = true; }
                        if (!HasDigit && char.IsDigit(Ch)) HasDigit = true;
                    }
                }

                if (Words > BestWords) continue;

                int Tokens = TokenCounts[Index];
                int Len = Text.Length;

                bool Better;
                if (Words != BestWords) Better = true;
                else if (HasDigit != BestDigit) Better = !HasDigit;
                else if (Tokens != BestTokens) Better = Tokens > BestTokens;
                else Better = Len < BestLen;

                if (Better)
                {
                    Best = Index;
                    BestWords = Words;
                    BestDigit = HasDigit;
                    BestTokens = Tokens;
                    BestLen = Len;
                }
            }

            return Best;
        }

        private static string Cut2Words(string Key3)
        {
            int First = Key3.IndexOf(' ');
            if (First < 0) return Key3;

            int Second = Key3.IndexOf(' ', First + 1);
            return Second < 0 ? Key3 : Key3.Substring(0, Second);
        }

        private static string BuildPrefixKey(string Text, int MaxWords)
        {
            if (string.IsNullOrEmpty(Text))
                return string.Empty;

            int Len = Text.Length;
            int Words = 0;
            int i = 0;
            var Sb = new StringBuilder(Math.Min(Len, 64));

            while (i < Len && Words < MaxWords)
            {
                while (i < Len && (Text[i] == ' ' || Text[i] == '\t'))
                    i++;

                if (i >= Len)
                    break;

                if (Words > 0)
                    Sb.Append(' ');

                while (i < Len && Text[i] != ' ' && Text[i] != '\t')
                {
                    Sb.Append(char.ToLowerInvariant(Text[i]));
                    i++;
                }

                Words++;
            }

            return Sb.ToString();
        }

        #endregion

        public void BuildBuckets()
        {
            P_Language From_Lang = G_From;

            if (TranslatorRef != null)
            {
                From_Lang = LanguageHub.GetLang(TranslatorRef?.GetFrom());
            }

            if (Heads.Count + TempUnits.Count == 0)
            {
                MarkHeadsPercent = FinalEnd;
                return;
            }

            int HeadCount = 0;

            foreach (var GetHead in Heads.Values)
            {
                var Bucket = new P_Bucket(this.AddedKeys, GetHead, NIM_Engine.Config.BucketLengthLimit, 0, 0);
                Bucket.HeadTokens = TextTokenizer.BuildTokenSignature(From_Lang, GetHead.Original);
                Bucket.Next = null;
                this.UnitBuckets.Add(Bucket);

                HeadCount++;
                ReportProgress(HeadsEnd, HeadInitEnd, HeadCount, Heads.Count);
            }

            if (TempUnits.Count == 0)
            {
                RemoveEmptyBuckets();
                MergeBuckets();
                MarkHeadsPercent = FinalEnd;
                return;
            }

            var GetLang = From_Lang;

            if (GetLang == P_Language.Auto)
            {
                if (TempUnits.Count > 0)
                {
                    var Sample = TempUnits[0].Original;
                    GetLang = P_Language.Detect(Sample, LanguageDetectMode.Line);
                }
            }

            bool IsWordBoundary = GetLang.IsSpaceDelimitedLanguage();
            double SimilarityThreshold = IsWordBoundary
                ? NIM_Engine.Config.BucketAssignmentSimilarityThreshold_WordBoundary
                : NIM_Engine.Config.BucketAssignmentSimilarityThreshold_NoSpace;

            int AssignCount = 0;

            foreach (var Unit in TempUnits)
            {
                ReportProgress(HeadInitEnd, AssignEnd, AssignCount, TempUnits.Count);
                AssignCount++;

                var TokensB = TextTokenizer.BuildTokenSignature(From_Lang, Unit.Original);

                if (TokensB.Count == 0)
                {
                    var NewIndependentBucket = new P_Bucket(this.AddedKeys, null, NIM_Engine.Config.BucketLengthLimit, 0, 0);
                    NewIndependentBucket.Add(Unit, 0);
                    this.UnitBuckets.Add(NewIndependentBucket);
                    continue;
                }

                P_Bucket BestHeadBucket = null;
                double MaxSimilarity = -1;

                foreach (var Bucket in this.UnitBuckets)
                {
                    if (Bucket.Head == null) continue;

                    var TokensA = Bucket.HeadTokens;
                    if (TokensA == null || TokensA.Count == 0) continue;

                    int IntersectCount = TokensA.Count(token => TokensB.Contains(token));
                    int UnionCount = TokensA.Count + TokensB.Count - IntersectCount;
                    double Similarity = (double)IntersectCount / UnionCount;

                    if (Similarity > MaxSimilarity)
                    {
                        MaxSimilarity = Similarity;
                        BestHeadBucket = Bucket;
                    }
                }

                if (BestHeadBucket != null && MaxSimilarity >= SimilarityThreshold)
                {
                    P_Bucket Current = BestHeadBucket;
                    P_Bucket Last = null;
                    bool Placed = false;

                    while (Current != null)
                    {
                        if (Current.TryAdd(Unit))
                        {
                            Placed = true;
                            break;
                        }
                        Last = Current;
                        Current = Current.Next;
                    }

                    if (!Placed)
                    {
                        var NewBucket = new P_Bucket(this.AddedKeys, null, NIM_Engine.Config.BucketLengthLimit, 0, 0);
                        NewBucket.Add(Unit, 0);

                        NewBucket.HeadTokens = BestHeadBucket.HeadTokens;
                        NewBucket.Next = null;
                        if (Last != null)
                            Last.Next = NewBucket;
                        else
                            BestHeadBucket.Next = NewBucket;
                        this.UnitBuckets.Add(NewBucket);
                    }
                }
                else
                {
                    var NewIndependentBucket = new P_Bucket(this.AddedKeys, null, NIM_Engine.Config.BucketLengthLimit, 0, 0);
                    NewIndependentBucket.Add(Unit, 0);
                    this.UnitBuckets.Add(NewIndependentBucket);
                }
            }

            MarkHeadsPercent = AssignEnd;

            RemoveEmptyBuckets();
            MergeBuckets();

            MarkHeadsPercent = FinalEnd;
        }

        private void MergeBuckets()
        {
            HashSet<P_Bucket> AnchorSet = new HashSet<P_Bucket>();
            List<P_Bucket> AllAnchorBuckets = new List<P_Bucket>();
            foreach (var Root in UnitBuckets)
            {
                if (Root.Head != null || Root.Type == 1)
                {
                    var Current = Root;
                    while (Current != null)
                    {
                        if (AnchorSet.Add(Current))
                            AllAnchorBuckets.Add(Current);
                        Current = Current.Next;
                    }
                }
            }

            List<P_Bucket> OrphanBuckets = new List<P_Bucket>();
            foreach (var Bucket in UnitBuckets)
            {
                if (Bucket.Head == null && Bucket.Type == 0 && !AnchorSet.Contains(Bucket))
                {
                    OrphanBuckets.Add(Bucket);
                }
            }

            List<BaseUnit> UnplacedUnits = new List<BaseUnit>();
            if (OrphanBuckets.Count > 0)
            {
                List<BaseUnit> OrphanUnits = new List<BaseUnit>();
                foreach (var Bucket in OrphanBuckets)
                {
                    OrphanUnits.AddRange(Bucket.GetUnits());
                    Bucket.GetUnits().Clear();
                }

                int OrphanCount = 0;

                foreach (var Unit in OrphanUnits)
                {
                    ReportProgress(AssignEnd, OrphanEnd, OrphanCount, OrphanUnits.Count);
                    OrphanCount++;

                    bool Placed = false;
                    AllAnchorBuckets.Sort((A, B) => B.RemainingSize.CompareTo(A.RemainingSize));

                    foreach (var Bucket in AllAnchorBuckets)
                    {
                        if (NIM_Engine.Config.StrictLinkBucketPurity && Bucket.Type == 1)
                            continue;

                        if (Bucket.TryAdd(Unit))
                        {
                            Unit.IsFilled = true;
                            Placed = true;
                            break;
                        }
                    }

                    if (!Placed)
                        UnplacedUnits.Add(Unit);
                }

                foreach (var Bucket in OrphanBuckets)
                    UnitBuckets.Remove(Bucket);
            }

            MarkHeadsPercent = OrphanEnd;

            AllAnchorBuckets.Clear();
            AnchorSet.Clear();
            foreach (var Root in UnitBuckets)
            {
                if (Root.Head != null || Root.Type == 1)
                {
                    var Current = Root;
                    while (Current != null)
                    {
                        if (AnchorSet.Add(Current))
                            AllAnchorBuckets.Add(Current);
                        Current = Current.Next;
                    }
                }
            }

            if (AllAnchorBuckets.Count > 1)
            {
                AllAnchorBuckets.Sort((A, B) => B.RemainingSize.CompareTo(A.RemainingSize));

                int MergeTotal = AllAnchorBuckets.Count - 1;

                for (int i = AllAnchorBuckets.Count - 1; i >= 1; i--)
                {
                    ReportProgress(OrphanEnd, MergeEnd, MergeTotal - i, MergeTotal);

                    var Source = AllAnchorBuckets[i];
                    var SourceUnits = Source.GetUnits();
                    if (SourceUnits.Count == 0)
                    {
                        UnitBuckets.Remove(Source);
                        AllAnchorBuckets.RemoveAt(i);
                        continue;
                    }

                    if (NIM_Engine.Config.StrictLinkBucketPurity && Source.Type == 1)
                        continue;

                    for (int j = 0; j < i; j++)
                    {
                        var Target = AllAnchorBuckets[j];

                        if (NIM_Engine.Config.StrictLinkBucketPurity && Target.Type == 1)
                            continue;

                        bool IsLinkToLink = (Source.Type == 1 && Target.Type == 1);

                        if (Target.TryAdd(new List<BaseUnit>(SourceUnits)))
                        {
                            if (!IsLinkToLink)
                            {
                                foreach (var Unit in SourceUnits)
                                    Unit.IsFilled = true;
                            }

                            UnitBuckets.Remove(Source);
                            AllAnchorBuckets.RemoveAt(i);
                            break;
                        }
                    }
                }
            }

            MarkHeadsPercent = MergeEnd;

            if (UnplacedUnits.Count > 0)
            {
                var NewBucket = new P_Bucket(this.AddedKeys, null, NIM_Engine.Config.BucketLengthLimit, 0, 0);
                int UnplacedCount = 0;

                foreach (var Unit in UnplacedUnits)
                {
                    ReportProgress(MergeEnd, FinalEnd, UnplacedCount, UnplacedUnits.Count);
                    UnplacedCount++;

                    if (!NewBucket.TryAdd(Unit))
                    {
                        var OverflowBucket = new P_Bucket(this.AddedKeys, null, NIM_Engine.Config.BucketLengthLimit, 0, 0);
                        OverflowBucket.Add(Unit, 0);
                        UnitBuckets.Add(OverflowBucket);
                    }
                }
                if (NewBucket.GetUnits().Count > 0)
                    UnitBuckets.Add(NewBucket);
            }

            RemoveEmptyBuckets();
            GC.Collect();
        }

        private void RemoveEmptyBuckets()
        {
            for (int i = UnitBuckets.Count - 1; i >= 0; i--)
            {
                var Bucket = UnitBuckets[i];
                if (Bucket.Head == null && Bucket.GetUnits().Count == 0)
                {
                    UnitBuckets.RemoveAt(i);
                }
            }
        }
    }
    public class P_Bucket
    {
        public int Cap = 0;
        public int RemainingSize = 0;
        public int ID = 0;
        public BaseUnit Head = null;
        private List<BaseUnit> BaseUnits = new List<BaseUnit>();
        public P_Bucket Next = null;

        public int Type = 0;

        public HashSet<string> HeadTokens = new HashSet<string>();
        public P_Bucket(HashSet<string> KeysRef, BaseUnit Head, int Cap, int HeadLength, int Type)
        {
            this.Head = Head;
            this.Cap = Cap;
            this.RemainingSize = Cap;

            if (Head != null)
            {
                this.BaseUnits.Add(this.Head);
            }

            this.Type = Type;//1 is the original order bucket mode, and 0 is the traditional similarity bucket mode

            RefreshSize();
        }

        private void RefreshSize()
        {
            int Used = P_Bucket_Core.CalcBucketTokenEstimate(this);
            this.RemainingSize = this.Cap - Used;
        }

        public bool TryAdd(BaseUnit Unit)
        {
            BaseUnits.Add(Unit);
            int Used = P_Bucket_Core.CalcBucketTokenEstimate(this);
            if (Used <= this.Cap)
            {
                this.RemainingSize = this.Cap - Used;
                return true;
            }
            BaseUnits.RemoveAt(BaseUnits.Count - 1);
            return false;
        }

        public bool TryAdd(List<BaseUnit> Units)
        {
            BaseUnits.AddRange(Units);
            int Used = P_Bucket_Core.CalcBucketTokenEstimate(this);
            if (Used <= this.Cap)
            {
                this.RemainingSize = this.Cap - Used;
                return true;
            }
            BaseUnits.RemoveRange(BaseUnits.Count - Units.Count, Units.Count);
            return false;
        }

        public void Add(List<BaseUnit> Units, int Size)
        {
            this.BaseUnits.AddRange(Units);
            RefreshSize();
        }

        public void Add(BaseUnit Unit, int Size)
        {
            this.BaseUnits.Add(Unit);
            RefreshSize();
        }

        public List<BaseUnit> GetUnits()
        {
            return this.BaseUnits;
        }
    }
}