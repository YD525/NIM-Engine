using System.Collections.Generic;
using System.Linq;
using NIMEngine.Translate;

namespace NIMEngine.Platform
{
    public class ApiKey
    {
        private string Key;
        public bool Enable = true;

        public int ErrorCount;
        public int CallCount;
        public ApiKey(string ApiKey)
        { 
            this.Key = ApiKey;
            this.Enable = true;
        }
        public string GetKey()
        {
            if (this.Enable)
            {
                this.CallCount++;
                return Key;
            }
            else
            {
                return string.Empty;
            }
  
        }
        public void CallError()
        {
            if (this.ErrorCount < KeyManage.MaxErrorCount)
            {
                this.ErrorCount++;
            }
            else
            {
                this.Enable = false;
            }
        }
    }
    public class ApiKeyComparer : IComparer<ApiKey>
    {
        public int Compare(ApiKey X, ApiKey Y)
        {
            if (X == null || Y == null) return 0;

            int errorCompare = X.ErrorCount.CompareTo(Y.ErrorCount);
            if (errorCompare != 0)
                return errorCompare;

            return X.CallCount.CompareTo(Y.CallCount);
        }
    }
    public class PlatformApiKeys
    {
        private object ArrayQueryLock = new object();
        public string Name = "";
        private List<ApiKey> ApiKeys = new List<ApiKey>();
        public void AddKeys(List<string> Keys)
        {
            ApiKeys.Clear();
            foreach (var Key in Keys)
            {
                this.ApiKeys.Add(new ApiKey(Key));
            }
        }
        private void Sort()
        {
            ApiKeys.Sort(new ApiKeyComparer());
        }
        public string GetFirstKey()
        {
            lock (ArrayQueryLock)
            {
                if (ApiKeys.Count > 0)
                {
                    Sort();
                    return ApiKeys[0].GetKey();
                }

                return string.Empty;
            }
        }

        public int GetKeyCount()
        {
            lock (ArrayQueryLock)
            {
                return ApiKeys.Count;
            }
        }

        public void ReportError(string ApiKey)
        {
            lock (ArrayQueryLock)
            {
                for (int i = ApiKeys.Count - 1; i >= 0; i--)
                {
                    var ApiKeyItem = ApiKeys[i];
                    if (ApiKeyItem.GetKey().Equals(ApiKey))
                    {
                        ApiKeyItem.ErrorCount++;
                        break;
                    }
                }
            }
        }
        public bool HaveKey()
        {
            if (this.ApiKeys.Count > 0)
            {
                return true;
            }

            return false;
        }
    }
    public class KeyManage
    {
        public static KeyManage Instance = new KeyManage();

        private Dictionary<string, PlatformApiKeys> KeysData = new Dictionary<string, PlatformApiKeys>();
        public static int MaxErrorCount = 10;
        public void Init()
        {
            for (int i = 0; i < NIM_Engine.Config.PlatformConfigs.Count; i++)
            { 
                string GetKey = NIM_Engine.Config.PlatformConfigs.ElementAt(i).Key;
                var GetConfig = NIM_Engine.Config.PlatformConfigs[GetKey];

                PlatformApiKeys NPlatformApiKeys = new PlatformApiKeys();
                NPlatformApiKeys.Name = GetConfig.Name;
                NPlatformApiKeys.AddKeys(GetConfig.ApiKeys);

                KeysData.Add(NPlatformApiKeys.Name, NPlatformApiKeys);
            }
        }

        public PlatformApiKeys GetData(string Name)
        {
            return KeysData[Name];
        }
    }
}
