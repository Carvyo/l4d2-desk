using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace L4D2Desk
{
    // KeyValues 的非递归只读子集。文件中出现的 #include、#base 从不解析为磁盘路径。
    internal static class ValveText
    {
        internal static IEnumerable<string> Tokens(string s)
        {
            int i = 0;
            while (i < s.Length)
            {
                char c = s[i++];
                if (char.IsWhiteSpace(c) || c == 0 || c == '\uFEFF') continue;
                if (c == '/' && i < s.Length && s[i] == '/')
                {
                    while (i < s.Length && s[i] != '\n' && s[i] != '\r') i++;
                    continue;
                }
                if (c == '{' || c == '}') { yield return c.ToString(); continue; }
                if (c != '"')
                {
                    int start = i-1;
                    while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] != '"' && s[i] != '{' && s[i] != '}' && s[i] != 0) i++;
                    yield return s.Substring(start, i-start);
                    continue;
                }
                var value = new StringBuilder();
                while (i < s.Length)
                {
                    c = s[i++];
                    if (c == '"') break;
                    if (c == '\\' && i < s.Length && (s[i] == '"' || s[i] == '\\')) c = s[i++];
                    value.Append(c);
                }
                yield return value.ToString();
            }
        }
        public static Dictionary<string,string> Pairs(string text)
        {
            var result = new Dictionary<string,string>(Library.Ignore);
            string pending = null;
            foreach (var token in Tokens(text))
            {
                if (token == "{" || token == "}") { pending = null; continue; }
                if (pending == null) pending = token;
                else
                {
                    if (result.Count >= 30000) throw new InvalidDataException(Ui.T("清单条目过多"));
                    result[pending.Replace('\\','/')] = token;
                    pending = null;
                }
            }
            return result;
        }
    }

    internal sealed class Vpk
    {
        public string Title = "", Author = "", Description = "", Version = "";
        public int Assets, Maps, Missions;
        internal bool CampaignFlag;
        internal readonly List<MissionLevel> CampaignOrder = new List<MissionLevel>();
        public bool ExternalInfo, SeparateVolumes, UntrustedEntry;
        public long ContentBytes;
        internal readonly Dictionary<ushort,long> Volumes = new Dictionary<ushort,long>();
        public readonly List<string> Chapters = new List<string>();
        public readonly List<string> PlayableNames = new List<string>();
        public readonly HashSet<string> Types = new HashSet<string>(Library.Ignore);
        public bool IsMap { get { return Maps > 0 || Missions > 0; } }
        public string Hint
        {
            get
            {
                if (Maps > 0) return Ui.T("包内含 ") + Maps + Ui.T(" 个地图文件") + (Missions > 0 ? Ui.T("及战役清单。") : Ui.T("，尚未找到战役清单。 "));
                if (Missions > 0) return Ui.T("包含战役清单，未见地图文件。可能需要其他分卷。");
                return Types.Count > 0 ? Ui.T("包内资源涉及：") + string.Join(Ui.T("、"), Types.Select(Ui.T)) + Ui.T("。具体用途以作者说明为准。") : Ui.T("未识别到用途说明，可核对原始下载页。");
            }
        }
        static string Word(BinaryReader b, long stop)
        {
            long start = b.BaseStream.Position;
            while (b.BaseStream.Position < stop && b.BaseStream.Position - start <= 2048)
            {
                if (b.ReadByte() != 0) continue;
                int n = (int)(b.BaseStream.Position - start - 1);
                if (n == 0) return "";
                b.BaseStream.Position = start;
                var bytes = b.ReadBytes(n);
                b.ReadByte();
                return Library.Decode(bytes);
            }
            throw new InvalidDataException(Ui.T("VPK 索引字符串过长或不完整"));
        }
        void Record(string dir, string file, string ext)
        {
            string d = dir.Replace('\\','/').Trim('/').ToLowerInvariant() + "/";
            if (ext == "bsp" && d.StartsWith("maps/"))
            {
                Maps++;
                if (Chapters.Count < 64) Chapters.Add(Library.Clean(file,120));
                // Keep raw BSP names separate from cleaned display strings. Never turn a truncated name into a command.
                if (Library.Ignore.Equals(dir,"maps") && file.Length<=128) PlayableNames.Add(file);
            }
            if (ext == "txt" && d.StartsWith("missions/")) Missions++;
            if (d.StartsWith("sound/")) Types.Add("声音");
            else if (d.StartsWith("models/")) Types.Add("模型");
            else if (d.StartsWith("materials/")) Types.Add("材质");
            else if (d.StartsWith("particles/")) Types.Add("粒子特效");
            else if (d.StartsWith("resource/")) Types.Add("界面或文本");
            else if (d.StartsWith("scripts/")) Types.Add("脚本");
        }
        void Metadata(string text)
        {
            var data = ValveText.Pairs(text);
            string v;
            if (data.TryGetValue("addontitle",out v)) Title = Library.Clean(v,170);
            if (data.TryGetValue("addonauthor",out v)) Author = Library.Clean(v,120);
            if (data.TryGetValue("addondescription",out v)) Description = Library.Clean(v,850);
            if (data.TryGetValue("addonversion",out v)) Version = Library.Clean(v,45);
            CampaignFlag = (data.TryGetValue("addoncontent_campaign",out v) && v=="1") ||
                           (data.TryGetValue("addoncontent_map",out v) && v=="1");
        }
        // Only small embedded text records are needed for the campaign view. No external volumes or directives.
        static string EmbeddedText(BinaryReader h, byte[] bytes, int pos, ushort preload, long offset, uint length)
        {
            var blob = new byte[preload + (int)length];
            Buffer.BlockCopy(bytes, pos, blob, 0, preload);
            if (length != 0)
            {
                h.BaseStream.Position = offset;
                int got = 0;
                while (got < length)
                {
                    int n = h.Read(blob, preload + got, (int)length - got);
                    if (n == 0) throw new EndOfStreamException();
                    got += n;
                }
            }
            return Library.Decode(blob);
        }
        public static Vpk Read(string path, CancellationToken token, Action<string,uint,long> index = null, TexturePack textures = null)
        {
            var info = new Vpk();
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var h = new BinaryReader(stream))
            {
                if (h.ReadUInt32() != 0x55AA1234) throw new InvalidDataException(Ui.T("非标准 VPK 文件头"));
                uint version = h.ReadUInt32(), size = h.ReadUInt32();
                if (version != 1 && version != 2) throw new InvalidDataException(Ui.T("尚不支持此 VPK 版本"));
                long start = version == 2 ? 28 : 12, end = start + size;
                if (size == 0 || size > 33554432 || end > stream.Length) throw new InvalidDataException(Ui.T("VPK 目录过大或越界"));
                long dataLimit = version == 2 ? end + h.ReadUInt32() : stream.Length;
                if (dataLimit > stream.Length) throw new InvalidDataException(Ui.T("VPK 数据区不完整"));
                stream.Position = start;
                var bytes = h.ReadBytes((int)size);
                if (bytes.Length != size) throw new EndOfStreamException();
                bool haveInfo = false;
                int budget = 1024 * 1024, manifests = 0;
                using (var tree = new MemoryStream(bytes, false))
                using (var b = new BinaryReader(tree))
                {
                    int nodes = 0;
                    for (;;)
                    {
                        token.ThrowIfCancellationRequested();
                        string ext = Word(b, size).ToLowerInvariant();
                        if (ext.Length == 0) break;
                        if (++nodes > 300000) throw new InvalidDataException(Ui.T("索引过大"));
                        for (;;)
                        {
                            token.ThrowIfCancellationRequested();
                            string dir = Word(b, size);
                            if (dir.Length == 0) break;
                            if (++nodes > 300000) throw new InvalidDataException(Ui.T("索引过大"));
                            for (;;)
                            {
                                token.ThrowIfCancellationRequested();
                                string name = Word(b, size);
                                if (name.Length == 0) break;
                                if (++info.Assets > 250000) throw new InvalidDataException(Ui.T("VPK 资源条目过多"));
                                uint crc = b.ReadUInt32();
                                ushort preload = b.ReadUInt16(), archive = b.ReadUInt16();
                                uint offset = b.ReadUInt32(), length = b.ReadUInt32();
                                if (b.ReadUInt16() != 0xffff || tree.Position + preload > size)
                                    throw new InvalidDataException(Ui.T("VPK 文件条目不完整"));
                                if (archive == 0x7fff && length != 0 && end + offset + length > dataLimit)
                                    throw new InvalidDataException(Ui.T("VPK 资源数据缺失"));
                                info.ContentBytes += (long)preload + length;
                                if (length > 0 && archive != 0x7fff)
                                {
                                    info.SeparateVolumes = true;
                                    long required;
                                    info.Volumes.TryGetValue(archive,out required);
                                    info.Volumes[archive] = Math.Max(required,(long)offset+length);
                                }
                                string normalized = dir.Replace('\\','/');
                                if (name.Contains("/") || name.Contains("\\") || name.Contains(":") || name == ".." || name == "." ||
                                    normalized.StartsWith("/") || normalized.Contains(":") || normalized.Split('/').Any(part=>part==".." || part==".") ||
                                    ext.IndexOfAny(new[]{'/', '\\', ':', '.'}) >= 0 ||
                                    new[]{"exe","dll","so","bat","cmd","com","msi","ps1","vbs","lnk","scr","smx"}.Contains(ext)) info.UntrustedEntry = true;
                                info.Record(dir, name, ext);
                                if (index != null || (textures != null && ext == "vtf"))
                                {
                                    string key = (normalized == " " ? "" : normalized.Trim('/') + "/") + name + (ext == " " ? "" : "." + ext);
                                    index?.Invoke(key, crc, (long)preload + length);
                                    if (textures != null && ext == "vtf")
                                        textures.Add(key, bytes, (int)tree.Position, preload, stream, end, archive, offset, length);
                                }
                                if (!haveInfo && dir.Trim().Length == 0 && ext == "txt" && name.Equals("addoninfo", StringComparison.OrdinalIgnoreCase))
                                {
                                    haveInfo = true;
                                    if (length > 262144 || (length != 0 && archive != 0x7fff)) info.ExternalInfo = true;
                                    else info.Metadata(EmbeddedText(h, bytes, (int)tree.Position, preload, end + offset, length));
                                }
                                else if (ext=="txt" && Library.Ignore.Equals(normalized,"missions") && ++manifests<=64 &&
                                         (length==0 || archive==0x7fff) && (long)preload+length<=262144 && (long)preload+length<=budget)
                                {
                                    budget-=preload+(int)length;
                                    MissionLevel.Read(info.CampaignOrder, name, EmbeddedText(h, bytes, (int)tree.Position, preload, end + offset, length));
                                }
                                tree.Position += preload;
                            }
                        }
                    }
                }
            }
            return info;
        }
    }
}
