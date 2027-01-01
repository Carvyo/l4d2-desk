using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace L4D2Desk
{
    // Only enum values, numbers and known module basenames cross the session boundary.
    // The transient render logs, minidump, exception address and paths stay out of history.
    internal sealed class ExitEvidence
    {
        internal enum Link { None, Start, Timeout, ChildExit, Lost, Device, Command }
        internal Link Fault;
        internal uint Detail;
        internal CrashStamp Dump;
        static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
        internal bool Present=>Dump!=null||Fault!=Link.None;
        internal static string Hex(uint code)=>"0x"+code.ToString("X8",Inv);

        const string Time=@"^[0-9]{2}:[0-9]{2}:[0-9]{2}\.[0-9]{3} ";
        static readonly Regex Client=new Regex(Time+@"(?:x64 host could not start error=(?<start>[0-9]{1,10})|connection stopped wait=(?<wait>[0-9]{1,10}) exit=(?<exit>[0-9]{1,10}) serial=[0-9]{1,10} complete=[0-9]{1,10})\r?$",RegexOptions.Multiline);
        static readonly Regex Host=new Regex(Time+@"(?:(?<device>device)|failed op=[0-9]{1,10}) hr=(?<hr>[89a-fA-F][0-9a-fA-F]{7})(?: args=[0-9a-fA-F,]{1,64} size=[0-9]{1,10})?\r?$",RegexOptions.Multiline);
        // A command failure is a clue, not proof that it caused a game exit.
        // A timeout never implies that the renderer crashed (STILL_ACTIVE is 259).
        internal void Inspect(string client,string host)
        {
            foreach(Match m in Client.Matches(client??""))
            {
                uint code,wait;
                if(uint.TryParse(m.Groups["start"].Value,NumberStyles.None,Inv,out code))
                {Fault=Link.Start;Detail=code;return;}
                if(!uint.TryParse(m.Groups["wait"].Value,NumberStyles.None,Inv,out wait)||
                   !uint.TryParse(m.Groups["exit"].Value,NumberStyles.None,Inv,out code))continue;
                if(wait==1&&code!=259){Fault=Link.ChildExit;Detail=code;}
                else {Fault=wait==258?Link.Timeout:Link.Lost;Detail=wait;}
                return;
            }
            foreach(Match m in Host.Matches(host??""))
            {
                Fault=m.Groups["device"].Success?Link.Device:Link.Command;
                Detail=uint.Parse(m.Groups["hr"].Value,NumberStyles.AllowHexSpecifier,Inv);
            }
        }
        internal static string Key(Flight f)=>string.Join(",",new long[]{f.Start.Ticks,f.End.Ticks,f.Pid,f.Backend,f.Exit}.Select(n=>n.ToString(Inv)));
        internal string Pack()
        {
            var d=Dump;
            return string.Join(",",new long[]{(int)Fault,Detail,d?.Utc.Ticks??0,d?.Code??0,d?.Offset??0,d?.Access??-1,d?.NullRead==true?1:0}
                .Select(n=>n.ToString(Inv)))+","+(d?.Module??"");
        }
        internal static ExitEvidence Unpack(string text,Flight f)
        {
            var v=text.Split(',');
            if(v.Length!=8||!f.HasExitCode)throw new InvalidDataException();
            var fault=int.Parse(v[0],Inv);
            var item=new ExitEvidence{Fault=(Link)fault,Detail=uint.Parse(v[1],Inv)};
            if(fault<0||fault>(int)Link.Command||f.Backend==0&&fault!=0||fault==0&&item.Detail!=0)throw new InvalidDataException();
            if(v[2]!="0")
            {
                var d=new CrashStamp{Utc=new DateTime(long.Parse(v[2],Inv),DateTimeKind.Utc),Pid=f.Pid,Code=uint.Parse(v[3],Inv),
                    Offset=uint.Parse(v[4],Inv),Access=int.Parse(v[5],Inv),NullRead=v[6]=="1",Module=v[7]};
                if(!d.ValidFor(f)||!d.KnownLocation||d.Code==0||d.NullRead&&d.Access!=0||
                    d.Access!=-1&&(d.Code!=0xC0000005||d.Access!=0&&d.Access!=1&&d.Access!=8))throw new InvalidDataException();
                item.Dump=d;
            }
            if(!item.Present||item.Pack()!=text)throw new InvalidDataException();
            return item;
        }

        // Win32 launch errors, process exit codes and D3D HRESULT values are
        // different domains. Keep the original number even when a label exists.
        string Description()
        {
            if(Fault==Link.ChildExit)return CrashStamp.Status(Detail);
            if(Fault==Link.Start)
            {
                switch(Detail)
                {
                    case 2:case 3:return Ui.T("找不到文件或目录");
                    case 5:return Ui.T("访问被拒绝");
                    case 8:case 14:return Ui.T("内存分配失败");
                    case 126:return Ui.T("找不到所需的动态链接库");
                    case 193:return Ui.T("程序或组件格式不兼容");
                }
            }
            if(Fault==Link.Device||Fault==Link.Command)
            {
                switch(Detail)
                {
                    case 0x80070005:return Ui.T("访问被拒绝");
                    case 0x8007000E:return Ui.T("内存分配失败");
                    case 0x8876017C:return Ui.T("显存分配失败");
                    case 0x88760827:return Ui.T("显卡驱动内部错误");
                    case 0x88760868:return Ui.T("图形设备暂时不可用");
                    case 0x88760869:return Ui.T("图形设备需要重置");
                    case 0x8876086C:return Ui.T("图形调用参数无效");
                }
            }
            return "";
        }
        internal string Renderer
        {
            get
            {
                string meaning=Description();
                string suffix=meaning==""?"":" · "+meaning;
                switch(Fault)
                {
                    case Link.Start:return Ui.T("64 位渲染器启动失败，系统错误 ")+Detail.ToString(Inv)+suffix;
                    case Link.Timeout:return Ui.T("等待渲染器响应超时");
                    case Link.ChildExit:return Ui.T("64 位渲染器在应答前退出，退出码 ")+Hex(Detail)+suffix;
                    case Link.Lost:return Ui.T("渲染通信中断，等待结果 ")+Hex(Detail);
                    case Link.Device:return Ui.T("图形设备操作失败，返回码 ")+Hex(Detail)+suffix;
                    case Link.Command:return Ui.T("渲染命令失败，返回码 ")+Hex(Detail)+suffix;
                    default:return "";
                }
            }
        }
        internal static ExitEvidence For(Flight f,IEnumerable<CrashStamp> stamps)
        {
            if(!f.HasExitCode)return null;
            var e=f.Evidence??new ExitEvidence();
            var d=e.Dump??CrashStamp.AtExit(stamps,f);
            if(d==null&&!e.Present&&f.Exit==0&&f.Errors==0)return null;
            return new ExitEvidence{Dump=d,Fault=e.Fault,Detail=e.Detail};
        }
        internal string Title(Flight f)
        {
            if(Dump!=null)return (f.Exit==0?Ui.T("游戏转储 · "):Ui.T("游戏崩溃")+" · ")+Dump.Cause;
            string status=CrashStamp.Status(unchecked((uint)f.Exit));
            if(status!="")return Ui.T("退出码提示 · ")+status;
            return Fault!=Link.None||f.Errors>0?Ui.T("检测到渲染异常"):Ui.T("游戏已退出，原因未确定");
        }
        internal string Clues(Flight f)
        {
            var parts=new List<string>();
            if(Dump!=null)parts.Add(Dump.Location+"  ·  "+Ui.T("异常码 ")+Hex(Dump.Code));
            if(Fault!=Link.None)parts.Add(Renderer);
            if(f.Errors>0)parts.Add(f.RenderErrorCount);
            if(Dump==null||Dump.Code!=unchecked((uint)f.Exit))parts.Add(Ui.T("游戏退出码 ")+Hex(unchecked((uint)f.Exit)));
            var last=f.Rows.LastOrDefault();
            if(last!=null)parts.Add(Ui.T("末次采样 ")+last[0].ToString(Inv)+" s"+
                (last[8]>0?"  ·  "+last[8].ToString("N0",Inv)+Ui.T(" 帧"):""));
            else parts.Add(Ui.T("退出前没有采样"));
            if(f.ScriptProblem!="")parts.Add(f.ScriptProblem);
            return string.Join("    ·    ",parts);
        }
        internal string Advice(Flight f)
        {
            if(!f.Restored)return Ui.T("请先在「启动与渲染」检查临时文件还原状态。");
            if(Dump!=null&&(Dump.CrowdSignature||Dump.StackOverflow))return Dump.Hint;
            uint code=Dump?.Code??unchecked((uint)f.Exit);
            if(code==0xC0000017)
                return f.Rows.Count==0&&f.Trend.Count==0?Ui.T("退出前没有内存读数。可减少高清材质包对照，检查能否进入同一场景。"):
                    Ui.T("先看下方连续空闲空间曲线，再减少高清材质包对照。单凭退出码无法确认是哪项资源占满。");
            if(code==0xC000007B||code==0xC0000135||code==0xC0000139||code==0xC0000142||Fault==Link.Start)
                return Ui.T("先确认文件已还原，再做原版对照和渲染自检，检查组件是否齐全、版本是否匹配。");
            if((Fault==Link.Device||Fault==Link.Command)&&Detail==0x8876017C)
                return Ui.T("尝试减少高清材质或降低纹理细节，再复测同一场景。游戏地址空间与显存需分开检查。");
            if(Fault!=Link.None||f.Errors>0)
                return Ui.T("请用原版对照或另一个渲染后端复测同一场景。渲染异常和游戏退出可能有不同原因。");
            if(Dump!=null)return Ui.T("异常位置只能定位出错点。请在同一地图复测，检查是否重复出现在同一位置。");
            if(unchecked((uint)f.Exit)==0xC000013A)return Ui.T("进程收到中止信号。若你主动结束了游戏，无需处理。");
            return Ui.T("没有匹配的转储。仅凭退出码无法判断具体原因，也可能是手动结束。");
        }
        internal string Summary(Flight f)
        {
            var lines=new List<string>{"L4D2 Desk "+typeof(Flight).Assembly.GetName().Version.ToString(3)+"   ·   "+
                f.End.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss",Inv),f.Api+"   ·   "+f.Mode,Title(f),Clues(f)};
            if(f.Peak>0)lines.Add(Ui.T("游戏地址占用峰值")+" "+(f.Peak/1048576).ToString(Inv)+" MiB");
            if(f.Minimum>=0)lines.Add(Ui.T("连续空闲最低值")+" "+(f.Minimum/1048576).ToString(Inv)+" MiB");
            lines.Add(f.Restored?Ui.T("已还原原版文件"):Ui.T("待还原"));
            lines.Add(Advice(f));
            return string.Join(Environment.NewLine,lines);
        }
    }
}
