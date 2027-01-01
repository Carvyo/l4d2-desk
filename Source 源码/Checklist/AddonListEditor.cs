using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace L4D2Desk
{
    // Only the flat AddonList subset of KeyValues. No paths from the list are opened.
    internal static class AddonListEditor
    {
        private const int MaxBytes = 4 * 1024 * 1024;
        private const int MaxEntries = 30000;
        private static readonly StringComparer Ignore = StringComparer.OrdinalIgnoreCase;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        private static readonly Encoding Gbk = Encoding.GetEncoding(936, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        private static readonly Regex Device = new Regex(@"^(?:CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|CLOCK\$|(?:COM|LPT)[0-9¹²³]) *(?:\.|$)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        private static readonly char[] Forbidden = "<>:\"/\\|?*".ToCharArray();

        public static Dictionary<string, bool> Read(byte[] original)
        {
            return new Document(original).States;
        }

        public static byte[] Set(byte[] original, IDictionary<string, bool> changes, bool allowAdd)
        {
            if (changes == null) throw new InvalidDataException(Ui.T("没有提供清单变更集合。"));
            var doc = new Document(original);
            var requested = new Dictionary<string, bool>(Ignore);
            var additions = new StringBuilder();
            int count = doc.States.Count;
            foreach (var pair in changes)
            {
                string key = Key(pair.Key);
                if (requested.ContainsKey(key)) throw new InvalidDataException(Ui.T("变更中有重复或冲突的 VPK 路径：") + key);
                requested.Add(key, pair.Value);
                if (doc.States.ContainsKey(key)) continue;
                if (!allowAdd) throw new InvalidDataException(Ui.T("清单中找不到要切换的 VPK：") + key);
                if (key.IndexOf('/') >= 0) throw new InvalidDataException(Ui.T("只允许补入本地 VPK，不能新建工坊清单项。"));
                if (++count > MaxEntries) throw new InvalidDataException(Ui.T("新增后清单条目过多。"));
                doc.Append(additions, key, pair.Value);
                if (additions.Length > MaxBytes - original.Length) throw new InvalidDataException(Ui.T("新增后清单过大。"));
            }

            // All the old switches precede the single insertion point. Copy both ranges verbatim.
            byte[] extra = doc.EncodeAddition(additions.ToString());
            if (extra.Length > MaxBytes - original.Length) throw new InvalidDataException(Ui.T("新增后清单过大。"));
            int at = doc.InsertAt;
            byte[] result = new byte[original.Length + extra.Length];
            Buffer.BlockCopy(original, 0, result, 0, at);
            Buffer.BlockCopy(extra, 0, result, at, extra.Length);
            Buffer.BlockCopy(original, at, result, at + extra.Length, original.Length - at);
            foreach (var pair in requested)
            {
                int digit;
                if (doc.Digits.TryGetValue(pair.Key, out digit)) result[digit] = (byte)(pair.Value ? '1' : '0');
            }
            if (extra.Length != 0)
            {
                var after = Read(result);
                if (after.Count != count) throw new InvalidDataException(Ui.T("新增后的清单条目数校验失败。"));
                foreach (var pair in requested)
                {
                    bool state;
                    if (!after.TryGetValue(pair.Key, out state) || state != pair.Value)
                        throw new InvalidDataException(Ui.T("新增后的清单开关校验失败。"));
                }
            }
            return result;
        }

        // Remove the two tokens only. Preserve comments and every unrelated byte including UTF-16 line endings.
        internal static byte[] Without(byte[] original, IEnumerable<string> keys, bool workshop=false)
        {
            return Remove(new Document(original),original,keys,workshop);
        }

        // A temporary add-on gets its own line in the game's normal rewrite. Drop
        // that line only if it contains nothing else. Inline comments survive.
        internal static byte[] WithoutSession(byte[] original,string leaf)
        {
            var doc=new Document(original,leaf);
            if(!doc.States.ContainsKey(leaf)) return original;
            return Remove(doc,original,new[]{leaf},false);
        }
        private static byte[] Remove(Document doc,byte[] original,IEnumerable<string> keys,bool workshop)
        {
            var cut = new SortedDictionary<int,int>();
            foreach(string raw in keys)
            {
                string key = Key(raw);
                if((key.IndexOf('/')>=0 && (!workshop || !Regex.IsMatch(key,@"\Aworkshop/[1-9][0-9]{0,19}\.vpk\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))) ||
                    !doc.States.Remove(key)) throw new InvalidDataException(Ui.T("只可移出已登记的 VPK。"));
                var span = doc.Spans[key];
                cut.Add(span[0],span[1]);
                cut.Add(span[2],span[3]);
            }
            using(var stream = new MemoryStream())
            {
                int offset=0;
                foreach(var fragment in cut)
                {
                    stream.Write(original,offset,fragment.Key-offset);
                    offset=fragment.Value;
                }
                stream.Write(original,offset,original.Length-offset);
                var result=stream.ToArray();
                var after=Read(result);
                if(after.Count!=doc.States.Count) throw new InvalidDataException(Ui.T("移出后的清单数量不正确。"));
                foreach(var pair in doc.States)
                {
                    bool state;
                    if(!after.TryGetValue(pair.Key,out state) || state!=pair.Value) throw new InvalidDataException(Ui.T("其他清单记录已变化。"));
                }
                return result;
            }
        }

        private static string Key(string input)
        {
            if (string.IsNullOrEmpty(input) || input.Length > 280) throw new InvalidDataException(Ui.T("VPK 路径为空或过长。"));
            string name = input.Replace('\\', '/');
            if (name.StartsWith("addons/", StringComparison.OrdinalIgnoreCase)) name = name.Substring(7);
            bool workshop = name.StartsWith("workshop/", StringComparison.OrdinalIgnoreCase);
            if (workshop) name = name.Substring(9);
            // Only one filename is allowed after the optional, known directory prefixes.
            if (name.Length <= 4 || name.Length > 255 || !name.EndsWith(".vpk", StringComparison.OrdinalIgnoreCase) ||
                name.IndexOfAny(Forbidden) >= 0 || name.Trim() != name || name.Substring(0, name.Length - 4).Trim(' ', '.').Length == 0 ||
                Device.IsMatch(name) || name[0] == '#')
                throw new InvalidDataException(Ui.T("VPK 路径不安全或不受支持，只能使用本地文件名或 workshop/文件名。"));
            foreach (char c in name)
                if (char.IsControl(c) || c == '\uFEFF' || c == '\uFFFD' || c == '\u2028' || c == '\u2029' ||
                    (c >= '\u202A' && c <= '\u202E') || (c >= '\u2066' && c <= '\u2069'))
                    throw new InvalidDataException(Ui.T("VPK 路径含有控制字符或无效字符。"));
            return workshop ? "workshop/" + name : name;
        }

        private static string TryDecode(Encoding encoding, byte[] bytes, int start)
        {
            try { return encoding.GetString(bytes, start, bytes.Length - start); }
            catch (DecoderFallbackException) { return null; }
        }

        private static string Decode(byte[] data, out Encoding codec, out int bom)
        {
            if (data == null || data.Length == 0 || data.Length > MaxBytes)
                throw new InvalidDataException(Ui.T("清单为空或超过 4 MiB，无法安全编辑。"));
            if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
            {
                codec = Utf8;
                bom = 3;
            }
            else if (data.Length >= 2 && ((data[0] == 0xFF && data[1] == 0xFE) || (data[0] == 0xFE && data[1] == 0xFF)))
            {
                codec = new UnicodeEncoding(data[0] == 0xFE, false, true);
                bom = 2;
            }
            else
            {
                bom = 0;
                if (Array.TrueForAll(data, b => b < 128))
                {
                    // ASCII is common to both encodings. Do not guess an encoding for new non-ASCII names.
                    codec = Encoding.GetEncoding(20127, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
                    return codec.GetString(data);
                }
                string utf = TryDecode(Utf8, data, 0);
                string gb = TryDecode(Gbk, data, 0);
                if (utf != null && gb != null && utf != gb)
                    throw new InvalidDataException(Ui.T("无 BOM 清单可同时按 UTF-8 和 GBK 解读，内容不同，无法确定编码。"));
                codec = utf != null ? Utf8 : Gbk;
                if (utf != null || gb != null) return utf ?? gb;
                throw new InvalidDataException(Ui.T("清单不是有效的 UTF-8、GBK 或带 BOM 的 UTF-16。"));
            }
            string text = TryDecode(codec, data, bom);
            if (text == null) throw new InvalidDataException(Ui.T("清单内容与编码标记不符，或字符不完整。"));
            return text;
        }

        private sealed class Document
        {
            internal readonly Dictionary<string, bool> States = new Dictionary<string, bool>(Ignore);
            internal readonly Dictionary<string, int> Digits = new Dictionary<string, int>(Ignore);
            internal readonly Dictionary<string,int[]> Spans = new Dictionary<string,int[]>(Ignore);
            internal readonly int InsertAt;
            private readonly Encoding codec;
            private readonly string text;
            private int pos, measured, bytePos;
            private readonly string indent, gap, ending;
            private readonly bool leadSpace;

            internal Document(byte[] original,string session=null)
            {
                text = Decode(original, out codec, out bytePos);
                if (text.IndexOfAny(new[] { '\0', '\uFEFF', '\uFFFE', '\uFFFF', '\uFFFD' }) >= 0)
                    throw new InvalidDataException(Ui.T("清单含有空字符、额外的编码标记或损坏的字符。"));
                Skip();
                int start;
                if (!Ignore.Equals(Word(out start), "AddonList")) throw new InvalidDataException(Ui.T("需要唯一的 AddonList 根节点。"));
                Skip();
                if (pos == text.Length || text[pos++] != '{') throw new InvalidDataException(Ui.T("清单缺少起始大括号。"));
                Skip();
                string lastIndent = null, lastGap = null;
                while (pos < text.Length && text[pos] != '}')
                {
                    if (States.Count >= MaxEntries) throw new InvalidDataException(Ui.T("清单条目过多。"));
                    int keyStart = pos;
                    string key = Key(Word(out start));
                    if (States.ContainsKey(key)) throw new InvalidDataException(Ui.T("清单中有重复或冲突的 VPK 路径：") + key);
                    int end = pos;
                    Skip();
                    if (pos == end) throw new InvalidDataException(Ui.T("清单的路径与开关之间缺少分隔符。"));
                    int line = IndentationStart(keyStart);
                    if (line >= 0 && keyStart - line <= 128) lastIndent = text.Substring(line, keyStart - line);
                    if (pos - end <= 128 && IndentationStart(pos) == -1 && OnlySpaces(end, pos)) lastGap = text.Substring(end, pos - end);
                    bool ownLine=line>=0 && Ignore.Equals(session,key) && OnlySpaces(end,pos);
                    int first=ByteOffset(keyStart), last=ByteOffset(end), value=ByteOffset(pos);
                    string state = Word(out start);
                    if (state != "0" && state != "1") throw new InvalidDataException(Ui.T("清单开关只能为单个 0 或 1：") + key);
                    // In UTF-16BE the low byte of the ASCII digit is the second byte.
                    int digit = ByteOffset(start) + (codec.CodePage == 1201 ? 1 : 0);
                    if (digit >= original.Length || original[digit] != (byte)state[0]) throw new InvalidDataException(Ui.T("无法可靠定位清单开关字节。"));
                    States.Add(key, state == "1");
                    Digits.Add(key, digit);
                    var span=new[]{first,last,value,ByteOffset(pos)};
                    if(ownLine)
                    {
                        int next=pos;
                        while(next<text.Length && (text[next]==' ' || text[next]=='\t')) next++;
                        if(next<text.Length && (text[next]=='\r' || text[next]=='\n'))
                        {
                            if(text[next++]=='\r' && next<text.Length && text[next]=='\n') next++;
                            span[0]-=codec.GetByteCount(text.Substring(line,keyStart-line));
                            span[1]=span[2];
                            span[3]+=codec.GetByteCount(text.Substring(pos,next-pos));
                        }
                    }
                    Spans.Add(key,span);
                    end = pos;
                    Skip();
                    if (pos == end && pos < text.Length && text[pos] != '}') throw new InvalidDataException(Ui.T("清单条目之间缺少分隔符。"));
                }
                if (pos == text.Length) throw new InvalidDataException(Ui.T("清单缺少结束大括号。"));
                int close = pos++;
                Skip();
                if (pos != text.Length) throw new InvalidDataException(Ui.T("清单根节点之后有其他数据。"));

                // Insert before the indentation of a standalone closing brace, or inline in a compact list.
                int before = IndentationStart(close);
                if (before >= 0)
                {
                    InsertAt = ByteOffset(before);
                    indent = lastIndent ?? (close - before <= 128 ? text.Substring(before, close - before) + "\t" : "\t");
                    gap = lastGap ?? "\t";
                    ending = before > 1 && text[before - 2] == '\r' && text[before - 1] == '\n' ? "\r\n" : text[before - 1].ToString();
                }
                else
                {
                    InsertAt = ByteOffset(close);
                    indent = "";
                    leadSpace = !White(text[close - 1]);
                    gap = lastGap ?? " ";
                    ending = " ";
                }
                if (ByteOffset(text.Length) != original.Length || InsertAt >= original.Length)
                    throw new InvalidDataException(Ui.T("清单编码无法可靠对应原始字节。"));
            }

            // Monotonic offsets: do not reserialize the original or rescan its prefix per entry.
            private int ByteOffset(int index)
            {
                try { bytePos += codec.GetByteCount(text.Substring(measured, index - measured)); }
                catch (EncoderFallbackException) { throw new InvalidDataException(Ui.T("无法按原清单编码定位字节。")); }
                measured = index;
                return bytePos;
            }

            private static bool White(char c) { return c == ' ' || c == '\t' || c == '\r' || c == '\n'; }
            private bool Comment() { return pos + 1 < text.Length && text[pos] == '/' && text[pos + 1] == '/'; }

            private void Skip()
            {
                while (pos < text.Length)
                {
                    if (White(text[pos])) pos++;
                    else if (Comment())
                    {
                        while (pos < text.Length && text[pos] != '\r' && text[pos] != '\n') pos++;
                    }
                    else break;
                }
            }

            private string Word(out int start)
            {
                if (pos == text.Length) throw new InvalidDataException(Ui.T("清单条目不完整。"));
                bool quoted = text[pos] == '"';
                if (quoted) pos++;
                start = pos;
                while (pos < text.Length)
                {
                    char c = text[pos];
                    if (c == '"') break;
                    if (!quoted && (White(c) || c == '{' || c == '}')) break;
                    if (!quoted && (Comment() || c == '[' || c == ']'))
                        throw new InvalidDataException(Ui.T("无引号字段含有歧义的注释或条件表达式。"));
                    if (char.IsControl(c)) throw new InvalidDataException(Ui.T("清单字段含有换行或控制字符。"));
                    pos++;
                }
                if (pos == start) throw new InvalidDataException(Ui.T("清单字段为空，或存在不支持的嵌套结构。"));
                string word = text.Substring(start, pos - start);
                if (quoted)
                {
                    if (pos == text.Length || text[pos - 1] == '\\') throw new InvalidDataException(Ui.T("清单引号未闭合或含有不支持的引号转义。"));
                    pos++;
                }
                return word;
            }

            private int IndentationStart(int at)
            {
                while (at > 0 && (text[at - 1] == ' ' || text[at - 1] == '\t')) at--;
                return at > 0 && (text[at - 1] == '\r' || text[at - 1] == '\n') ? at : -1;
            }

            private bool OnlySpaces(int from, int to)
            {
                for (int i = from; i < to; ++i) if (text[i] != ' ' && text[i] != '\t') return false;
                return true;
            }

            internal void Append(StringBuilder builder, string key, bool value)
            {
                if (builder.Length == 0 && leadSpace) builder.Append(' ');
                builder.Append(indent).Append('"').Append(key).Append('"').Append(gap).Append('"').Append(value ? '1' : '0').Append('"').Append(ending);
            }

            internal byte[] EncodeAddition(string addition)
            {
                try
                {
                    byte[] extra = codec.GetBytes(addition);
                    if (codec.GetString(extra) != addition) throw new InvalidDataException(Ui.T("新增文件名按原编码写入后会发生变化。"));
                    return extra;
                }
                catch (EncoderFallbackException)
                {
                    throw new InvalidDataException(codec.CodePage == 20127 ? Ui.T("原清单仅含 ASCII 且无 BOM，不能确定新增非 ASCII 文件名所需的编码。") : Ui.T("新增文件名无法用清单的原编码无损表示。"));
                }
            }
        }
    }
}
