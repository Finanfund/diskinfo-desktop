using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace DiskInfo
{
    internal static class Smart
    {
        const string Digest = "B5DB94E5082C042BE44994B7A4FA8F7B5C8E713B2AB1C9A560D8F7A7995EA27D";
        const string DbDigest = "DD39C6A520D38895DA61923FE26FE7C9C5EB3F42325F2E4477A06ED7A61966D0";
        static readonly string Executable = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tools", "smartctl.exe");

        static string Run(int index, string type, bool standby, out int exit)
        {
            exit = -1;
            if (index < 0 || index > 255) throw new InvalidOperationException("物理磁盘编号无效");
            string options = standby ? "-s standby,now" : "-i -H -A -j";
            if (!standby && (type == "ata" || type.StartsWith("sat", StringComparison.Ordinal)))
                options += " -l devstat,1";
            var start = new ProcessStartInfo(Executable, options + " -d " + type + " /dev/pd" + index)
            {
                WorkingDirectory = Path.GetDirectoryName(Executable),
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
                RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8
            };
            using (var file = File.OpenRead(Executable))
            using (var db = File.OpenRead(Path.Combine(start.WorkingDirectory, "drivedb.h")))
            using (var sha = SHA256.Create())
            using (var process = new Process { StartInfo = start })
            {
                if (BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "") != Digest)
                    throw new InvalidOperationException("smartctl.exe 文件校验失败");
                if (BitConverter.ToString(sha.ComputeHash(db)).Replace("-", "") != DbDigest)
                    throw new InvalidOperationException("drivedb.h 文件校验失败");
                process.Start();
                var output = process.StandardOutput.ReadToEndAsync();
                var errors = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(8000))
                {
                    try { process.Kill(); } catch (InvalidOperationException) { }
                    throw new TimeoutException("设备响应超时");
                }
                if (!Task.WaitAll(new Task[] { output, errors }, 1000))
                    throw new TimeoutException("读取设备输出超时");
                exit = process.ExitCode;
                return output.Result;
            }
        }

        internal static string StandbyCommand(Drive drive, string deviceType)
        {
            if (drive == null || !drive.CanControl || !drive.IsHdd || drive.IsSystem ||
                !(deviceType == "sat" || deviceType == "sat,12" || deviceType == "sat,16" ||
                  (deviceType == "ata" && !IsUsb(drive))))
                return "设备不符合待机条件";
            try
            {
                Run(drive.Index, deviceType, true, out int exit);
                return exit == 0 ? null : "待机命令失败，smartctl 退出码 " + exit;
            }
            catch (Exception e) { return "无法确认待机结果，" + e.Message; }
        }

        static bool IsUsb(Drive drive) => string.Equals(drive.Bus, "USB", StringComparison.OrdinalIgnoreCase);

        public static SmartData Read(Drive drive)
        {
            var modes = IsUsb(drive) ? new[] { "sat", "sat,12", "auto" } :
                string.Equals(drive.Bus, "NVMe", StringComparison.OrdinalIgnoreCase) ? new[] { "nvme", "auto" } :
                drive.IsHdd ? new[] { "ata", "sat", "auto" } : new[] { "auto", "ata", "sat" };
            SmartData best = null;
            try
            {
                foreach (string type in modes)
                {
                    string json = Run(drive.Index, type, false, out int exit);
                    var data = Parse(json, exit, type);
                    if (data.Rows.Count != 0 || data.State == Condition.Bad) return data;
                    if (best == null || data.State != Condition.Unknown ||
                        (best.Model == "" && data.Model != "")) best = data;
                    if ((exit & 1) != 0 || Denied(json)) break;
                }
            }
            catch (Exception e) { return new SmartData { Message = "读取 SMART 失败，" + e.Message }; }
            return best;
        }

        static bool Denied(string json) => json != null && System.Text.RegularExpressions.Regex.IsMatch(
            json, @"Access (?:is )?denied|Error\s*=\s*5\b|拒绝访问", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        static object Get(Json data, string key)
        {
            if (data != null && data.TryGetValue(key, out object value)) return value;
            return null;
        }
        static Json Child(Json data, string key) => Get(data, key) as Json;
        static object[] Items(Json data, string key) => Get(data, key) as object[] ?? Array.Empty<object>();
        static string Str(Json data, string key) => Convert.ToString(Get(data, key), CultureInfo.InvariantCulture).Trim();
        static long? Number(Json data, string key) => long.TryParse(Str(data, key), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out long n) ? n : (long?)null;
        static int? Int(Json data, string key) => int.TryParse(Str(data, key), out int n) ? n : (int?)null;
        static long? Bytes(long? count, long? unit) =>
            count >= 0 && unit > 0 && count <= long.MaxValue / unit ? count * unit : null;

        internal static SmartData Parse(string json, int exit, string type)
        {
            if ((exit & 2) != 0 && Denied(json))
                return new SmartData { Message = "访问被拒绝，请以管理员身份运行以读取 SMART" };
            Json root;
            try { root = new JavaScriptSerializer().DeserializeObject(json ?? "") as Json; }
            catch (ArgumentException) { root = null; }
            catch (InvalidOperationException) { root = null; }
            if (root == null) return new SmartData { Message = "无法解析 SMART 数据，退出码 " + exit };

            var device = Child(root, "device");
            var nvme = Child(root, "nvme_smart_health_information_log");
            var speed = Child(root, "interface_speed");
            var sata = Str(Child(root, "sata_version"), "string");
            var data = new SmartData {
                DeviceType = type == "auto" ? Str(device, "type") : type,
                Model = Str(root, "model_name"), Serial = Str(root, "serial_number"), Firmware = Str(root, "firmware_version"),
                Interface = nvme != null ? "NVMe" : sata != "" ? "SATA" : Str(device, "protocol"),
                Standard = nvme != null ? Str(Child(root, "nvme_version"), "string") : Str(Child(root, "ata_version"), "string"),
                Transfer = Str(Child(speed, "current"), "string"),
                Rpm = Int(root, "rotation_rate"), Temperature = Int(Child(root, "temperature"), "current") ?? Int(nvme, "temperature"),
                Hours = Number(Child(root, "power_on_time"), "hours") ?? Number(nvme, "power_on_hours"),
                Cycles = Number(root, "power_cycle_count") ?? Number(nvme, "power_cycles")
            };
            string maximum = Str(Child(speed, "max"), "string");
            if (maximum != "" && data.Transfer != "") data.Transfer += " | " + maximum;
            var passed = Get(Child(root, "smart_status"), "passed") as bool?;
            var notes = new List<string>();
            if (passed == true || (passed == null && Int(nvme, "critical_warning") == 0))
                data.State = Condition.Good;
            if (passed == false || (exit & 8) != 0) Flag(data, notes, Condition.Bad, "SMART 健康检查未通过");
            if (nvme != null) ReadNvme(data, notes, nvme);
            else ReadAta(data, notes, root);
            if ((exit & 16) != 0 && data.State != Condition.Bad) Flag(data, notes, Condition.Bad, "预故障属性达到阈值");
            if ((exit & 32) != 0 && data.State < Condition.Caution) Flag(data, notes, Condition.Caution, "曾有属性达到阈值");
            if (data.Rows.Count > 0)
            {
                data.Features = "S.M.A.R.T.";
                if (Get(Child(root, "trim"), "supported") as bool? == true) data.Features += "、TRIM";
                if (data.State == Condition.Unknown) notes.Add("设备未返回整体健康状态");
            }
            else if (Get(Child(root, "smart_support"), "enabled") as bool? == false) notes.Add("设备未启用 SMART");
            else notes.Add("未读取到 SMART 属性，请检查权限及设备透传支持（退出码 " + exit + "）");
            data.Message = string.Join("；", notes);
            return data;
        }

        static void Flag(SmartData data, List<string> notes, Condition state, string note)
        {
            if (data.State < state) data.State = state;
            notes.Add(note);
        }

        // Vendor-specific attributes can reuse a standard ID with a different meaning.
        static readonly Dictionary<string, string> AtaNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Raw_Read_Error_Rate"]="底层读取错误率", ["Throughput_Performance"]="吞吐性能",
            ["Spin_Up_Time"]="主轴起转时间", ["Start_Stop_Count"]="启停次数",
            ["Reallocated_Sector_Ct"]="重映射扇区数", ["Read_Channel_Margin"]="读取通道余量",
            ["Seek_Error_Rate"]="寻道错误率", ["Seek_Time_Performance"]="寻道时间性能",
            ["Power_On_Hours"]="通电小时数", ["Spin_Retry_Count"]="主轴起转重试次数",
            ["Calibration_Retry_Count"]="校准重试次数", ["Power_Cycle_Count"]="通电次数",
            ["Read_Soft_Error_Rate"]="读取软错误率", ["Helium_Level"]="氦气水平",
            ["Helium_Condition_Lower"]="氦气状态下限", ["Helium_Condition_Upper"]="氦气状态上限",
            ["Program_Fail_Count_Chip"]="芯片编程失败次数", ["Erase_Fail_Count_Chip"]="芯片擦除失败次数",
            ["Wear_Leveling_Count"]="磨损均衡计数", ["Used_Rsvd_Blk_Cnt_Chip"]="芯片已用备用块数",
            ["Used_Rsvd_Blk_Cnt_Tot"]="已用备用块总数", ["Unused_Rsvd_Blk_Cnt_Tot"]="剩余备用块总数",
            ["Program_Fail_Cnt_Total"]="编程失败总次数", ["Erase_Fail_Count_Total"]="擦除失败总次数",
            ["Runtime_Bad_Block"]="运行中坏块数", ["End-to-End_Error"]="端到端错误数",
            ["Reported_Uncorrect"]="已报告的不可校正错误", ["Command_Timeout"]="命令超时",
            ["High_Fly_Writes"]="磁头过高写入次数", ["Airflow_Temperature_Cel"]="气流温度",
            ["G-Sense_Error_Rate"]="冲击感应错误率", ["Power-Off_Retract_Count"]="断电磁头回收次数",
            ["Load_Cycle_Count"]="磁头装卸循环次数", ["Temperature_Celsius"]="磁盘温度",
            ["Hardware_ECC_Recovered"]="硬件 ECC 校正次数", ["Reallocated_Event_Count"]="重映射事件数",
            ["Current_Pending_Sector"]="待映射扇区数", ["Offline_Uncorrectable"]="离线不可校正扇区数",
            ["UDMA_CRC_Error_Count"]="接口 CRC 错误次数", ["Multi_Zone_Error_Rate"]="多区写入错误率",
            ["Soft_Read_Error_Rate"]="软读取错误率", ["Data_Address_Mark_Errs"]="数据地址标记错误",
            ["Run_Out_Cancel"]="偏摆补偿", ["Soft_ECC_Correction"]="软件 ECC 校正次数",
            ["Thermal_Asperity_Rate"]="热凸起错误率", ["Flying_Height"]="磁头飞行高度",
            ["Spin_High_Current"]="起转高电流次数", ["Spin_Buzz"]="主轴起转振动",
            ["Offline_Seek_Performnce"]="离线寻道性能", ["Disk_Shift"]="盘片偏移",
            ["Loaded_Hours"]="磁头加载小时数", ["Load_Retry_Count"]="磁头加载重试次数",
            ["Load_Friction"]="磁头加载摩擦", ["Load-in_Time"]="磁头加载时间",
            ["Torq-amp_Count"]="扭矩放大次数", ["Head_Amplitude"]="磁头振幅",
            ["Available_Reservd_Space"]="可用备用空间", ["Media_Wearout_Indicator"]="介质磨损指标",
            ["Head_Flying_Hours"]="磁头飞行小时数", ["Total_LBAs_Written"]="累计写入逻辑块数",
            ["Total_LBAs_Read"]="累计读取逻辑块数", ["Read_Error_Retry_Rate"]="读取错误重试率",
            ["Free_Fall_Sensor"]="自由落体感应次数", ["Unknown_Attribute"]="厂商自定义属性"
        };

        static void ReadAta(SmartData data, List<string> notes, Json root)
        {
            var unit = Number(root, "logical_block_size");
            foreach (var page in Items(Child(root, "ata_device_statistics"), "pages"))
            {
                if (Int(page as Json, "number") != 1) continue;
                foreach (var entry in Items(page as Json, "table"))
                {
                    var stat = entry as Json;
                    if (Get(Child(stat, "flags"), "valid") as bool? == false) continue;
                    // ATA General Statistics offsets are in bytes, counters in logical sectors.
                    if (Int(stat, "offset") == 0x18) data.TotalWriteBytes = Bytes(Number(stat, "value"), unit);
                    if (Int(stat, "offset") == 0x28) data.TotalReadBytes = Bytes(Number(stat, "value"), unit);
                }
            }
            bool spinUp=false, startStop=false, heads=false;
            foreach (var entry in Items(Child(root, "ata_smart_attributes"), "table"))
            {
                var attr = entry as Json;
                int id = Int(attr, "id") ?? 0;
                if (id < 1 || id > 255) continue;
                string key = Str(attr, "name");
                if (!AtaNames.TryGetValue(key, out string name))
                    name = key == "" ? "厂商自定义属性" : "厂商属性 · " + key;
                var raw = Child(attr, "raw");
                var value = Number(raw, "value");
                if (id == 3 && key == "Spin_Up_Time" && value > 0) spinUp=true;
                if (id == 4 && key == "Start_Stop_Count" && value > 0) startStop=true;
                if ((id == 193 && key == "Load_Cycle_Count") || (id == 240 && key == "Head_Flying_Hours")) heads=true;
                string display = Str(raw, "string");
                if (display == "") display = Str(raw, "value");
                var row = new AttributeRow {
                    Id = id.ToString("X2"), Name = name, Current = Str(attr, "value"), Worst = Str(attr, "worst"),
                    Threshold = Str(attr, "thresh"), Raw = display, State = Condition.Good
                };
                var threshold = Int(attr, "thresh");
                string failure = Str(attr, "when_failed");
                if (failure == "now" || (threshold > 0 && Int(attr, "value") <= threshold))
                    Flag(data, notes, row.State = Condition.Bad, name + "达到阈值");
                else if (failure == "past") Flag(data, notes, row.State = Condition.Caution, name + "曾达到阈值");
                else if (value > 0 && (id == 5 || id == 197 || id == 198 || key == "Reported_Uncorrect"))
                    Flag(data, notes, row.State = Condition.Caution, name + " " + display);
                data.Rows.Add(row);
                if (key == "Power_Cycle_Count" && data.Cycles == null) data.Cycles = value;
                if (key == "Power_On_Hours" && data.Hours == null && long.TryParse(display, out long hours)) data.Hours = hours;
                if (key == "Total_LBAs_Read" && data.TotalReadBytes == null) data.TotalReadBytes = Bytes(value, unit);
                if (key == "Total_LBAs_Written" && data.TotalWriteBytes == null) data.TotalWriteBytes = Bytes(value, unit);
            }
            data.MechanicalCounters=spinUp && startStop && heads;
        }

        static void ReadNvme(SmartData data, List<string> notes, Json log)
        {
            data.TotalReadBytes = Bytes(Number(log, "data_units_read"), 512000);
            data.TotalWriteBytes = Bytes(Number(log, "data_units_written"), 512000);
            var used = Int(log, "percentage_used");
            if (used >= 0 && used <= 255) data.Life = Math.Max(0, 100 - used.Value);
            var spare = Int(log, "available_spare");
            var threshold = Int(log, "available_spare_threshold");
            var critical = Int(log, "critical_warning");
            string[] warning = { "备用空间不足", "温度超限", "可靠性下降", "介质只读", "易失性存储器备份失效", "持久性内存区域异常" };

            void Add(int id, string key, string name, string unit = "", Condition state = Condition.Good)
            {
                string raw = Str(log, key + "_s");
                if (raw == "") raw = Str(log, key);
                if (raw == "") return;
                if (state >= Condition.Caution) Flag(data, notes, state, name + " " + raw + unit);
                var display = long.TryParse(raw, out long value) ? value.ToString("N0") + unit : raw + unit;
                var total = id == 6 ? data.TotalReadBytes : id == 7 ? data.TotalWriteBytes : null;
                if (total.HasValue) display = (total.Value / 1073741824L).ToString("N0") + " GiB";
                data.Rows.Add(new AttributeRow { Id = id.ToString("X2"), Name = name, Raw = raw,
                    Current = display, Threshold = key == "available_spare" && threshold.HasValue ? threshold + "%" : "", State = state });
            }
            Add(1, "critical_warning", "严重警告", "", critical > 0 ? Condition.Bad : Condition.Good);
            for (int bit = 0; bit < warning.Length; ++bit)
                if ((critical.GetValueOrDefault() & (1 << bit)) != 0) notes.Add(warning[bit]);
            Add(2, "temperature", "综合温度", " °C");
            Add(3, "available_spare", "可用备用空间", "%", spare < threshold ? Condition.Bad : Condition.Good);
            Add(4, "available_spare_threshold", "备用空间阈值", "%");
            Add(5, "percentage_used", "已用寿命", "%", used >= 90 ? Condition.Caution : Condition.Good);
            Add(6, "data_units_read", "读取数据单元（512 kB）");
            Add(7, "data_units_written", "写入数据单元（512 kB）");
            Add(8, "host_reads", "主机读取命令数");
            Add(9, "host_writes", "主机写入命令数");
            Add(10, "controller_busy_time", "控制器忙碌时间", " 分");
            Add(11, "power_cycles", "通电次数");
            Add(12, "power_on_hours", "通电时间", " 小时");
            Add(13, "unsafe_shutdowns", "非正常关机次数");
            Add(14, "media_errors", "介质与数据完整性错误", "", Number(log, "media_errors") > 0 ? Condition.Caution : Condition.Good);
            Add(15, "num_err_log_entries", "错误日志条目数");
            Add(16, "warning_temp_time", "警告温度累计时间", " 分");
            Add(17, "critical_comp_time", "临界温度累计时间", " 分");
            int i = 0;
            foreach (var sensor in Items(log, "temperature_sensors"))
            {
                ++i;
                if (sensor != null) data.Rows.Add(new AttributeRow { Id = (17 + i).ToString("X2"),
                    Name = "温度传感器 " + i, Current = sensor + " °C", Raw = sensor.ToString(), State = Condition.Good });
            }
        }
    }
}
