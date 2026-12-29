using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace L4D2Desk
{
    // Compiled only into the test executable. No temporary files or game data are needed.
    internal static class AddonListChecks
    {
        private static byte[] Bytes(Encoding codec, string text)
        {
            return codec.GetPreamble().Concat(codec.GetBytes(text)).ToArray();
        }

        private static Dictionary<string, bool> One(string key, bool state)
        {
            return new Dictionary<string, bool> { { key, state } };
        }

        private static void Reject(Action<bool, string> check, string label, Action operation)
        {
            bool rejected = false;
            try { operation(); }
            catch (InvalidDataException ex) { rejected = !string.IsNullOrWhiteSpace(ex.Message); }
            check(rejected, "清单拒绝：" + label);
        }

        private static void RoundTrip(Action<bool, string> check, Encoding codec, string label)
        {
            // 中.vpk has an unambiguous encoding in both GBK and BOM-less UTF-8.
            const string header = "// \"中.vpk\" \"0\" }\r\n\"AdDoNLiSt\"\t{\n";
            const string first = "\t\"AdDoNs\\WoRkShOp/241090600.VPK\"\t\"";
            const string middle = "\" // \"1\" {\r\n    \"中.vpk\"  \"";
            const string last = "\"\r\n    \"other file.vpk\"  0 // unchanged\r\n";
            const string tail = "  }\t// suffix 0";
            const string source = header + first + "0" + middle + "1" + last + tail;
            const string toggled = header + first + "1" + middle + "0" + last + tail;
            var original = Bytes(codec, source);
            var states = AddonListEditor.Read(original);
            check(states.Count == 3 && !states["WORKSHOP/241090600.vpk"] && states["中.VPK"] && !states["other file.vpk"], label + " 规范键与原状态");
            var changes = One(@"workshop\241090600.vpk", true);
            changes.Add("中.VPK", false);
            var edited = AddonListEditor.Set(original, changes, false);
            check(edited.SequenceEqual(Bytes(codec, toggled)) && original.SequenceEqual(Bytes(codec, source)), label + " 只改两位，原数组不变");
            check(AddonListEditor.Set(edited, states, false).SequenceEqual(original), label + " 逆操作还原每个字节");
            check(AddonListEditor.Set(edited, changes, false).SequenceEqual(edited), label + " 重复设置不改字节");
            changes.Add("新 地图.vpk", true);
            const string inserted = header + first + "1" + middle + "0" + last + "    \"新 地图.vpk\"  \"1\"\r\n" + tail;
            var added = AddonListEditor.Set(original, changes, true);
            check(added.SequenceEqual(Bytes(codec, inserted)) && AddonListEditor.Read(added)["新 地图.vpk"], label + " 同批切换和新增，保留缩进、混合换行和尾注释");
        }

        public static void Run(Action<bool, string> check)
        {
            RoundTrip(check, new UTF8Encoding(false, true), "UTF-8");
            RoundTrip(check, new UTF8Encoding(true, true), "UTF-8 BOM");
            RoundTrip(check, Encoding.GetEncoding(936), "GBK");
            RoundTrip(check, new UnicodeEncoding(false, true, true), "UTF-16LE");
            RoundTrip(check, new UnicodeEncoding(true, true, true), "UTF-16BE");

            var ascii = Encoding.ASCII;
            const string compact = "AddonList{workshop\\42.vpk 0 \"a.vpk\" 1}//}";
            byte[] raw = ascii.GetBytes(compact);
            var selected = AddonListEditor.Set(raw, One("WORKSHOP/42.VPK", true), false);
            check(selected.SequenceEqual(ascii.GetBytes(compact.Replace("vpk 0", "vpk 1"))), "单行、无引号值、反斜杠与末尾注释");
            var added = AddonListEditor.Set(raw, One("b.vpk", false), true);
            check(added.SequenceEqual(ascii.GetBytes(compact.Replace("1}", "1 \"b.vpk\" \"0\" }"))), "紧凑单行原位插入关闭项");
            var empty = ascii.GetBytes("\"AddonList\"\n{\n}\n");
            var more = One("a.vpk", true);
            more.Add("b.vpk", false);
            var two = AddonListEditor.Set(empty, more, true);
            var both = AddonListEditor.Read(two);
            check(both.Count == 2 && both["a.vpk"] && !both["b.vpk"] && !two.Contains((byte)'\r'), "有效空节点可添加多项且不引入 CR");
            check(AddonListEditor.Set(raw, new Dictionary<string, bool>(), false).SequenceEqual(raw), "空变更保留全部原字节");
            // A GBK trail byte 0x5C belongs to the character, not to a directory separator.
            var gbk = Encoding.GetEncoding(936);
            string dbcsName = gbk.GetString(new byte[] { 0x81, 0x5c }) + ".vpk";
            var dbcsList = gbk.GetBytes("AddonList { \"" + dbcsName + "\" 1 }");
            var dbcsEdit = AddonListEditor.Set(dbcsList, One(dbcsName, false), false);
            check(dbcsEdit.SequenceEqual(gbk.GetBytes("AddonList { \"" + dbcsName + "\" 0 }")), "GBK 双字节尾部的 0x5C 不作为路径分隔符");
            var bom = new UTF8Encoding(true, true);
            var emoji = Bytes(bom, "AddonList { \"🌧.vpk\" 0 }");
            check(AddonListEditor.Set(emoji, One("🌧.vpk", true), false).SequenceEqual(Bytes(bom, "AddonList { \"🌧.vpk\" 1 }")), "非 BMP 字符后仍定位正确");

            Reject(check, "空数组", () => AddonListEditor.Read(new byte[0]));
            Reject(check, "空输入", () => AddonListEditor.Read(null));
            Reject(check, "超过长度限制", () => AddonListEditor.Read(new byte[4194305]));
            Reject(check, "UTF-8 BOM 后非法字节", () => AddonListEditor.Read(new byte[] { 0xef, 0xbb, 0xbf, 0xff }));
            Reject(check, "UTF-16 奇数长度", () => AddonListEditor.Read(new byte[] { 0xff, 0xfe, 0x41 }));
            Reject(check, "无 BOM 的 UTF-16", () => AddonListEditor.Read(Encoding.Unicode.GetBytes(compact)));
            Reject(check, "UTF-8 和 GBK 都有效但键名不同", () => AddonListEditor.Read(Encoding.UTF8.GetBytes("AddonList{\"é.vpk\" 1}")));
            Reject(check, "纯 ASCII 清单无法选定中文编码", () => AddonListEditor.Set(raw, One("新.vpk", true), true));
            Reject(check, "GBK 无法无损加入表情符号", () => AddonListEditor.Set(Encoding.GetEncoding(936).GetBytes("AddonList{中.vpk 1}"), One("🌧.vpk", true), true));
            Reject(check, "缺项但未许可新增", () => AddonListEditor.Set(raw, One("missing.vpk", true), false));
            Reject(check, "禁止补入工坊项", () => AddonListEditor.Set(raw, One(@"AdDoNs\WORKSHOP\9.vpk", true), true));
            Reject(check, "空变更集合引用", () => AddonListEditor.Set(raw, null, false));
            var duplicates = One(@"workshop\42.vpk", true);
            duplicates.Add("addons/WORKSHOP/42.VPK", false);
            Reject(check, "变更集合规范化后键冲突", () => AddonListEditor.Set(raw, duplicates, false));

            string[] malformed = {
                "OtherList{}", "AddonList", "AddonList {", "AddonList { a.vpk 1", "AddonList {} {}", "AddonList {} tail",
                "AddonList{ a.vpk 0 a.VPK 1 }", "AddonList{ workShop/1.vpk 1 ADDONS\\workshop\\1.VPK 1 }",
                "AddonList{ nested { a.vpk 0 } }", "AddonList{ a.vpk }", "AddonList{ a.vpk 01 }", "AddonList{ a.vpk \" 1\" }",
                "AddonList{ a.vpk true }", "AddonList{ \"a.vpk\"\"1\" }", "AddonList{ a.vpk \"1\"b.vpk 0 }",
                "AddonList{ \"a\\\"b.vpk\" 0 }", "AddonList{ a.vpk \"1 }", "AddonList{ a.vpk 1 // }",
                "AddonList{ a.vpk 1 [$WIN32] }", "AddonList{ /* unsupported */ a.vpk 1 }", "AddonList{ #include \"x.vpk\" }",
                "AddonList{ a.vpk 1 }\0", "AddonList{ a.vpk 1 } AddonList{ b.vpk 0 }"
            };
            for (int i = 0; i < malformed.Length; ++i)
            {
                var bytes = ascii.GetBytes(malformed[i]);
                Reject(check, "非法结构或冲突键 #" + (i + 1), () => AddonListEditor.Set(bytes, One("ok.vpk", true), true));
            }
            string[] paths = {
                "../x.vpk", @"addons\..\x.vpk", "workshop/../a.vpk", "workshop//x.vpk", @"C:\x.vpk", @"\\server\x.vpk", "/abs.vpk",
                "sub/x.vpk", "a.vpk:stream.vpk", "NUL.vpk", "Lpt1.test.vpk", ".vpk", "a.vpk ", "a*.vpk", "a.txt", "a\"b.vpk", "a\nb.vpk", "a\0.vpk"
            };
            for (int i = 0; i < paths.Length; ++i)
            {
                string path = paths[i];
                Reject(check, "非法现有键 #" + (i + 1), () => AddonListEditor.Read(ascii.GetBytes("AddonList { \"" + path + "\" 1 }")));
                var batch = One("a.vpk", false);
                batch.Add(path, true);
                Reject(check, "非法变更键 #" + (i + 1), () => AddonListEditor.Set(raw, batch, true));
            }
            check(raw.SequenceEqual(ascii.GetBytes(compact)), "混合批次失败后原清单仍逐字节一致");
        }
    }
}
