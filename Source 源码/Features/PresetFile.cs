using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    internal static class PresetFile
    {
        static bool CanShare(string key)
        {
            return !string.IsNullOrWhiteSpace(key) && key.Length<=1024 && key.Length>2 && key.IndexOfAny(new[]{'\\','<','>','\t','\r','\n'})<0 &&
                (key.StartsWith("v:") || key.StartsWith("p:") || key.StartsWith("s:")) && key.IndexOf(':',2)<0 &&
                !key.Substring(2).Split('/').Any(s=>s=="" || s=="." || s=="..");
        }
        internal static string Write(string root,Preset p)
        {
            var directory=Path.Combine(Journal.Store(root),"Presets");
            Directory.CreateDirectory(directory);Dir(directory);
            var path=Path.Combine(directory,"L4D2-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+".l4d2preset");
            var settings=new XmlWriterSettings {Encoding=new UTF8Encoding(false),Indent=true,CheckCharacters=true};
            using(var payload=new MemoryStream())
            {
                using(var w=XmlWriter.Create(payload,settings))
                {
                    w.WriteStartElement("l4d2");w.WriteAttributeString("version","1");w.WriteAttributeString("name",p.Name);
                    foreach(var item in p.Flags)
                    {
                        Assert(CanShare(item.Key),Ui.T("预设含有不支持的标识。"));
                        w.WriteStartElement("switch");w.WriteAttributeString("id",item.Key);w.WriteAttributeString("on",item.Value?"1":"0");w.WriteEndElement();
                    }
                    foreach(var opt in p.Values)
                    {
                        Assert(Key(opt.Key) && Option.Numeric(opt.Value),Ui.T("参数标识或数值有误。"));
                        w.WriteStartElement("option");w.WriteAttributeString("id",opt.Key);w.WriteAttributeString("value",opt.Value);w.WriteEndElement();
                    }
                    w.WriteEndElement();
                }
                Assert(payload.Length<=1048576,Ui.T("预设文件超过 1 MB。"));
                using(var f=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){payload.WriteTo(f);f.Flush(true);}
            }
            return path;
        }
        static bool Key(string key)
        {
            if(string.IsNullOrEmpty(key) || key.Length>256)return false;
            var parts=key.Split('/');
            return parts.Length==2 && ConfigFile.Allowed(@"left4dead2\cfg\sourcemod\"+parts[0]) && parts[1].Length>0 &&
                parts[1].All(c=>char.IsLetterOrDigit(c) || c=='_');
        }
        internal static Preset Open(string file)
        {
            Assert(file.EndsWith(".l4d2preset",StringComparison.OrdinalIgnoreCase),Ui.T("请选择 .l4d2preset 预设文件。"));
            var options=new XmlReaderSettings {XmlResolver=null,DtdProcessing=DtdProcessing.Prohibit,MaxCharactersInDocument=1048576,IgnoreWhitespace=true,IgnoreComments=true};
            using(var r=XmlReader.Create(new MemoryStream(Read(file,1048576)),options))
            {
                var flags=new Dictionary<string,bool>(Library.Ignore);
                var values=new Dictionary<string,string>(Library.Ignore);
                Assert(r.MoveToContent()==XmlNodeType.Element && r.Name=="l4d2" && r.GetAttribute("version")=="1" && !r.IsEmptyElement,Ui.T("无法识别这份预设的版本。"));
                string name=r.GetAttribute("name");
                while(r.Read() && r.NodeType!=XmlNodeType.EndElement)
                {
                    Assert(r.Depth==1 && r.NodeType==XmlNodeType.Element && r.IsEmptyElement,Ui.T("预设只允许独立的开关和数值项。"));
                    string key=r.GetAttribute("id");
                    if(r.Name=="switch")
                    {
                        string setting=r.GetAttribute("on");
                        Assert(CanShare(key) && (setting=="1" || setting=="0") && !flags.ContainsKey(key),Ui.T("预设中的开关无效或重复。"));
                        flags.Add(key,setting=="1");
                    }
                    else
                    {
                        string value=r.GetAttribute("value");
                        Assert(r.Name=="option" && Key(key) && Option.Numeric(value) && !values.ContainsKey(key),Ui.T("预设中的参数无效或重复。"));
                        values.Add(key,value);
                    }
                    Assert(flags.Count<=10000 && values.Count<=500,Ui.T("预设项目数量过多。"));
                }
                Assert(r.NodeType==XmlNodeType.EndElement && r.Name=="l4d2" && !r.Read(),Ui.T("预设包含无法识别的内容。"));
                return new Preset(name,flags,DateTime.Now,values);
            }
        }
    }
}
