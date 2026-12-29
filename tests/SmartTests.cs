using System;

namespace DiskInfo
{
    public static class SmartTests
    {
        static void Check(bool ok, string name)
        {
            if (!ok) throw new Exception("SMART: " + name);
        }

        static SmartData Parse(string json, int exit = 0) => Smart.Parse(json.Replace('\'', '"'), exit, "sat");

        public static void Run()
        {
            const string ata = @"{
                'model_name':'Example ATA HDD','rotation_rate':7200,'logical_block_size':4096,
                'smart_status':{'passed':true}, 'temperature':{'current':32},
                'ata_device_statistics':{'pages':[{'number':1,'table':[
                    {'offset':24,'value':40},{'offset':40,'value':60},{'offset':40,'flags':{'valid':false}}]}]},
                'ata_smart_attributes':{'table':[
                    {'id':5,'name':'Reallocated_Sector_Ct','value':100,'worst':97,'thresh':10,'raw':{'value':0}},
                    {'id':197,'name':'Current_Pending_Sector','raw':{'value':0}},
                    {'id':198,'name':'Offline_Uncorrectable','raw':{'value':0}},
                    {'id':194,'name':'Temperature_Celsius','raw':{'value':9999,'string':'32 (Min/Max 20/40)'}}
                ]}}";
            var disk = Parse(ata);
            var mechanical=Parse(@"{'ata_smart_attributes':{'table':[
                {'id':3,'name':'Spin_Up_Time','raw':{'value':8250}},
                {'id':4,'name':'Start_Stop_Count','raw':{'value':18}},
                {'id':240,'name':'Head_Flying_Hours','raw':{'value':99}}]}}");
            Check(mechanical.MechanicalCounters && !disk.MechanicalCounters,"mechanical attributes without RPM");
            Check(disk.State == Condition.Good && disk.Life == null && disk.Temperature == 32 &&
                disk.Rpm == 7200 && disk.DeviceType == "sat", "HDD identity");
            Check(disk.TotalReadBytes == 60 * 4096 && disk.TotalWriteBytes == 40 * 4096, "ATA page units");
            Check(disk.Rows[1].Id == "C5" && disk.Rows[3].Raw.StartsWith("32") && disk.Rows[0].Worst == "97", "ATA fields");
            var flagged = Parse(ata.Replace("'value':0", "'value':7"));
            Check(flagged.State == Condition.Caution && flagged.Rows[0].State == Condition.Caution &&
                flagged.Rows[1].State == Condition.Caution && flagged.Rows[2].State == Condition.Caution, "05 C5 C6");
            Check(Parse(ata.Replace("'value':100", "'value':10")).State == Condition.Bad, "threshold");
            Check(Parse(ata, 8).State == Condition.Bad && Parse(ata, 32).State == Condition.Caution, "exit flags");

            const string nvme = @"{'nvme_smart_health_information_log':{
                'critical_warning':0,'percentage_used':12,'power_on_hours':124,'power_cycles':7,
                'data_units_read':12345678901,'data_units_written':100,'temperature_sensors':[31,null,41],
                'media_errors':0,'num_err_log_entries':301,'available_spare':100,'available_spare_threshold':10}}";
            var ssd = Parse(nvme);
            Check(ssd.State == Condition.Good && ssd.Life == 88 && ssd.Hours == 124 && ssd.Cycles == 7, "NVMe health");
            Check(ssd.TotalReadBytes == 12345678901L * 512000 && ssd.TotalWriteBytes == 51200000, "NVMe units");
            Check(ssd.Rows[ssd.Rows.Count - 1].Name.EndsWith("3"), "sensor index");
            Check(Parse(nvme.Replace("12345678901", "9223372036854775807")).TotalReadBytes == null, "overflow");
            var worn = Parse(nvme.Replace("used':12", "used':120"));
            Check(worn.Life == 0 && worn.State == Condition.Caution, "endurance");
            Check(Parse(nvme.Replace("warning':0", "warning':8")).State == Condition.Bad, "read-only");
            Check(Parse(nvme.Replace("spare':100", "spare':8")).State == Condition.Bad, "spare");
            Check(Parse(nvme.Replace("errors':0", "errors':2")).State == Condition.Caution, "media errors");
            Check(Parse("invalid").State == Condition.Unknown && Parse("{}").State == Condition.Unknown, "missing data");
            Check(Parse("{'error':'Error=5'}", 2).Message.Contains("管理员"), "permission");
            Check(Smart.StandbyCommand(null, "sat") != null, "invalid target");
        }
    }
}
