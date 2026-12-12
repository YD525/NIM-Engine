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
        public List<BaseUnit> Units;
       
        public TranslatedGroup(string Model, List<BaseUnit> Units)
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

        public I_BaseUnit Clone()
        {
            return (I_BaseUnit)new BaseUnit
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
            I_UnitEvent<I_BaseUnit> Mutation = null;

            var Any = EngineEvents<BaseUnit>.GetInstance().SetBaseUnitStateChangedCallback?.Invoke(
                TranslatorID, Clone(), State.ToString());

            if (Any is UnitEvent<BaseUnit> MutationA)
            {
                Mutation = new UnitEvent<I_BaseUnit>();
                Mutation.Key = MutationA.Key;
                Mutation.Data = MutationA.Data;
                Mutation.ControlSignal = MutationA.ControlSignal;
            }
            else if (Any is I_UnitEvent<I_BaseUnit> MutationB)
            {
                Mutation = MutationB;
            }

            if (Mutation != null)
            {
                if (Mutation.ControlSignal.Sign == 1 && Mutation.Data != null)
                {
                    if (Mutation.Data.Original.Length > 0)
                        Original = Mutation.Data.Original;

                    if (!string.IsNullOrEmpty(Mutation.Data.Translated))
                        Translated = Mutation.Data.Translated;

                    if (Mutation.Data.Type.Length > 0)
                        Type = Mutation.Data.Type;
                }

                Mutation.Key = Key;
            }
            else
            {
                Mutation = new UnitEvent<I_BaseUnit>();
                Mutation.Key = Key;
            }

            return Mutation;
        }

        public void ReSet()
        {
            this.Original = this.RealOriginal;
        }

        public HashSet<string> ExtractTokens(P_Language From)
        {
            return TextTokenizer.BuildTokenSignature(From, this.Original, 0);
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
