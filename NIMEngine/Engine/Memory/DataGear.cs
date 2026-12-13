using System;
using System.Collections.Generic;
using NIM_Plugin.Link;
using NIM_Plugin.Translate;

namespace NIMEngine.Memory
{
    public enum P_StringType
    {
        System = 0,
        App = 1,
        User = 2  
    }
    public class P_String : I_P_String
    {
        public string String { get; }
        public uint Type { get; } = 0;
        public string RangeID { get; } = "";

        public P_String(string String, P_StringType Type, string RangeID = "")
        {
            this.String = String;
            this.Type = (uint)Type;
            this.RangeID = RangeID;
        }

        public bool Equals(I_P_String Other)
        {
            if (Other is null)
                return false;

            return Type == Other.Type
                && string.Equals(String, Other.String, StringComparison.Ordinal)
                && string.Equals(RangeID, Other.RangeID, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
            => Equals(obj as P_String);

        public override int GetHashCode()
        {
            unchecked
            {
                int Hash = 17;

                Hash = Hash * 31 + (String != null
                    ? StringComparer.Ordinal.GetHashCode(String)
                    : 0);

                Hash = Hash * 31 + Type.GetHashCode();

                Hash = Hash * 31 + (RangeID != null
                    ? StringComparer.Ordinal.GetHashCode(RangeID)
                    : 0);

                return Hash;
            }
        }

        public static P_String ToPString(I_P_String Str)
        {
            if (Str is P_String)
            {
                return (P_String)Str;
            }
            else
            {
                var Type = P_StringType.App;

                if (Str.Type == (uint)P_StringType.System)
                {
                    Type = P_StringType.System;
                }
                else
                if (Str.Type == (uint)P_StringType.App)
                {
                    Type = P_StringType.App;
                }
                else
                if (Str.Type == (uint)P_StringType.User)
                {
                    Type = P_StringType.User;
                }

                return new P_String(Str.String, Type, Str.RangeID);
            }
        }
    }
    public enum LinkAction
    {
        Get = 0, Set = 1, Add = 2, Remove = 3, Clear = 4
    }

    public class P_Dict<TKey, TValue> : I_LinkProvider<TKey, TValue>
    {
        private object GlobalLock = new object();
        private Dictionary<TKey, int> DictData = new Dictionary<TKey, int>();
        private Dictionary<TValue, int> CacheDict = new Dictionary<TValue, int>();
        private List<TValue> CacheList = new List<TValue>();
        private List<int> CacheRefCount = new List<int>();
        private int DeadCount = 0;

        // (Action, Key, Previous, Current)
        public Action<LinkAction, TKey, TValue, TValue> OnValueChanged;

        public int CompactThreshold = 1000;

        public int Count
        {
            get { lock (GlobalLock) return DictData.Count; }
        }

        private int AddData(TValue Data)
        {
            if (CacheDict.TryGetValue(Data, out var Index))
                return Index;
            Index = CacheList.Count;
            CacheList.Add(Data);
            CacheDict.Add(Data, Index);
            CacheRefCount.Add(0);
            return Index;
        }

        public bool IsUnique(TKey Key)
        {
            lock (GlobalLock)
            {
                if (!DictData.TryGetValue(Key, out var Index))
                    return false;
                return CacheRefCount[Index] == 1;
            }
        }

        public TValue this[TKey Key]
        {
            get
            {
                TValue Value = default;

                lock (GlobalLock)
                {
                    if (DictData.TryGetValue(Key, out var Index))
                        Value = CacheList[Index];
                }

                OnValueChanged?.Invoke(LinkAction.Get, Key, default, Value);
                return Value;
            }
            set
            {
                TValue Previous = default;

                lock (GlobalLock)
                {
                    SetValue(Key, value, ref Previous);
                }

                OnValueChanged?.Invoke(LinkAction.Set, Key, Previous, value);
            }
        }

        private void SetValue(TKey Key, TValue Value, ref TValue Previous)
        {
            bool Exists = DictData.TryGetValue(Key, out var OldIndex);

            if (Exists)
            {
                Previous = CacheList[OldIndex];

                if (EqualityComparer<TValue>.Default.Equals(Previous, Value))
                    return;

                if (CacheRefCount[OldIndex] == 1 && !CacheDict.ContainsKey(Value))
                {
                    CacheDict.Remove(Previous);
                    CacheList[OldIndex] = Value;
                    CacheDict[Value] = OldIndex;
                    return;
                }
            }

            int NewIndex = AddData(Value);
            DictData[Key] = NewIndex;
            CacheRefCount[NewIndex]++;

            // Release the old slot only after the key points to the new one,
            // otherwise a compaction here cannot remap this key
            if (Exists)
            {
                CacheRefCount[OldIndex]--;
                if (CacheRefCount[OldIndex] <= 0)
                    RegisterDead();
            }
        }

        public void CheckLinks(Action<TKey, TValue, bool> LinkCheck)
        {
            if (LinkCheck == null) return;
            Dictionary<TKey, int> SnapshotDict;
            List<TValue> SnapshotCache;
            List<int> SnapshotRef;
            lock (GlobalLock)
            {
                SnapshotDict = new Dictionary<TKey, int>(DictData);
                SnapshotCache = new List<TValue>(CacheList);
                SnapshotRef = new List<int>(CacheRefCount);
            }
            foreach (var KV in SnapshotDict)
            {
                TValue Value = SnapshotCache[KV.Value];
                bool Unique = SnapshotRef[KV.Value] == 1;
                LinkCheck.Invoke(KV.Key, Value, Unique);
            }
        }

        public void Add(TKey Key, TValue Value)
        {
            lock (GlobalLock)
            {
                if (DictData.ContainsKey(Key))
                    throw new ArgumentException("An item with the same key has already been added.", nameof(Key));

                int Index = AddData(Value);
                DictData.Add(Key, Index);
                CacheRefCount[Index]++;
            }

            OnValueChanged?.Invoke(LinkAction.Add, Key, default, Value);
        }

        public void Clear()
        {
            lock (GlobalLock)
            {
                DictData.Clear();
                CacheDict.Clear();
                CacheList.Clear();
                CacheRefCount.Clear();
                DeadCount = 0;
            }

            OnValueChanged?.Invoke(LinkAction.Clear, default, default, default);
        }

        public void Remove(TKey Key)
        {
            TValue Previous;

            lock (GlobalLock)
            {
                if (!DictData.TryGetValue(Key, out var Index)) return;
                Previous = CacheList[Index];
                DictData.Remove(Key);
                CacheRefCount[Index]--;
                if (CacheRefCount[Index] <= 0)
                    RegisterDead();
            }

            OnValueChanged?.Invoke(LinkAction.Remove, Key, Previous, default);
        }

        private void RegisterDead()
        {
            DeadCount++;
            if (CompactThreshold > 0 && DeadCount >= CompactThreshold)
            {
                DeadCount = 0;
                CompactInternal();
            }
        }

        public void Compact()
        {
            lock (GlobalLock)
            {
                CompactInternal();
            }
        }
        public bool ContainsKey(TKey Key)
        {
            lock (GlobalLock)
            {
                return DictData.ContainsKey(Key);
            }
        }

        private void CompactInternal()
        {
            var NewCacheList = new List<TValue>();
            var NewCacheDict = new Dictionary<TValue, int>();
            var NewCacheRefCount = new List<int>();
            var IndexRemap = new Dictionary<int, int>();

            for (int I = 0; I < CacheList.Count; I++)
            {
                if (CacheRefCount[I] <= 0) continue;

                int NewIndex = NewCacheList.Count;
                NewCacheList.Add(CacheList[I]);
                NewCacheDict[CacheList[I]] = NewIndex;
                NewCacheRefCount.Add(CacheRefCount[I]);
                IndexRemap[I] = NewIndex;
            }

            var Keys = new List<TKey>(DictData.Keys);
            foreach (var Key in Keys)
                DictData[Key] = IndexRemap[DictData[Key]];

            CacheList = NewCacheList;
            CacheDict = NewCacheDict;
            CacheRefCount = NewCacheRefCount;
            DeadCount = 0;
        }

        public TKey GetFirstKey()
        {
            lock (GlobalLock)
            {
                foreach (var Key in DictData.Keys)
                    return Key;

                return default;
            }
        }
    }
}
