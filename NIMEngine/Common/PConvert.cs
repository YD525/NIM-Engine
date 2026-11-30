using System;

namespace NIMEngine.Common
{
    public class P_Convert
    {
        public static long DateTimeToTimestamp(DateTime DateTime)
        {
            DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            TimeSpan TS = DateTime.ToUniversalTime() - Epoch;
            return (long)TS.TotalMilliseconds;
        }

        public static DateTime TimestampToDateTime(long Timestamp)
        {
            DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            return Epoch.AddMilliseconds(Timestamp).ToLocalTime();
        }

        public static string DateTimeToStr(DateTime Time)
        {
            return Time.ToString("yyyy-MM-dd HH:mm:ss");
        }
      
        public static string ObjToStr(object Item)
        {
            string GetConvertStr = "";

            if (Item != null)
            {
                GetConvertStr = Item.ToString();
            }

            return GetConvertStr;
        }
        public static int ObjToInt(object Item)
        {
            int Number = -1;
            if (Item != null)
            {
                int.TryParse(Item.ToString(), out Number);
            }
            return Number;
        }
        public static double ObjToDouble(object Item)
        {
            double Number = -1;
            if (Item != null)
            {
                double.TryParse(Item.ToString(), out Number);
            }
            return Number;
        }
        public static bool ObjToBool(object Item)
        {
            bool Check = false;
            if (Item != null)
            {
                Boolean.TryParse(Item.ToString(), out Check);
            }
            return Check;
        }

        public static long ObjToLong(object Item)
        {
            long Number = -1;
            if (Item != null)
            {
                long.TryParse(Item.ToString(), out Number);
            }
            return Number;
        }
    }
}
