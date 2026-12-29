using System;
using System.Collections.Generic;

namespace DiskInfo
{
    public sealed class Drive
    {
        public int Index;
        public string Id = "", Model = "", Bus = "", Media = "", Letters = "", Firmware = "", Serial = "";
        public long Size;
        public bool IsHdd, IsSystem, CanControl;
        internal bool VerifiedDataDisk;
    }

    public sealed class Counters
    {
        public long ReadBytes, WriteBytes;
    }

    public enum Condition { Unknown, Good, Caution, Bad }
    public sealed class AttributeRow
    {
        public string Id = "", Name = "", Current = "", Worst = "", Threshold = "", Raw = "";
        public Condition State;
    }

    public sealed class SmartData
    {
        public string Model = "", Firmware = "", Serial = "", Interface = "", Transfer = "", Standard = "", Features = "";
        public string DeviceType = "", Message = "";
        public int? Temperature, Life, Rpm;
        internal bool MechanicalCounters;
        public long? Hours, Cycles, TotalReadBytes, TotalWriteBytes;
        public Condition State;
        public List<AttributeRow> Rows = new List<AttributeRow>();
    }

    public sealed class Sample
    {
        public DateTime Utc;
        public int? Temperature, MinTemperature, MaxTemperature;
        public DateTime? TemperatureUtc;
        public double? ReadBps, WriteBps;
        public long? ReadBytes, WriteBytes;
    }
}
