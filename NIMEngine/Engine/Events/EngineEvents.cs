using System;
using System.Collections.Generic;
using NIM_Plugin.Engine.Unit;
using NIM_Plugin.Interface.Events;
using NIMEngine.Unit;

namespace NIMEngine.Events
{
    public class UnitEvent<T> : I_UnitEvent<T>
    {
        public T Data { get; set; }
        public string Key { get; set; } = "";
        public I_Signal ControlSignal { get; set; } = new Signal();
    }
    public class Signal : I_Signal
    {
        public int Sign { get; set; } = 0;
        public int Index { get; set; } = 0;
    }
    public class GroupEvents : I_GroupEvents
    {
        public Dictionary<string, I_Signal> ControlSignals { get; set; } = new Dictionary<string, I_Signal>();

        public void AddSign(string Key, I_Signal Item)
        {
            ControlSignals[Key] = Item;
        }

        public bool CanDo(int Signal)
        {
            foreach (var Get in this.ControlSignals)
            {
                if (Get.Value.Sign == Signal)
                {
                    return false;
                }
            }

            return true;
        }
        public bool CanDo(int Signal, ref int Index)
        {
            foreach (var Get in this.ControlSignals)
            {
                if (Get.Value.Sign == Signal)
                {
                    Index = Get.Value.Index;
                    return false;
                }
            }

            return true;
        }
    }
    public class EngineEvents<T> : I_EngineEventProvider<T>
    {
        private static I_EngineEventProvider<T> Instance { get; } = new EngineEvents<T>();

        public Action<int, object> SetDataCall { get; set; }

        public Func<string, object, string, object> SetBaseUnitStateChangedCallback { get; set; }

        public Action<string, string> SetBookTranslateCallback { get; set; }

        public static EngineEvents<T> GetInstance()
        {
            return (EngineEvents<T>)Instance;
        }
    }
}
