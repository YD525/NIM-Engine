using NIMEngine.Engine;
using System.Collections.Generic;
using NIMEngine.Events;
using NIMEngine.Translate;
using NIM_Plugin.Interface.Events;
using NIM_Plugin.Engine.Unit;
using NIMEngine.Language;

namespace NIMEngine.Unit
{
    public class TranslatedGroup
    {
        public string Model = "";
        public List<I_BaseUnit> Units;
       
        public TranslatedGroup(string Model, List<I_BaseUnit> Units)
        {
            this.Model = Model;
            this.Units = Units;
        }
    }

    public class BaseUnit : I_BaseUnit
    {
        public int FileUniqueKey { get; set; } = 0;
        public double Score { get; set; } = 100;
        public string Key { get; set; } = "";
        public string Type { get; set; } = "";
        private string RealOriginal { get; set; } = "";
        public string Original { get; set; } = "";
        public string Translated { get; set; } = "";
        public string Emotion  { get; set; }= "";
        public bool Head { get; set; } = false;
        public double TempSim { get; set; } = 0;
        public bool IsFilled { get; set; } = false;

        public BaseUnit() { }
        public BaseUnit(int FileUniqueKey, string Key, string Type, string Original, string Translated,string Emotion,double Score)
        {
            this.FileUniqueKey = FileUniqueKey;
            this.Key = Key;
            this.Type = Type;

            if (this.RealOriginal.Length == 0)
            {
                this.RealOriginal = string.Copy(Original);
            }
           
            this.Original = Original;
            this.Translated = Translated;
            this.Emotion = Emotion;
            this.Score = Score;
        }

        public I_BaseUnit Clone(I_BaseUnit Unit)
        {
            return new BaseUnit
            {
                FileUniqueKey = this.FileUniqueKey,
                Score = this.Score,
                Key = this.Key,
                Type = this.Type,
                Original = this.Original,
                Translated = this.Translated,
                Emotion = this.Emotion,
                Head = this.Head,
                TempSim = this.TempSim,
                IsFilled = this.IsFilled,
            };
        }

        public string GetRealOriginal()
        {
            return string.Copy(this.RealOriginal);
        }

        public I_UnitEvent<I_BaseUnit> ApplyStateChange(string TranslatorID, UnitTranslationState State)
        {
            if (EngineEvents<I_BaseUnit>.Instance.SetBaseUnitStateChangedCallback != null)
            {
                var Mutation = EngineEvents<I_BaseUnit>.Instance.SetBaseUnitStateChangedCallback(TranslatorID,Clone(this),State);

                if (Mutation != null)
                {
                    if (Mutation.ControlSignal.Sign == 1)
                    {
                        if (Mutation.Data.Original.Length > 0)
                        {
                            this.Original = Mutation.Data.Original;
                        }
                        if (!string.IsNullOrEmpty(Mutation.Data.Translated))
                        {
                            this.Translated = Mutation.Data.Translated;
                        }
                        if (Mutation.Data.Type.Length > 0)
                        {
                            this.Type = Mutation.Data.Type;
                        }
                    }

                    Mutation.Key = this.Key;
                }
                else
                {
                    Mutation = new UnitEvent<I_BaseUnit>();
                    Mutation.Key = this.Key;
                }

                return Mutation;
            }

            return new UnitEvent<I_BaseUnit>();
        }

        public void ReSet()
        {
            this.Original = this.RealOriginal;
        }

        public HashSet<string> ExtractTokens(Translator TranslatorRef)
        {
            var From_Lang = LanguageHub.GetLang(TranslatorRef.GetFrom());

            return TextTokenizer.BuildTokenSignature(From_Lang, this.Original, 0);
        }

        public static BaseUnit ToBaseUnit(I_BaseUnit Any)
        {
            if (Any is BaseUnit)
            {
                return ((BaseUnit)Any);
            }
            else
            {
                return new BaseUnit
                {
                    FileUniqueKey = Any.FileUniqueKey,
                    Score = Any.Score,
                    Key = Any.Key,
                    Type = Any.Type,
                    Original = Any.Original,
                    Translated = Any.Translated,
                    Emotion = Any.Emotion,
                    Head = Any.Head,
                    TempSim = Any.TempSim,
                    IsFilled = Any.IsFilled
                };
            }
        }
    }
}
